using System.IO;
using System.Windows;

namespace MarkdownViewer;

public partial class App : Application
{
    internal bool IsTestMode { get; init; }
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (IsTestMode) return;
        ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
        Theme.Apply(Theme.IsSystemDark());
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (e.Args.Length > 0)
            await window.OpenFilesAsync(e.Args);
    }
}
