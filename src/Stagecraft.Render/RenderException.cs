namespace Stagecraft.Render;

public enum RenderErrorKind
{
    /// <summary>Bad render settings: unknown preset or theme, invalid size, unsupported format.</summary>
    Settings,

    /// <summary>The take is missing files or its video cannot be decoded.</summary>
    Input,

    /// <summary>FFmpeg refused or failed to encode the output.</summary>
    Encoder,
}

/// <summary>A render failure with a message fit for the user (FFmpeg's stderr tail included when relevant).</summary>
public sealed class RenderException(RenderErrorKind kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public RenderErrorKind Kind { get; } = kind;
}
