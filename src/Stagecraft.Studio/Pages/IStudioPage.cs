using Avalonia.Controls;
using Avalonia.Input;

namespace Stagecraft.Studio.Pages;

/// <summary>A page of the Studio: its body, its header actions, and how it reacts to session changes.</summary>
internal interface IStudioPage
{
    Control View { get; }

    Control? HeaderActions { get; }

    /// <summary>The session changed (project, script or takes): rebuild what depends on it.</summary>
    void Refresh();

    /// <summary>A newer analysis of the open script arrived (on the UI thread).</summary>
    void AnalysisChanged() { }

    void KeyDown(KeyEventArgs e) { }

    /// <summary>False while something must finish first (a run in progress).</summary>
    bool CanClose() => true;
}
