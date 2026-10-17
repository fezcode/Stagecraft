using SkiaSharp;
using Stagecraft.Timeline;

namespace Stagecraft.Render.Geometry;

/// <summary>An axis-aligned rectangle in double precision (capture-space or canvas px).</summary>
public readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public FractionalPoint Center => new(CenterX, CenterY);
    public bool IsEmpty => W <= 0 || H <= 0;

    public static Box? FromArray(IReadOnlyList<int>? values) =>
        values is { Count: >= 4 } ? new Box(values[0], values[1], values[2], values[3]) : null;

    public static Box FromCenter(double cx, double cy, double w, double h) => new(cx - w / 2, cy - h / 2, w, h);

    public Box Inflate(double dx, double dy) => new(X - dx, Y - dy, W + 2 * dx, H + 2 * dy);

    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;

    public bool Intersects(Box o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;

    public Box Intersect(Box o)
    {
        var x0 = Math.Max(X, o.X);
        var y0 = Math.Max(Y, o.Y);
        var x1 = Math.Min(Right, o.Right);
        var y1 = Math.Min(Bottom, o.Bottom);
        return x1 > x0 && y1 > y0 ? new Box(x0, y0, x1 - x0, y1 - y0) : new Box(x0, y0, 0, 0);
    }

    public Box Union(Box o)
    {
        var x0 = Math.Min(X, o.X);
        var y0 = Math.Min(Y, o.Y);
        return new Box(x0, y0, Math.Max(Right, o.Right) - x0, Math.Max(Bottom, o.Bottom) - y0);
    }

    public static Box Lerp(Box a, Box b, double u) =>
        new(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u, a.W + (b.W - a.W) * u, a.H + (b.H - a.H) * u);

    public SKRect ToSk() => new((float)X, (float)Y, (float)Right, (float)Bottom);
}
