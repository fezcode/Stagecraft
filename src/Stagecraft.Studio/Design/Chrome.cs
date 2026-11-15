using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Stagecraft.Studio.Design;

/// <summary>
/// The Studio draws its own window frame (like Airlift). The client area extends over the system decorations,
/// so Windows keeps the resize border, shadow and snap layouts while everything visible belongs to the app.
/// Element roles tell the platform which controls stand in for the caption buttons.
/// </summary>
internal static class Chrome
{
    public const double Height = 38;
    const string MinimizeGlyph = "M0 5 L10 5";
    const string MaximizeGlyph = "M0.5 0.5 L9.5 0.5 L9.5 9.5 L0.5 9.5 Z";
    const string RestoreGlyph = "M2.5 2.5 L2.5 0.5 L9.5 0.5 L9.5 7.5 L7.5 7.5 M0.5 2.5 L7.5 2.5 L7.5 9.5 L0.5 9.5 Z";
    public const string CloseGlyph = "M0.5 0.5 L9.5 9.5 M9.5 0.5 L0.5 9.5";

    public static void Extend(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.WindowDecorations = WindowDecorations.BorderOnly;
        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaTitleBarHeightHint = -1;
    }

    /// <summary>A maximized window hangs its resize border off-screen; content steps inside that margin.</summary>
    public static void KeepInsideScreen(Window window, Layoutable content)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(content);
        void Apply() => content.Margin = window.OffScreenMargin;
        window.PropertyChanged += (_, e) => { if (e.Property == Window.WindowStateProperty) Apply(); };
        window.Resized += (_, _) => Apply();
        Apply();
    }

    public static void Draggable(Control control) =>
        WindowDecorationProperties.SetElementRole(control, WindowDecorationsElementRole.TitleBar);

    public static void ToggleMaximized(Window window) =>
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    public static Border TitleBar(Window window, Control? lead = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        var strip = new Grid();
        if (lead is not null)
        {
            lead.HorizontalAlignment = HorizontalAlignment.Left;
            lead.VerticalAlignment = VerticalAlignment.Center;
            lead.Margin = new Thickness(18, 0, 0, 0);
            strip.Children.Add(lead);
        }
        var buttons = new StackPanel { Name = "WindowButtons", Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Caption(MinimizeGlyph, "Minimize", WindowDecorationsElementRole.MinimizeButton, () => window.WindowState = WindowState.Minimized));
        var maximize = Caption(MaximizeGlyph, "Maximize", WindowDecorationsElementRole.MaximizeButton, () => ToggleMaximized(window));
        var glyph = (Path)maximize.Content!;
        void Sync()
        {
            var maximized = window.WindowState == WindowState.Maximized;
            glyph.Data = Geometry.Parse(maximized ? RestoreGlyph : MaximizeGlyph);
            var name = maximized ? "Restore" : "Maximize";
            ToolTip.SetTip(maximize, name);
            Avalonia.Automation.AutomationProperties.SetName(maximize, name);
        }
        window.PropertyChanged += (_, e) => { if (e.Property == Window.WindowStateProperty) Sync(); };
        Sync();
        buttons.Children.Add(maximize);
        buttons.Children.Add(Caption(CloseGlyph, "Close", WindowDecorationsElementRole.CloseButton, () => window.Close(), "close"));
        strip.Children.Add(buttons);
        var border = new Border { Name = "WindowChrome", Height = Height, Background = Brushes.Transparent, Child = strip };
        Draggable(border);
        border.DoubleTapped += (_, _) => ToggleMaximized(window);
        return border;
    }

    static Button Caption(string glyph, string name, WindowDecorationsElementRole role, Action action, string style = "")
    {
        var button = Ui.Button("", action, "chrome " + style);
        var path = Ui.Glyph(glyph, 10, 1.1);
        // Caption glyphs are drawn in a 10×10 box already. Uniform stretch would scale the flat minimize line
        // (zero height) by infinity and draw nothing, so draw them unscaled.
        path.Stretch = Stretch.None;
        path.Bind(Shape.StrokeProperty, new Avalonia.Data.Binding("Foreground") { Source = button });
        button.Content = path;
        WindowDecorationProperties.SetElementRole(button, role);
        ToolTip.SetTip(button, name);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        return button;
    }
}
