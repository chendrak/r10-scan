using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace R10.App;

/// <summary>A small window that asks for a yes, or for a name when there is no explanation to show.</summary>
internal sealed class Question : Window
{
    private readonly TextBox? box;
    public string? Answer => box?.Text;

    public Question(string title, string? detail, string yes)
    {
        (Title, Width, SizeToContent, CanResize, ShowInTaskbar, WindowStartupLocation) = (title, 420, SizeToContent.Height, false, false, WindowStartupLocation.CenterOwner);
        // A question about losing something is answered with "no" by the Return key. A name is saved by it.
        var no = new Button { Content = detail == null ? "Cancel" : "Go Back", IsCancel = true, IsDefault = detail != null };
        var ok = new Button { Content = yes, IsDefault = detail == null };
        no.Click += (_, _) => Close(false);
        ok.Click += (_, _) => Close(true);
        var stack = new StackPanel { Margin = new(20), Spacing = 12, Children = { new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap } } };
        stack.Children.Add(detail == null ? box = new TextBox { PlaceholderText = "Name" } : new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, ok } });
        Content = stack;
        Opened += (_, _) => { if (box != null) box.Focus(); else no.Focus(); };
    }
}
