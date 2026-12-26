namespace XamlFit.Cli;

internal static class Usage
{
    public static void Print(TextWriter w)
    {
        w.WriteLine("""
            xamlfit — static text-fit audit for WPF XAML.

            Computes the pixel budget of every text slot without launching the app.

            USAGE
              xamlfit fonts export [options]      Extract font metrics into xamlfit.fonts.json.gz
              xamlfit fonts list [--metrics <f>]  List the families a metrics file covers
              xamlfit budget <root> [options]     Export per-string pixel budgets (before translation)
              xamlfit check  <root> [options]     Measure real translations, gate CI (after translation)
              xamlfit resources <root> [options]  Check .resx translations without XAML or font metrics
              xamlfit screen [options]            Judge text in screen data an app export recorded
              xamlfit --rules [--lang en|zh-Hant] Print what it reports: every kind with its severity,
                                                  consequence and whether code scanning sees it
                                                  `--` ends the options: the next argument is <root> even if it starts with -

            FONTS EXPORT
              --from <path>        A font file (.ttf/.otf/.ttc) or a directory of them.
                                   Repeatable. Defaults to the system font directory.
              --out <path>         Output file (default: xamlfit.fonts.json.gz; a name not ending in .gz writes plain JSON)
              --family <name>      Only export these families. Repeatable. A name no font file
                                   declares is named; if none matches, exit 2.
              --merge              Merge into an existing output file instead of replacing it.
              --hinted             Windows only: add GDI's hinted widths for 8–48 px, used for
                                   TextFormattingMode="Display" where the font has no hdmx entry.

              The metrics file contains numbers only (advance widths, kerning, Arabic letter-
              form widths) — no glyph outlines and no font software. Generate it on a machine that has the fonts, commit it, and CI needs
              no fonts installed.

            BUDGET
              --csv <path>         Write the budget table as CSV (for translation platforms)
              --csv-raw            Do not prefix formula-like text with ' (byte-exact source
                                   strings for API pipelines; unsafe to open in a spreadsheet)
              --json <path>        Write the full report as JSON
              --sites <path>       Write one CSV row per text site: status, bound and the reason
                                   it is blocked. The summary says how many; this says which.
              --resx <path>        Directory holding .resx files, so resource strings get their
                                   current (source-language) width too. Repeatable.
              --metrics <path>     Metrics file (default: xamlfit.fonts.json.gz or xamlfit.fonts.json next to <root>)
              --min-coverage <n>   Resolution floor, 0-100. Below it: exit 3.
                                   Default 0 for budget (an export, not a gate), 60 for check.
              --config <path>      Config file (default: xamlfit.config.json next to <root>).
                                   Command-line flags always win over the file. A config inside a
                                   git checkout (found or named) may not point metrics or resx
                                   outside that checkout (exit 2): pass --metrics or --resx for that.
              --exclude <fragment> Do not scan XAML whose project-relative path contains this.
                                   Repeatable, case-insensitive; the config's "exclude" adds to it.
                                   A folder whose path contains it is not entered at all, so a style
                                   defined there goes missing: that shows up as unresolved, not as a pass.
              --only <file|folder> Report only these (repeatable). The whole project is still
                                   scanned - styles, fonts, strings and neighbouring widths live
                                   in other files - so summary.files still counts every file
                                   scanned. The under-10%-WPF and parse checks (exit 3) still
                                   judge the whole project. A value matching no XAML file is
                                   exit 2, not an empty run.
              --default-font <s>   Font family assumed where XAML sets none (default: Segoe UI)
              --default-size <n>   Font size assumed where XAML sets none (default: 12)
              --source-culture <c> The language the app is written in. WPF's default font follows
                                   the Windows display language (zh-Hant: Microsoft JhengHei UI,
                                   ja: Yu Gothic UI, ...), so this picks --default-font for you.
              --assume-default-theme
                                   An external theme was detected, but it does not change control
                                   padding: keep using the built-in chrome table.
              --assume-window-min-width
                                   A resizable window can be shrunk to its MinWidth: use that
                                   (not Width) as the bound, i.e. check the worst case. The
                                   report says the width comes from MinWidth.
              --popup-max-width <n>
                                   The widest a popup (ContextMenu, ToolTip, Popup, submenu) may
                                   grow, in DIP. Popups are not checked without it.
              --lang <id>          Language of the console output and the Markdown report:
                                   en (default) or zh-Hant. The JSON, SARIF, MSBuild and CSV
                                   outputs stay English: programs read those.

            CHECK
              All BUDGET options, plus:
              --resx <path>        Directory holding .resx files. Repeatable. XAML string
                                   dictionaries (<sys:String x:Key=...>) under <root> are found
                                   on their own.
              --culture <name>     Only check these cultures. Repeatable. Default: all found.
                                   Not with --source-only (exit 2).
              --source-only        Check only the source language (hard-coded text and neutral
                                   resources). Needs no translations.
              --pseudo             No translations: simulate expansion instead (reports only:
                                   never exits 1, whatever --fail-on says)
              --margin <n>         Safety margin percent before calling it tight (default 5)
              --fail-on <level>    'fail' (default) or 'warn'
              --baseline <path>    Only report findings not in this baseline
              --write-baseline <p> Write current findings as a baseline and exit 0. A result that
                                   is not trustworthy writes nothing and exits 3. Not with
                                   --baseline, --json, --md, --sarif or --msbuild (exit 2).
              --sarif <path>       Write SARIF 2.1.0 (GitHub code scanning)
              --md <path>          Write a Markdown report (for a PR comment)
              --msbuild            Also print MSBuild diagnostics on stdout, so Visual Studio
                                   lists them in the Error List (XF0001 gated, XF0002 warning,
                                   XF0003 result not trustworthy)

            RESOURCES
              --resx <path>        Directory to scan recursively. Repeatable. Default: <root>.
              --culture <name>     Expect this language in each resource family. Repeatable. A family
                                   without it is a missing file; once any is named, only the named
                                   languages are compared (other translations are not read).
                                   Default: config's "cultures", or existing translations per family.
              --config <path>      Config file (default: xamlfit.config.json in <root>).
              --fail-on <level>    'fail' (default) or 'warn' to also gate missing files or keys.
              --exclude <fragment> Skip .resx whose path contains this. Repeatable. The config's
                                   "exclude" adds to it, as for check.
              --lang <id>          Language of the console output: en (default) or zh-Hant.
                                   (This command writes no report files.)

              Files pair by directory and base name, with neutral, en-US or en as the source.
              Invalid .resx input exits 2; missing inputs or unpaired families can exit 3.
            SCREEN
              Two spellings, both supported: `xamlfit screen --screen <f> …` and
              `xamlfit --screen <f> …`. The second is the shape all four tools share.
              --screen <path>      One screen recording (shared screen format). Repeatable; required.
              --expectations <f>   The scenario list: which controls may be ellipsised or must stay
                                   on one line, and which controls a recording must contain. Required.
              --expect-fingerprint <f>
                                   The fingerprint the recordings must carry. Required.
              --tolerance <px>     How far this tool's own recomputed width may differ from the
                                   exporter's before the result is called untrustworthy (default 0.5).
                                   Only that: overflow, clipping and text taller than what can be
                                   seen are always judged with a fixed 0.5 DIP margin.
              --metrics <path>     Font metrics, to recompute widths (default: xamlfit.fonts.json.gz).
              --lang <id>          Language of the console output: en (default) or zh-Hant.
                                   (This command writes no report files.)

              This does NOT run your app. It reads what some other run recorded, and recomputes every
              width itself: believing the exporter's numbers would make this tool a subtraction machine,
              and an exporter that measures wrong would never be caught. Numbers that disagree beyond
              the tolerance exit 3 instead of being reported as findings.

              Policy comes only from --expectations, never from the screen data: the shared format
              forbids ellipsisAllowed and singleLine in a recording, so data cannot open the gate.
              A fingerprint mismatch, a recording missing a required control, nothing decided, or
              disagreeing measurements all exit 3 — untrustworthy, which is not the same as clean.
              A scenario list for another scenario, of a scenarioFormatVersion other than 1, or naming
              a rule this version does not have in requiredRules.XamlFit exits 2. --fail-on does not apply here: every
              finding is an observed fact, so there is no warn level to move.

            WHAT THE TOOL CANNOT SEE, AND HOW TO TELL IT (xamlfit.config.json)
              "chrome":   { "Card": 16 }        horizontal padding of a control it does not know
              "treatAs":  { "MyGrid": "Grid" }  a subclass that lays out exactly like its base
              "gridPanels": { "GridEx": { "columnCount": "ColumnCount", "starColumns": "StarColumns",
                                          "autoLayoutColumns": "AutoLayoutColumns" } }
                                   a Grid subclass that generates its columns from properties
              "controlWidths": { "IntegerUpDown": 100 }   the widest a control sized at run time
                                   (a number box, a drop-down filled from code) ever gets
              "hiddenScrollBars": ["ActionScrollViewer"]   x:Name of a ScrollViewer or list
                                   whose vertical bar never shows (content never taller)
              "displayScales": [1, 1.25]   display scalings TextFormattingMode="Display" text
                                   must fit at (default 1, 1.25, 1.5, 1.75, 2)
              "absentFonts": ["Segoe UI Variable"]   skip a family target machines do not have
              "defaultFontByCulture": { "th": "Leelawadee UI" }
              "elementLanguage": "en-US"   the Language WPF uses to pick fallback fonts
                                   (WPF's default is en-US on any Windows; "culture" = your
                                   app sets Language to the UI culture)
              "assumeDefaultTheme": true

            INPUT FILES AND LINKS
              --baseline, --config, --metrics, --screen, --expect-fingerprint and --expectations
              are refused (exit 2) when the file, or a folder above it, is a symbolic link or
              junction inside <root>, the current folder or the git checkout. Pass the real path.

            EXIT CODES
              0  pass
              1  findings at or above the gate
              2  usage, config or input error
              3  result not trustworthy: under 10% of the XAML is WPF, too few XAML files
                 parsed, a string table that could not be parsed, no localizable text,
                 resolution below the floor, nothing measured, translations present but none
                 measured, a whole culture that could not be measured, or more than 500
                 languages to measure (pick some with --culture)
            """);
    }
}
