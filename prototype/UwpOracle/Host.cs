// 不封裝的 Win32 視窗 + XAML Islands（DesktopWindowXamlSource）。Windows.UI.Xaml 是作業系統的那一套。
// 任何例外都寫進輸出檔（error|…），不讓行程默默消失（XamlA11y 坑 142 同一類）。
using System.Runtime.InteropServices;
using System.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Hosting;

namespace UwpOracle;

internal static unsafe class Host
{
    private static string _out = "";
    private static IntPtr _hwnd;
    private static DesktopWindowXamlSource? _source;
    private static WndProc? _proc; // 留著參考，免得委派被回收

    [STAThread]
    private static int Main(string[] args)
    {
        _out = args.Length >= 2 ? args[^1] : Path.Combine(Path.GetTempPath(), "uwporacle.txt");
        try
        {
            _hwnd = CreateHostWindow();
            // 不封裝的 App 從 exe 旁邊的 resources.pri 找 XAML 資源：WinUI 2 的放那一份，系統樣式那一趟拿掉（不讓上一趟留下的影響這一趟）
            var pri = Path.Combine(AppContext.BaseDirectory, "resources.pri");
            if (WinUi2.Folder is { } winui2) { File.Copy(Path.Combine(winui2, "resources.pri"), pri, overwrite: true); WinUi2.ActivateContext(winui2); }
            else if (File.Exists(pri)) File.Delete(pri);
            var app = new OracleApp();
            if (WinUi2.Folder is not null) app.UseWinUi2();
            using var manager = WindowsXamlManager.InitializeForCurrentThread();
            if (WinUi2.Folder is not null) WinUi2.Merge();
            _source = new DesktopWindowXamlSource();
            var island = Attach(_source, _hwnd);
            SetWindowPos(island, IntPtr.Zero, 0, 0, 1600, 1200, 0x0040 /* SHOWWINDOW */);
            var canvas = new Canvas();
            Oracle._canvas = canvas;
            canvas.Loaded += (_, _) =>
            {
                string text;
                try { text = Oracle.Run(args); }
                catch (Exception ex) { text = "error|" + ex.GetType().Name + ": " + ex.Message.ReplaceLineEndings(" ") + "\n" + ex.StackTrace; }
                File.WriteAllText(_out, text, new UTF8Encoding(false));
                PostQuitMessage(0);
            };
            _source.Content = canvas;
            Pump();
            _source.Dispose();
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(_out, "error|" + ex.GetType().Name + ": " + ex.Message.ReplaceLineEndings(" ") + "\n" + ex.StackTrace, new UTF8Encoding(false));
            return 1;
        }
    }

    private static void Pump()
    {
        MSG msg;
        while (GetMessageW(&msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }

    private static IntPtr CreateHostWindow()
    {
        _proc = (h, m, w, l) => DefWindowProcW(h, m, w, l);
        var name = Marshal.StringToHGlobalUni("XamlFitUwpOracle");
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)sizeof(WNDCLASSEXW),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = GetModuleHandleW(IntPtr.Zero),
            lpszClassName = name,
        };
        if (RegisterClassExW(&wc) == 0) throw new InvalidOperationException("RegisterClassEx failed: " + Marshal.GetLastWin32Error());
        var hwnd = CreateWindowExW(0, name, name, 0x10CF0000 /* OVERLAPPEDWINDOW | VISIBLE */, 0, 0, 1640, 1260, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) throw new InvalidOperationException("CreateWindowEx failed: " + Marshal.GetLastWin32Error());
        return hwnd;
    }

    /// <summary>IDesktopWindowXamlSourceNative：AttachToWindow（vtable 3）、get_WindowHandle（vtable 4）。</summary>
    private static IntPtr Attach(DesktopWindowXamlSource source, IntPtr parent)
    {
        var unk = WinRT.MarshalInspectable<object>.FromManaged(source);
        try
        {
            var iid = new Guid("3cbcf1bf-2f76-4e9c-96ab-e84b37972554");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unk, in iid, out var native));
            try
            {
                var vtbl = *(IntPtr**)native;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtbl[3])(native, parent));
                IntPtr child;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)vtbl[4])(native, &child));
                return child;
            }
            finally { Marshal.Release(native); }
        }
        finally { Marshal.Release(unk); }
    }

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground, lpszMenuName, lpszClassName, hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public int x, y;
    }

    [DllImport("user32", SetLastError = true)] private static extern ushort RegisterClassExW(WNDCLASSEXW* wc);
    [DllImport("user32", SetLastError = true)] private static extern IntPtr CreateWindowExW(uint ex, IntPtr cls, IntPtr name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32")] private static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32")] private static extern int GetMessageW(MSG* m, IntPtr h, uint a, uint b);
    [DllImport("user32")] private static extern int TranslateMessage(MSG* m);
    [DllImport("user32")] private static extern IntPtr DispatchMessageW(MSG* m);
    [DllImport("user32")] private static extern void PostQuitMessage(int code);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("kernel32")] private static extern IntPtr GetModuleHandleW(IntPtr name);
}
