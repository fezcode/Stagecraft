using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Stagecraft.Studio.Design;

/// <summary>Small builders for the Studio's code-built views, so every page uses the same type, spacing and surfaces.</summary>
internal static class Ui
{
    public static readonly FontFamily Body = new("avares://Stagecraft.Studio/Assets/Fonts#DM Sans");
    public static readonly FontFamily Display = new("avares://Stagecraft.Studio/Assets/Fonts#Manrope");
    public static readonly FontFamily Code = new("avares://Stagecraft.Studio/Assets/Fonts#JetBrains Mono");

    public static TextBlock Text(string text, double size = 13, Func<Palette, string>? role = null, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Tokens.Brush(role ?? (p => p.Text)),
        FontWeight = weight ?? FontWeight.Normal,
        FontFamily = size >= 18 ? Display : Body,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Muted(string text, double size = 12) => Text(text, size, p => p.Muted);

    public static TextBlock Heading(string text, double size = 26) => Text(text, size, p => p.TextBright, FontWeight.SemiBold);

    public static StackPanel Stack(double spacing = 12, params Control[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    public static StackPanel Row(double spacing = 10, params Control[] children)
    {
        var panel = Stack(spacing, children);
        panel.Orientation = Orientation.Horizontal;
        panel.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }

    public static Border Card(Control child, double padding = 20, Func<Palette, string>? background = null) => new()
    {
        Child = child,
        Padding = new Thickness(padding),
        CornerRadius = new CornerRadius(10),
        BorderThickness = new Thickness(1),
        BorderBrush = Tokens.Brush(p => p.Line),
        Background = Tokens.Brush(background ?? (p => p.Card)),
    };

    public static Button Button(string text, Action action, string style = "", bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(action);
        var button = new Button { Content = text, IsEnabled = enabled };
        foreach (var cls in style.Split(' ', StringSplitOptions.RemoveEmptyEntries)) button.Classes.Add(cls);
        if (style.Contains("nav", StringComparison.Ordinal)) button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Click += (_, _) => action();
        Avalonia.Automation.AutomationProperties.SetName(button, text);
        return button;
    }

    /// <summary>A button with a stroked glyph before its label; the glyph follows the button's foreground.</summary>
    public static Button IconButton(string glyph, string text, Action action, string style = "")
    {
        var button = Button(text, action, style);
        var icon = Glyph(glyph, 14, 1.5);
        icon.Bind(Shape.StrokeProperty, new Avalonia.Data.Binding("Foreground") { Source = button });
        button.Content = text.Length == 0 ? icon : Row(8, icon, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        if (text.Length == 0) ToolTip.SetTip(button, style);
        return button;
    }

    public static Path Glyph(string data, double size = 10, double thickness = 1.2) => new()
    {
        Data = Geometry.Parse(data),
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        StrokeThickness = thickness,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static Grid Between(Control left, Control right)
    {
        ArgumentNullException.ThrowIfNull(right);
        right.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        grid.Children.Add(left);
        grid.Children.Add(right);
        Grid.SetColumn(right, 1);
        return grid;
    }

    public static Border Separator(double vertical = 6) => new() { Height = 1, Background = Tokens.Brush(p => p.Line), Margin = new Thickness(0, vertical) };

    public static Ellipse Dot(Func<Palette, string> role, double size = 7) => new()
    {
        Width = size,
        Height = size,
        Fill = Tokens.Brush(role),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A small rounded label, e.g. a status or a key chord.</summary>
    public static Border Chip(string text, Func<Palette, string> foreground, Func<Palette, string> background) => new()
    {
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = Tokens.Brush(foreground), FontFamily = Body, FontWeight = FontWeight.Medium },
        Background = Tokens.Brush(background),
        CornerRadius = new CornerRadius(5),
        Padding = new Thickness(7, 2),
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static string Seconds(double seconds) =>
        seconds >= 60
            ? $"{(int)(seconds / 60)}:{seconds % 60:00.0}".Replace(',', '.')
            : seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";
}
