namespace Stagecraft.Timeline;

/// <summary>An integer pixel coordinate (either capture-relative or virtual-desktop screen space).</summary>
public readonly record struct PixelPoint(int X, int Y)
{
    public int[] ToArray() => [X, Y];

    public static PixelPoint FromArray(IReadOnlyList<int> coords)
    {
        ArgumentNullException.ThrowIfNull(coords);
        return coords.Count >= 2 ? new PixelPoint(coords[0], coords[1]) : default;
    }
}

/// <summary>A floating-point pixel coordinate used by interpolated cursor queries.</summary>
public readonly record struct FractionalPoint(double X, double Y);

/// <summary>An integer pixel rectangle [X, Y, Width, Height].</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public bool Contains(PixelPoint pt) => pt.X >= X && pt.X < Right && pt.Y >= Y && pt.Y < Bottom;

    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;

    public PixelPoint ToRelative(PixelPoint screen) => new(screen.X - X, screen.Y - Y);

    public PixelRect ToRelative(PixelRect screen) => new(screen.X - X, screen.Y - Y, screen.Width, screen.Height);

    public int[] ToArray() => [X, Y, Width, Height];

    public static PixelRect FromArray(IReadOnlyList<int> coords)
    {
        ArgumentNullException.ThrowIfNull(coords);
        return coords.Count >= 4 ? new PixelRect(coords[0], coords[1], coords[2], coords[3]) : default;
    }
}
