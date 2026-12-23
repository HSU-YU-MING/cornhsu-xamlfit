// WinUI 2（Microsoft.UI.Xaml 2.x，XamlControlsResources）。UWP App 多半是這一套的樣式，不是系統的。
// UWP_ORACLE_WINUI2=<框架套件資料夾>（例如 C:\Program Files\WindowsApps\Microsoft.UI.Xaml.2.8_…_x64__8wekyb3d8bbwe）時：
//   1. 照那個套件的 AppxManifest 產一份免註冊 WinRT 的 manifest（列出它的可啟用類別），用 CreateActCtx 掛在這個執行緒上 ——
//      DLL 直接從那個資料夾載，不複製；
//   2. 啟用 XamlControlsResources，加進 Application.Resources 的 MergedDictionaries（跟 UWP App 的 App.xaml 一樣）。
// ⚠ WinUI 2 的 XAML 資源包在它自己的 resources.pri 裡。不封裝的 App 從 exe 旁邊的 resources.pri 找，
//   所以 run 時要先把那一份複製到 exe 旁邊（只在建置輸出裡，不進 repo）。
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Windows.UI.Xaml;

namespace UwpOracle;

internal static unsafe class WinUi2
{
    public static string? Folder => Environment.GetEnvironmentVariable("UWP_ORACLE_WINUI2") is { Length: > 0 } f ? f : null;

    public static string Label = "";

    /// <summary>掛上啟用內容（要在 XAML 初始化之前）。</summary>
    public static void ActivateContext(string folder)
    {
        // Microsoft.UI.Xaml.dll 連結的是 App 版的 C++ 執行階段（vcruntime140_app.dll…），在 VCLibs 框架套件裡；
        // 封裝的 App 由套件相依帶進來，這裡要自己指：UWP_ORACLE_VCLIBS=<Microsoft.VCLibs.140.00_…_x64 資料夾>
        if (Environment.GetEnvironmentVariable("UWP_ORACLE_VCLIBS") is { Length: > 0 } vclibs && !SetDllDirectoryW(vclibs))
            throw new InvalidOperationException("SetDllDirectory failed: " + Marshal.GetLastWin32Error());
        if (Environment.GetEnvironmentVariable("UWP_ORACLE_PROBE") == "1")
        {
            var dll = Path.Combine(folder, "Microsoft.UI.Xaml.dll");
            if (!NativeLibrary.TryLoad(dll, out _)) throw new InvalidOperationException("LoadLibrary " + dll + " failed: " + Marshal.GetLastPInvokeError());
        }
        var appx = XDocument.Load(Path.Combine(folder, "AppxManifest.xml"));
        XNamespace m = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        var identity = appx.Root!.Element(m + "Identity")!;
        Label = $"{(string?)identity.Attribute("Name")} {(string?)identity.Attribute("Version")}";
        var classes = appx.Descendants().Where(e => e.Name.LocalName == "ActivatableClass")
            .Select(e => (string)e.Attribute("ActivatableClassId")!).Distinct().ToList();
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<assembly manifestVersion=\"1.0\" xmlns=\"urn:schemas-microsoft-com:asm.v1\">\n");
        sb.Append("  <assemblyIdentity version=\"1.0.0.0\" name=\"UwpOracle.WinUi2\"/>\n  <file name=\"Microsoft.UI.Xaml.dll\">\n");
        foreach (var c in classes)
            sb.Append($"    <activatableClass name=\"{c}\" threadingModel=\"both\" xmlns=\"urn:schemas-microsoft-com:winrt.v1\"/>\n");
        sb.Append("  </file>\n</assembly>\n");
        // ⚠ 免註冊 WinRT 照 manifest 所在的資料夾找 <file>，lpAssemblyDirectory 不管用（實測：類別找得到、模組 0x8007007E）。
        //   所以把 DLL 複製到暫存資料夾、manifest 寫在它旁邊（只在暫存區，不進 repo）。
        var stage = Path.Combine(Path.GetTempPath(), "uwporacle-winui2", Label.Replace(' ', '_'));
        Directory.CreateDirectory(stage);
        var staged = Path.Combine(stage, "Microsoft.UI.Xaml.dll");
        if (!File.Exists(staged)) File.Copy(Path.Combine(folder, "Microsoft.UI.Xaml.dll"), staged);
        var path = Path.Combine(stage, "winui2.manifest");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        folder = stage;

