using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Stagecraft.Render;
using Stagecraft.Studio.ViewModels;

namespace Stagecraft.Studio.Views;

/// <summary>
/// Stagecraft Studio main desktop window (spec 05 §3):
/// Toolbar (Rehearse, Record, Stop, Preset selector, Format, Render), Left Pane (Outline, Targets, Markers),
/// Center Pane (Script Editor + Problems), Right Pane (Live Preview + Inspector), and Bottom Pane (Multi-track Timeline + Playhead Scrubber).
/// </summary>
public sealed class MainWindow : Window
{
    public StudioMainViewModel ViewModel { get; }
    public Button RehearseButton { get; }
    public Button RecordButton { get; }
    public Button StopButton { get; }
    public Button FormatButton { get; }
    public Button RenderButton { get; }
    public ComboBox PresetSelector { get; }
    public TextBox ScriptEditorTextBox { get; }
    public ListBox OutlineListBox { get; }
    public TextBlock ProblemsHeaderText { get; }
    public ListBox ProblemsListBox { get; }
    public Image PreviewImage { get; }
    public TextBlock PreviewTimeText { get; }
    public ListBox TimelineListBox { get; }
    public Slider PlayheadSlider { get; }
    public TextBlock DriftBannerText { get; }
    public TextBlock StatusTextBlock { get; }

    public MainWindow()
        : this(new StudioMainViewModel())
    {
    }

