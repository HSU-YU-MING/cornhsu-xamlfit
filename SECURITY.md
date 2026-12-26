# Security

## What this tool does, and what that means

XamlFit **reads** `.xaml` and `.resx` files as text, together with `xamlfit.config.json` and the
metrics file `xamlfit.fonts.json`, and writes a report. It does not load assemblies, instantiate
XAML, execute anything from the project it scans, or read credentials. There is no server and no
daemon.

**It makes no network requests at all** — not for statistics, not for updates, not for anything.
The only files it writes are the ones you name with `--json`, `--md`, `--sarif`, `--csv`, `--sites`,
`--write-baseline` and, for `fonts export`, `--out`. It does not create directories for them (a
folder that does not exist is exit 2; before the 2026-12-24 audit `fonts export --out` did create one).

That narrows the realistic threat surface to one thing: **it parses input it does not trust.**
People run it in CI, on pull requests, on branches pushed by strangers. A crafted `.xaml` or
`.resx` file — or a crafted translation — is attacker-controlled input reaching an XML parser and
the CI log, with the permissions of your CI job.

### XML external entities and entity expansion

**Blocked.** Every XML file is read through `XmlReader.Create` with
`DtdProcessing = Prohibit` and `XmlResolver = null`. A file that declares a DTD is refused and
counted as a parse error, so entity-expansion attacks ("billion laughs") cannot start.
`ScannerTests.A_document_with_a_doctype_is_a_parse_error_not_an_entity_expansion` covers this.

### Pathologically nested files

**Refused, not followed.** Nesting is measured while streaming, before the file is loaded. A file
nested more than 512 elements deep is counted as a parse error. Without the limit, a 1.7 MB file
nested 100,000 levels deep kept both `budget` and `check` busy for more than 170 seconds — on CI,
one pull request could hold the pipeline until it timed out. No file in a ten-project corpus of real
XAML reaches the limit. `ScannerTests.A_pathologically_nested_document_is_a_parse_error_not_a_hang`
covers this.

### Symlinks and directory junctions

**Skipped.** Recursive enumeration does not follow reparse points. A link that points at one of its
own ancestors would otherwise make a scan run forever. **File** links named `*.xaml`, `*.axaml`,
`*.resx` or `*.resw` are skipped too: a `Strings.resx` that links to any XML file outside the
repository would otherwise be read and its strings printed into the CI log (until the 2026-12-24
audit, only directory links were skipped). OneDrive's cloud files carry a reparse point but are not
links, and are read. The cost — source reached only through a link is not scanned. `SymlinkTests`
covers this (on Windows it needs permission to create links, and says so when it cannot).

### Text a scanned file could inject into a CI log

**Escaped.** Translations and XAML attribute values can contain real line breaks, so a string
could otherwise start its own line in the console or `--msbuild` output and forge a diagnostic.
Everything scanned that reaches plain-text output is printed with control characters and the
Unicode line and paragraph separators escaped. Azure Pipelines (`##vso[`) and the old GitHub
Actions format (`##[`) act on a command **anywhere** in a line — `##vso[task.setvariable ...]` can
change a later step's variables — so both are defused. GitHub Actions' `::command::` works only at
the start of a line, so a scanned value that would begin a line (after indentation) has its second
colon escaped. This covers `resources` too, which printed `.resx` keys, file names and cultures
unescaped until the 2026-12-24 audit. JSON and SARIF keep the original value; their serialisers
escape it. `DiagnosticsTests` and `scripts/verify-cli.sh` cover this.

### Text that ends up in a spreadsheet

`budget --csv` and `--sites` are meant to be opened by translators. A source string that starts
with `=`, `+`, `-` or `@` would be run as a formula, so it is prefixed with `'` by default.
`--csv-raw` turns this off for tools that need the exact bytes. `CsvInjectionTests` covers this.

### Files inside the scanned tree that change the result

`xamlfit.config.json` and `xamlfit.fonts.json` are picked up from the folder being scanned.
**On CI, both are part of the pull request.** The config can lower `minCoverage`, raise
`marginPercent`, exclude folders or declare fonts absent; the metrics file decides how wide every
character is. Either can turn the gate off from inside the change being reviewed.

