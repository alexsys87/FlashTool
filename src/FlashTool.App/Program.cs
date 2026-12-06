using FlashTool.App.Services;

namespace FlashTool.App;

/// <summary>
/// Entry point. The MSI installer starts the program with a switch to add or remove the Explorer context menu item:
/// that is done before WPF starts, so nothing of the user interface is loaded (the installer runs it as LocalSystem).
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (ExplorerMenu.TryRunSwitch(args, out var exitCode))
        {
            return exitCode;
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
