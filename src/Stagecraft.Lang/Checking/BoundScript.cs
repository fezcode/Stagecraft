using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Checking;

public sealed record HeaderInfo
{
    public string? Title { get; init; }
    public StringLiteral? Output { get; init; }

    /// <summary>0 = use the target's size.</summary>
    public int CanvasWidth { get; init; }

    public int CanvasHeight { get; init; }
    public double Fps { get; init; } = 60;
    public double Speed { get; init; } = 1;
    public string? Theme { get; init; }
    public string? Preset { get; init; }

    /// <summary>A file-level <c>cursor …</c> statement: the default cursor of the render.</summary>
    public BoundStatement? DefaultCursor { get; init; }
}

public sealed record WindowMatch(MatchString? Title, string? Process, string? ClassName);

public sealed record PlaceSpec(MonitorRef? Monitor, WindowPointTarget? At, (int W, int H)? Size);

public sealed record PartDecl(string Part, string Role, Selector Selector);

/// <summary>A <c>target "…" { }</c> block: an application the run drives.</summary>
public sealed record TargetDecl(string Name, SourceSpan Span)
{
    public StringLiteral? Launch { get; init; }
    public StringLiteral? Args { get; init; }
    public StringLiteral? Cwd { get; init; }
    public bool Attach { get; init; }
    public IReadOnlyList<Assignment> Env { get; init; } = [];
    public WindowMatch? Window { get; init; }
    public PlaceSpec? Place { get; init; }
    public Condition? Ready { get; init; }
    public double ReadyTimeout { get; init; } = 20;
    public bool CloseOnFinish { get; init; } = true;

    /// <summary>Role name → selector template (may contain <see cref="ParameterName"/>).</summary>
    public IReadOnlyDictionary<string, Selector> Roles { get; init; } = new Dictionary<string, Selector>();

    public IReadOnlyList<PartDecl> Parts { get; init; } = [];
}

public enum CaptureKind { Window, Monitor, Region }

public sealed record CaptureDecl(CaptureKind Kind, string? TargetName, MonitorRef? Monitor, WindowPointTarget? RegionOrigin,
                                 (int W, int H)? RegionSize, SourceSpan Span);

public sealed record MarkerDecl(string Name, TargetExpr Target, string Path, SourceSpan Span);

/// <summary>A checked script: header, targets, capture, markers and scenes of bound statements.</summary>
public sealed class BoundScript
{
    public required string Path { get; init; }
    public required HeaderInfo Header { get; init; }
    public required IReadOnlyList<TargetDecl> Targets { get; init; }

    /// <summary>Explicit, or the first target's window.</summary>
    public CaptureDecl? Capture { get; init; }

    public required IReadOnlyDictionary<string, MarkerDecl> Markers { get; init; }

    /// <summary>Each a <c>scene</c> statement; top-level actions form an implicit scene named after the file.</summary>
    public required IReadOnlyList<BoundStatement> Scenes { get; init; }

    /// <summary>File-level <c>set</c> options.</summary>
    public IReadOnlyDictionary<string, object> Settings { get; init; } = new Dictionary<string, object>();
}

public sealed record CheckResult(ParseResult Parsed, BoundScript Script, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}