Two things in them are refused outright (exit 2), because nothing legitimate needs them: a network
(UNC) path in the config's `metrics` or `resx` (`\\server\share`, `//server/share`, and device
paths such as `\\?\UNC\…`, `\\.\…` and `\??\UNC\…` — anything that starts with a slash or
backslash followed by another one or by `?`, on every OS; a relative path is checked again after it
is joined to the config file's folder) — opening one
makes a Windows runner authenticate to that machine with its own identity — and a gzipped metrics
file that decompresses to more than 256 MB (the largest real export measured is about 38 MB of JSON;
a few kilobytes of gzip can otherwise expand to gigabytes and exhaust the runner's memory). Local
absolute paths and `../` are still accepted as long as they stay inside the git checkout the config
file sits in: a shared metrics file one folder up is a normal monorepo layout. A config file **inside
a git checkout** may not point `metrics` or `resx` outside that checkout (exit 2, naming the path;
2026-12-26 attack-surface analysis, F101) — on CI the checkout is the pull request, and a path out of
it reads whatever the runner happens to have. This holds whether the file was found next to the
scanned root or named with `--config` (the Action's `config` input): the pull request can edit a file
in the checkout either way. With no `.git` above the config file nothing is confined. To use a file
outside the checkout, give it yourself: `--metrics` or `--resx` (those are the operator's, not the
pull request's). Text from either file that reaches the console (property names in a config error,
the metrics file's `generatedOn`) is escaped like scanned text. All of this is from the 2026-12-24
audit.

This is not forbidden, because it is also how people configure the tool. Treat changes to these
two files like changes to the CI workflow itself, and **in CI pass `--config` and `--metrics`
explicitly**, pointing at files outside the pull request's reach, if you want the gate to be beyond
the author's control.

### Network paths: what is refused and what is not

**Refused (exit 2):** a network or device path in `metrics` or `resx` of `xamlfit.config.json` (see above); a relative path is checked again after it is joined to the config file's folder. Such a value is refused if it starts with a slash or backslash
followed by another slash, backslash or `?` (`\\server\share`, `//server/share`, `\\?\…`, `\\.\…`,
`\??\…`), on every OS, before anything touches the file system. On CI that file is part of the pull
request, and merely opening such a path makes a Windows runner connect to that host and offer its
credentials.

**Not refused:** a path you give on the command line or as an Action input — the folder to scan,
`--config`, `--metrics`, `--resx`, `--baseline`, `--screen`, `--expect-fingerprint`, `--expectations`,
`fonts export --out`, and the report outputs (`--json`, `--sarif`, `--md`, `--csv`, `--sites`). Those come from whoever runs the tool, not from the branch being scanned: a pull request that
can change them can already change the workflow itself. Scanning a project on a network share is a
normal thing to do, so refusing them would only get in the way. If your workflow builds one of these
paths from something an outside contributor controls (a branch name, a pull request title), check it
there.

**Links in those paths (2026-12-26 attack-surface analysis, F201–F204):** `--baseline`, `--config`,
`--metrics` (also `fonts list --metrics`, and the `xamlfit.fonts.json` that `fonts list` finds in
the current folder), `--screen`, `--expect-fingerprint` and `--expectations` are refused (exit 2)
when the file, or a folder above it, is a symbolic link or directory junction **inside the scanned
root, the current folder or the git checkout**. The path is the operator's, but a link in the
checkout is the pull request's: the README's own Action example reads a committed baseline, and a
pull request that turns its folder into a link to somewhere else on the runner would otherwise have
a file of its choosing read (with no size bound — a link to an endless device exhausts the job's
memory — and, on Windows, a link to a network path makes the runner authenticate there). Pass the
real path. A link entirely outside those three — a
machine-level mount, a symlinked home folder — is followed as before.

### Font files

`xamlfit fonts export` parses binary font files. It is meant to run on a machine whose fonts you
already trust, not in CI against fonts supplied by a pull request; CI only reads the JSON it
produced.

### The GitHub Action

`action.yml` passes every input to the shell through `env`, never as `${{ inputs.x }}` inside a
script, so an input wired to something a pull request author controls stays a string.
`DataFileTests.The_action_never_interpolates_an_input_into_a_shell_script` keeps it that way.

`working-directory` is a folder in the checkout, so a pull request can replace it (or a folder above
it) with a symbolic link or directory junction — and on Windows, entering a link to a network share
makes the runner authenticate there. `Validate inputs` walks the path segment by segment and stops
with exit 2, before anything is installed, at a link inside the workspace or a folder that does not
exist. The step that runs the check sets no `working-directory:` (the runner would enter the folder
before the script runs); it enters the path that was checked itself, and a folder it cannot enter
is an error annotation and exit 2. `ActionPathTests` covers both steps.

### Paths in the output

JSON, SARIF and CSV reports contain paths relative to the scan root. `--msbuild` output uses full
paths, because that is what Visual Studio needs to open the file.

## Reporting a vulnerability

Open a [security advisory](https://github.com/HSU-YU-MING/cornhsu-xamlfit/security/advisories/new)
rather than a public issue. A crafted input that makes the tool hang, crash, read a file outside
the scan root, write outside the paths given on the command line, or inject a command into a CI log
is in scope.

Findings that amount to "the tool measured something wrong" are bugs, not vulnerabilities — please
open a normal issue. The one rule this tool is built on is that it would rather say *unmeasurable*
than claim text fits when it does not, so a missed overflow is taken more seriously here than a
false alarm.
