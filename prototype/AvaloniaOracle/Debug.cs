using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Avalonia.Layout;
internal static class DebugTree
{
    public static int Run(string body)
    {
        var w = AvaloniaRuntimeXamlLoader.Parse<Window>($"<Window xmlns=\"https://github.com/avaloniaui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" Width=\"400\" Height=\"300\">{body}</Window>");
        w.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        void Dump(Visual v, int d)
        {
            var c = v as Control;
            Console.WriteLine($"{new string(' ', d * 2)}{v.GetType().Name} {c?.Name} x={v.Bounds.X} w={v.Bounds.Width} clip={v.ClipToBounds}" +
                (v is Layoutable l ? $" margin={l.Margin} min={l.MinWidth}" : "") + (v is Avalonia.Controls.Primitives.TemplatedControl t ? $" pad={t.Padding}" : "")
                + (v is Avalonia.Controls.Presenters.ContentPresenter p ? $" pad={p.Padding}" : ""));
            foreach (var ch in v.GetVisualChildren()) Dump(ch, d + 1);
        }
        Dump(w, 0); w.Close(); return 0;
    }
}
