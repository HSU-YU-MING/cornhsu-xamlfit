using Microsoft.UI.Xaml;

namespace WinUiOracle;

public partial class App : Application
{
    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args) => Oracle.Start();
}