    public MainWindow(StudioMainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ViewModel = viewModel;
        DataContext = viewModel;

        Title = "Stagecraft Studio";
        Width = 1360;
        Height = 860;
        Background = new SolidColorBrush(Color.Parse("#0F1117"));

        // 1. Top Toolbar
        RehearseButton = CreateToolbarButton("Rehearse", "RehearseButton", "#1E293B");
        RehearseButton.Click += (_, _) =>
        {
            ViewModel.RunControls.SimulateRunProgress("Rehearse", 1, 0.0);
            RefreshUiFromViewModel();
        };

        RecordButton = CreateToolbarButton("Record", "RecordButton", "#991B1B");
        RecordButton.Click += (_, _) =>
        {
            ViewModel.RunControls.SimulateRunProgress("Record", 1, 0.0);
            RefreshUiFromViewModel();
        };

        StopButton = CreateToolbarButton("Stop", "StopButton", "#334155");
        StopButton.Click += (_, _) =>
        {
            ViewModel.RunControls.StopRun();
            RefreshUiFromViewModel();
        };

        FormatButton = CreateToolbarButton("Format", "FormatButton", "#1E293B");
        FormatButton.Click += (_, _) =>
        {
            ViewModel.Editor.FormatDocument();
            if (ScriptEditorTextBox is not null)
            {
                ScriptEditorTextBox.Text = ViewModel.Editor.Text;
            }
            RefreshUiFromViewModel();
        };

        PresetSelector = new ComboBox
        {
            Name = "PresetSelector",
            ItemsSource = new[] { "screen-studio", "tutorial", "cinematic", "minimal", "raw" },
            SelectedItem = ViewModel.Preview.PresetName,
            Width = 150,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(PresetSelector, "PresetSelector");
        PresetSelector.SelectionChanged += (_, _) =>
        {
            if (PresetSelector.SelectedItem is string p)
            {
                ViewModel.Preview.PresetName = p;
                RefreshUiFromViewModel();
            }
        };

        RenderButton = CreateToolbarButton("Render", "RenderButton", "#4F46E5");
        RenderButton.Click += (_, _) =>
        {
            ViewModel.RenderQueue.EnqueueJob("takes/latest", ViewModel.Preview.PresetName, "mp4", "out/render.mp4");
            RefreshUiFromViewModel();
        };

        StatusTextBlock = new TextBlock
        {
            Name = "StatusTextBlock",
            Foreground = new SolidColorBrush(Color.Parse("#94A3B8")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        AutomationProperties.SetAutomationId(StatusTextBlock, "StatusTextBlock");

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(12, 8),
            Children =
            {
                RehearseButton,
                RecordButton,
                StopButton,
                FormatButton,
                PresetSelector,
                RenderButton,
                StatusTextBlock,
            },
        };

        // 2. Left Pane: Outline, Targets, Markers
        OutlineListBox = new ListBox
        {
            Name = "OutlineListBox",
            Background = new SolidColorBrush(Color.Parse("#161922")),
            Foreground = Brushes.White,
        };
        AutomationProperties.SetAutomationId(OutlineListBox, "OutlineListBox");

        var leftPane = new DockPanel
        {
            Margin = new Thickness(8),
            Children =
            {
                CreateSectionHeader("OUTLINE & TARGETS"),
                OutlineListBox,
            },
        };

        // 3. Center Pane: Script Editor + Problems list
        ScriptEditorTextBox = new TextBox
        {
            Name = "ScriptEditorTextBox",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Monospace"),
            FontSize = 13,
            Text = ViewModel.Editor.Text,
            Background = new SolidColorBrush(Color.Parse("#13161F")),
            Foreground = new SolidColorBrush(Color.Parse("#F1F5F9")),
            MinHeight = 320,
        };
        AutomationProperties.SetAutomationId(ScriptEditorTextBox, "ScriptEditorTextBox");
        ScriptEditorTextBox.TextChanged += (_, _) =>
        {
            var next = ScriptEditorTextBox.Text ?? "";
            if (!string.Equals(ViewModel.Editor.Text, next, StringComparison.Ordinal))
            {
                ViewModel.Editor.Text = next;
                RefreshUiFromViewModel();
            }
        };

        ProblemsHeaderText = new TextBlock
        {
            Name = "ProblemsHeaderText",
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(4, 6, 4, 4),
            Foreground = new SolidColorBrush(Color.Parse("#4ADE80")),
        };

        ProblemsListBox = new ListBox
        {
            Name = "ProblemsListBox",
            Height = 96,
            Background = new SolidColorBrush(Color.Parse("#161922")),
            Foreground = new SolidColorBrush(Color.Parse("#FCA5A5")),
        };
        AutomationProperties.SetAutomationId(ProblemsListBox, "ProblemsListBox");
        ProblemsListBox.SelectionChanged += (_, _) =>
        {
            var idx = ProblemsListBox.SelectedIndex;
            if (idx >= 0 && idx < ViewModel.Editor.Diagnostics.Count)
            {
                var diag = ViewModel.Editor.Diagnostics[idx];
                if (ViewModel.Editor.ApplyQuickFix(diag, 0))
                {
                    ScriptEditorTextBox.Text = ViewModel.Editor.Text;
                    RefreshUiFromViewModel();
                }
            }
        };

        var centerGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto,Auto"),
            Margin = new Thickness(4, 8),
        };
        Grid.SetRow(ScriptEditorTextBox, 0);
        Grid.SetRow(ProblemsHeaderText, 1);
        Grid.SetRow(ProblemsListBox, 2);
        centerGrid.Children.Add(ScriptEditorTextBox);
        centerGrid.Children.Add(ProblemsHeaderText);
        centerGrid.Children.Add(ProblemsListBox);

        // 4. Right Pane: Live Preview & Inspector
        PreviewImage = new Image
        {
            Name = "PreviewImage",
            Stretch = Stretch.Uniform,
            Height = 200,
        };
        AutomationProperties.SetAutomationId(PreviewImage, "PreviewImage");

        PreviewTimeText = new TextBlock
        {
            Name = "PreviewTimeText",
            Foreground = new SolidColorBrush(Color.Parse("#CBD5E1")),
            FontSize = 12,
        };

        var safeAreasToggle = new CheckBox
        {
            Content = "Show Safe Areas (90% / 95%)",
            Foreground = new SolidColorBrush(Color.Parse("#CBD5E1")),
            IsChecked = ViewModel.Preview.ShowSafeAreas,
        };
        safeAreasToggle.IsCheckedChanged += (_, _) =>
        {
            ViewModel.Preview.ShowSafeAreas = safeAreasToggle.IsChecked == true;
            RefreshUiFromViewModel();
        };

        var cursorPathToggle = new CheckBox
        {
            Content = "Show Cursor Trajectory",
            Foreground = new SolidColorBrush(Color.Parse("#CBD5E1")),
            IsChecked = ViewModel.Preview.ShowCursorPath,
        };
        cursorPathToggle.IsCheckedChanged += (_, _) =>
        {
            ViewModel.Preview.ShowCursorPath = cursorPathToggle.IsChecked == true;
            RefreshUiFromViewModel();
        };

        var previewBox = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#161922")),
            Padding = new Thickness(12),
            Margin = new Thickness(8),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    CreateSectionHeader("LIVE PREVIEW & INSPECTOR"),
                    new Border
                    {
                        Background = new SolidColorBrush(Color.Parse("#0B0D13")),
                        BorderBrush = new SolidColorBrush(Color.Parse("#2D3748")),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(4),
                        Child = PreviewImage,
                    },
                    PreviewTimeText,
                    safeAreasToggle,
                    cursorPathToggle,
                    new TextBlock
                    {
                        Text = $"Panic Hotkey: {ViewModel.RunControls.PanicKeyDisplay}",
                        Foreground = new SolidColorBrush(Color.Parse("#38BDF8")),
                    },
                },
            },
        };

        // 5. Bottom Pane: Multi-track Timeline + Scrubber + Drift Banner
        DriftBannerText = new TextBlock
        {
            Name = "DriftBannerText",
            Foreground = new SolidColorBrush(Color.Parse("#FBBF24")),
            Margin = new Thickness(12, 2),
            IsVisible = false,
        };
        AutomationProperties.SetAutomationId(DriftBannerText, "DriftBannerText");

        PlayheadSlider = new Slider
        {
            Name = "PlayheadSlider",
            Minimum = 0.0,
            Maximum = Math.Max(1.0, ViewModel.Timeline.DurationSeconds),
            Value = ViewModel.Timeline.PlayheadSeconds,
            Margin = new Thickness(12, 2),
        };
        AutomationProperties.SetAutomationId(PlayheadSlider, "PlayheadSlider");
        PlayheadSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty)
            {
                ViewModel.Timeline.PlayheadSeconds = PlayheadSlider.Value;
                RefreshUiFromViewModel();
            }
        };

        TimelineListBox = new ListBox
        {
            Name = "TimelineListBox",
            Height = 140,
            Background = new SolidColorBrush(Color.Parse("#13161F")),
            Foreground = new SolidColorBrush(Color.Parse("#E2E8F0")),
            Margin = new Thickness(12, 4),
        };
        AutomationProperties.SetAutomationId(TimelineListBox, "TimelineListBox");

        var bottomPane = new StackPanel
        {
            Children =
            {
                DriftBannerText,
                PlayheadSlider,
                TimelineListBox,
            },
        };

        // Main Workspace Grid
        var mainWorkspace = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("260,*,360"),
        };
        Grid.SetColumn(leftPane, 0);
        Grid.SetColumn(centerGrid, 1);
        Grid.SetColumn(previewBox, 2);
        mainWorkspace.Children.Add(leftPane);
        mainWorkspace.Children.Add(centerGrid);
        mainWorkspace.Children.Add(previewBox);

        var rootGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
        };
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(mainWorkspace, 1);
        Grid.SetRow(bottomPane, 2);
        rootGrid.Children.Add(toolbar);
        rootGrid.Children.Add(mainWorkspace);
        rootGrid.Children.Add(bottomPane);

        Content = rootGrid;
        RefreshUiFromViewModel();
    }

    public void RefreshUiFromViewModel()
    {
        OutlineListBox.ItemsSource = ViewModel.Editor.Outline
            .SelectMany(o => new[] { $"Scene: {o.Title} (L{o.Line})" }.Concat(o.Children.Select(c => $"  {c.Title} (L{c.Line})")))
            .ToList();

        var diagCount = ViewModel.Editor.Diagnostics.Count;
        ProblemsHeaderText.Text = diagCount == 0
            ? "PROBLEMS (0) — Script checks clean"
            : string.Create(CultureInfo.InvariantCulture, $"PROBLEMS ({diagCount}) — Click a diagnostic to apply Quick Fix");
        ProblemsHeaderText.Foreground = new SolidColorBrush(Color.Parse(diagCount == 0 ? "#4ADE80" : "#FCA5A5"));

        ProblemsListBox.ItemsSource = ViewModel.Editor.Diagnostics
            .Select(d => $"{d.Code} ({d.Span.Start.Line}:{d.Span.Start.Column}): {d.Message}")
            .ToList();

        TimelineListBox.ItemsSource = ViewModel.Timeline.Blocks
            .Select(b => string.Create(CultureInfo.InvariantCulture, $"[{b.Track}] {b.Label} ({b.StartSeconds:0.0}s..{b.EndSeconds:0.0}s)"))
            .ToList();

        PlayheadSlider.Maximum = Math.Max(1.0, ViewModel.Timeline.DurationSeconds);
        DriftBannerText.Text = ViewModel.Timeline.LiveActionDriftBanner;
        DriftBannerText.IsVisible = ViewModel.Timeline.HasLiveActionDrift;

        ViewModel.Preview.SyncFromScript(ViewModel.Editor, ViewModel.Timeline);
        var frame = ViewModel.Preview.RenderFrameAt(ViewModel.Timeline.PlayheadSeconds);
        PreviewImage.Source = ToWriteableBitmap(frame);
        PreviewTimeText.Text = string.Create(
            CultureInfo.InvariantCulture,
            $"Playhead: {ViewModel.Timeline.PlayheadSeconds:0.00}s / {ViewModel.Timeline.DurationSeconds:0.00}s ({frame.Width}×{frame.Height})");

        StatusTextBlock.Text = string.Create(
            CultureInfo.InvariantCulture,
            $"Mode: {ViewModel.RunControls.CurrentRunMode} | Preset: {ViewModel.Preview.PresetName} | Problems: {diagCount} | Jobs: {ViewModel.RenderQueue.Jobs.Count}");
    }

    static WriteableBitmap ToWriteableBitmap(RawCanvasFrame frame)
    {
        var wb = new WriteableBitmap(
            new PixelSize(frame.Width, frame.Height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);
        using var fb = wb.Lock();
        Marshal.Copy(frame.BgraPixels, 0, fb.Address, Math.Min(frame.BgraPixels.Length, fb.RowBytes * frame.Height));
        return wb;
    }

    static Button CreateToolbarButton(string label, string id, string hexBg)
    {
        var btn = new Button
        {
            Name = id,
            Content = label,
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(0), // Square corners for reliable headless hit-testing (spec 05 §1)
            Background = new SolidColorBrush(Color.Parse(hexBg)),
            Foreground = Brushes.White,
        };
        AutomationProperties.SetAutomationId(btn, id);
        return btn;
    }

    static TextBlock CreateSectionHeader(string title)
    {
        var tb = new TextBlock
        {
            Text = title,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.Parse("#94A3B8")),
            Margin = new Thickness(0, 0, 0, 6),
        };
        DockPanel.SetDock(tb, Dock.Top);
        return tb;
    }
}
