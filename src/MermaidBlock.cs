using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MarkdownViewer;

internal sealed class MermaidBlock
{
    private readonly TextBlock status;
    private readonly Image image;
    private readonly Expander sourceView;
    public string Source { get; }
    public Border Panel { get; }

    public MermaidBlock(string source)
    {
        Source = source;
        status = new TextBlock { Text = "Mermaid 다이어그램을 그리는 중…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        image = new Image { Stretch = Stretch.Uniform, MaxWidth = 1100, MaxHeight = 1100, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        System.Windows.Automation.AutomationProperties.SetName(image, "Mermaid 다이어그램");
        var code = new TextBox
        {
            Text = source, IsReadOnly = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 14,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 300, Margin = new Thickness(0, 6, 0, 0)
        };
        sourceView = new Expander { Header = "Mermaid 원문 보기", Content = code, IsExpanded = false, Margin = new Thickness(0, 8, 0, 0) };
        sourceView.SetResourceReference(Control.ForegroundProperty, "Ink");
        var stack = new StackPanel();
        stack.Children.Add(status);
        stack.Children.Add(image);
        stack.Children.Add(sourceView);
        Panel = new Border { Child = stack, Padding = new Thickness(12), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
        Panel.SetResourceReference(Border.BackgroundProperty, "Surface");
        Panel.SetResourceReference(Border.BorderBrushProperty, "Line");
    }

    public void ShowImage(BitmapSource bitmap)
    {
        image.Source = bitmap;
        image.Visibility = Visibility.Visible;
        status.Text = "Mermaid";
        status.Margin = new Thickness(0, 0, 0, 6);
    }

    public void ShowError(string message)
    {
        status.Text = "Mermaid 표시 실패: " + (message.Length > 400 ? message[..400] + "…" : message);
        status.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        sourceView.IsExpanded = true;
    }
}
