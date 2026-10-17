using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Stagecraft.Studio.Design;

namespace Stagecraft.Studio.Shell;

/// <summary>A choice in a dialog. The first primary choice answers Enter; Escape answers the cancel choice.</summary>
internal sealed record DialogChoice(string Id, string Text, string Style = "", bool IsCancel = false);

/// <summary>
/// Hosts the window content and shows dialogs as a card over a dimmed page, inside the window (no extra OS window,
/// so it inherits the chrome and works in headless tests).
/// </summary>
internal sealed class DialogHost : Panel
{
    readonly Border scrim;
    readonly ContentControl card = new();
    TaskCompletionSource<string?>? pending;
    IReadOnlyList<DialogChoice> choices = [];

    public DialogHost(Control content)
    {
        Children.Add(content);
        scrim = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(170, 6, 5, 9)),
            IsVisible = false,
            Child = card,
        };
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(scrim);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // On the window, so Escape works even when nothing inside the dialog has focus.
        TopLevel.GetTopLevel(this)?.AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        TopLevel.GetTopLevel(this)?.RemoveHandler(KeyDownEvent, OnKeyDown);
        base.OnDetachedFromVisualTree(e);
    }

    public bool IsOpen => scrim.IsVisible;

    /// <summary>The open dialog's title (for tests and accessibility).</summary>
    public string? OpenTitle { get; private set; }

    public Task<string?> ShowAsync(string title, Control body, params DialogChoice[] buttons)
    {
        pending?.TrySetResult(null);
        pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        choices = buttons;
        OpenTitle = title;
        var row = Ui.Row(8);
        row.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var choice in buttons) row.Children.Add(Ui.Button(choice.Text, () => Answer(choice.Id), choice.Style));
        var heading = Ui.Heading(title, 19);
        card.Content = new Border
        {
            Width = 520,
            Padding = new Thickness(26, 24),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            BorderBrush = Tokens.Brush(p => p.LineStrong),
            Background = Tokens.Brush(p => p.Sidebar),
            BoxShadow = BoxShadows.Parse("0 24 60 0 #A0000000"),
            Child = Ui.Stack(18, heading, body, row),
        };
        scrim.IsVisible = true;
        if (row.Children.LastOrDefault() is Button last) last.Focus();
        return pending.Task;
    }

    /// <summary>Answers the open dialog as if the choice was clicked (tests, and the run ending under a prompt).</summary>
    public void Answer(string? id)
    {
        scrim.IsVisible = false;
        card.Content = null;
        OpenTitle = null;
        var p = pending;
        pending = null;
        p?.TrySetResult(id);
    }

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsOpen) return;
        if (e.Key == Key.Escape)
        {
            Answer(choices.FirstOrDefault(c => c.IsCancel)?.Id);
            e.Handled = true;
        }
    }
}
