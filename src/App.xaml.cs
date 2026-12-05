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
        Theme.Apply(false);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (e.Args.Length > 0)
            await window.OpenFileAsync(e.Args[0]);
    }
}
