using Stagecraft.Render.Directives;
using Stagecraft.Render.Themes;
using Stagecraft.Timeline;

namespace Stagecraft.Render.Cursor;

/// <summary>The cursor options in force from a time on: the preset's, then each <c>cursor …</c> directive's changes.</summary>
public sealed record CursorConfig
{
    public string Style { get; init; } = "arrow-modern";
    public string? File { get; init; }
    public FractionalPoint? Hotspot { get; init; }
    public double Size { get; init; } = 1.0;
    public string? Color { get; init; }
    public TiltMode Tilt { get; init; } = TiltMode.On;
    public bool Trail { get; init; }
    public bool Ripple { get; init; } = true;
    public double HideWhenIdle { get; init; }
    public bool Stretch { get; init; }
    public double Smooth { get; init; }
    public bool ScaleWithZoom { get; init; }

    public static CursorConfig FromPreset(CursorSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new CursorConfig
        {
            Style = s.Style,
            Size = s.Size,
            Color = s.Color,
            Tilt = s.Tilt switch { "off" => TiltMode.Off, "full" => TiltMode.Full, _ => TiltMode.On },
            Trail = s.Trail,
            Ripple = s.Ripple,
            HideWhenIdle = s.HideWhenIdle,
            Stretch = s.Stretch,
            ScaleWithZoom = s.ScaleWithZoom,
        };
    }

    /// <summary>A directive replaces the style and only the options it states; the rest carry over.</summary>
    public CursorConfig Apply(CursorDirective d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var custom = d.Style == "custom";
        return this with
        {
            Style = d.Style,
            File = custom ? d.File : null,
            Hotspot = custom ? d.Hotspot : null,
            Size = d.Size ?? Size,
            Color = d.Color ?? Color,
            Tilt = d.Tilt ?? Tilt,
            Trail = d.Trail ?? Trail,
            Ripple = d.Ripple ?? Ripple,
            HideWhenIdle = d.HideWhenIdle ?? HideWhenIdle,
            Stretch = d.Stretch ?? Stretch,
            Smooth = d.Smooth ?? Smooth,
            ScaleWithZoom = d.ScaleWithZoom ?? ScaleWithZoom,
        };
    }
}
