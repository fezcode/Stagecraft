using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Stagecraft.TargetApp;

/// <summary>Builders for TargetApp's controls, each with a stable automation id and name.</summary>
static class Fixtures
{
    public static readonly Color PanelColor = Color.FromRgb(38, 42, 54);
    public static readonly Color HoverColor = Color.FromRgb(70, 110, 70);
    public static readonly Color PatchDark = Color.FromRgb(20, 20, 20);
    public static readonly Color PatchLit = Color.FromRgb(40, 220, 60);

    public static T Named<T>(T control, string id, string name)
        where T : Control
    {
        AutomationProperties.SetAutomationId(control, id);
        AutomationProperties.SetName(control, name);
        return control;
    }

    /// <summary>
    /// A status text whose automation Name always equals its text, so UIA (and a script's
    /// <c>wait until ui[id="DropStatus"] text = "Dropped on Zone B"</c>) can read what it shows.
    /// </summary>
    public static TextBlock Status(string id, string initialText)
    {
        var text = new TextBlock { Text = initialText, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        Named(text, id, initialText);
        text.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) AutomationProperties.SetName(text, text.Text ?? "");
        };
        return text;
    }

    public static TextBlock Label(string text, IBrush? foreground = null) => new()
    {
        Text = text,
        Foreground = foreground ?? Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static TabItem Tab(string name, string contentText) =>
        Named(new TabItem { Header = name, Content = Label(contentText) }, $"tab-{name}", name);

    public static ListBoxItem ListItem(string name) =>
        Named(new ListBoxItem { Content = name }, $"item-{name}", name);

    public static MenuItem MenuEntry(string name, Action onClick)
    {
        var item = Named(new MenuItem { Header = name }, "menu-" + name.Replace(' ', '-').ToLowerInvariant(), name);
        item.Click += (_, _) => onClick();
        return item;
    }

    public static Border DropZone(string label, string id) => Named(
        new Border
        {
            Width = 140,
            Height = 48,
            Background = new SolidColorBrush(PanelColor),
            Child = Label(label),
        },
        id,
        label);

    /// <summary>
    /// A custom pane exposed with ControlType Custom and an id like <c>pane:worker</c>, so scripts can teach the
    /// resolver <c>role pane = ui[type=Custom, id="pane:{name}"]</c> and <c>part header of pane = ui[id="pane-header"]</c>.
    /// </summary>
    public static (Border Pane, TextBlock Header) Pane(string name)
    {
        var header = Named(Label(name + " header"), "pane-header", name + " header");
        AutomationProperties.SetAccessibilityView(header, AccessibilityView.Control);
        var body = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new Border { Background = new SolidColorBrush(Color.FromRgb(56, 62, 80)), Height = 24, Child = header },
                Label(name + " body"),
            },
        };
        var pane = Named(
            new Border { Width = 180, Height = 80, Background = new SolidColorBrush(PanelColor), Child = body },
            "pane:" + name,
            name);
        AutomationProperties.SetControlTypeOverride(pane, AutomationControlType.Custom);
        AutomationProperties.SetAccessibilityView(pane, AccessibilityView.Control);
        return (pane, header);
    }
}