        fixed (char* src = path)
        fixed (char* dir = folder)
        {
            var ctx = new ACTCTXW
            {
                cbSize = (uint)sizeof(ACTCTXW),
                dwFlags = 0x004 /* ASSEMBLY_DIRECTORY_VALID */,
                lpSource = src,
                lpAssemblyDirectory = dir,
            };
            var h = CreateActCtxW(&ctx);
            if (h == new IntPtr(-1)) throw new InvalidOperationException("CreateActCtx failed: " + Marshal.GetLastWin32Error());
            if (!ActivateActCtx(h, out _)) throw new InvalidOperationException("ActivateActCtx failed: " + Marshal.GetLastWin32Error());
        }
    }

    /// <summary>XamlControlsResources 加進 App 的資源（XAML 初始化之後）。</summary>
    public static void Merge()
    {
        var obj = Activate("Microsoft.UI.Xaml.Controls.XamlControlsResources");
        try
        {
            var dict = ResourceDictionary.FromAbi(obj);
            var app = Application.Current ?? throw new InvalidOperationException("no Application");
            app.Resources ??= new ResourceDictionary();
            app.Resources.MergedDictionaries.Add(dict);
        }
        finally { Marshal.Release(obj); }
    }

    internal static IntPtr ActivateRaw(string cls) => Activate(cls);

    private static IntPtr Activate(string cls)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(cls, (uint)cls.Length, out var h));
        try
        {
            Marshal.ThrowExceptionForHR(RoActivateInstance(h, out var inst));
            return inst;
        }
        finally { WindowsDeleteString(h); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ACTCTXW
    {
        public uint cbSize, dwFlags;
        public char* lpSource;
        public ushort wProcessorArchitecture, wLangId;
        public char* lpAssemblyDirectory, lpResourceName, lpApplicationName;
        public IntPtr hModule;
    }

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool SetDllDirectoryW(string dir);
    [DllImport("kernel32", SetLastError = true)] private static extern IntPtr CreateActCtxW(ACTCTXW* ctx);
    [DllImport("kernel32", SetLastError = true)] private static extern bool ActivateActCtx(IntPtr h, out IntPtr cookie);
    [DllImport("combase", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string s, uint len, out IntPtr h);
    [DllImport("combase")] private static extern int WindowsDeleteString(IntPtr h);
    [DllImport("combase")] private static extern int RoActivateInstance(IntPtr cls, out IntPtr inst);
}

/// <summary>
/// WinUI 2 的範本用到它自己的型別（muxc 的 primitives…），XAML 剖析器要從 Application 的 IXamlMetadataProvider 查。
/// 島裡的預設 Application 不知道它們（實測：XamlControlsResources 合併進去之後，第一次 UpdateLayout 就 E_FAIL），
/// 所以自己建一個，把查詢轉給 WinUI 2 的 XamlControlsXamlMetaDataProvider。要在 WindowsXamlManager 初始化之前建。
/// </summary>
internal sealed partial class OracleApp : Windows.UI.Xaml.Application, Windows.UI.Xaml.Markup.IXamlMetadataProvider
{
    private Windows.UI.Xaml.Markup.IXamlMetadataProvider? _winui2;

    public void UseWinUi2()
    {
        var p = WinUi2.ActivateRaw("Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider");
        try { _winui2 = WinRT.MarshalInterface<Windows.UI.Xaml.Markup.IXamlMetadataProvider>.FromAbi(p); }
        finally { System.Runtime.InteropServices.Marshal.Release(p); }
    }

    public Windows.UI.Xaml.Markup.IXamlType? GetXamlType(Type type) => _winui2?.GetXamlType(type);

    public Windows.UI.Xaml.Markup.IXamlType? GetXamlType(string fullName) => _winui2?.GetXamlType(fullName);

    public Windows.UI.Xaml.Markup.XmlnsDefinition[] GetXmlnsDefinitions() => _winui2?.GetXmlnsDefinitions() ?? [];
}
