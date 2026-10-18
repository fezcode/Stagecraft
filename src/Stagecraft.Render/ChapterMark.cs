namespace Stagecraft.Render;

/// <summary>A chapter at an output time (YouTube <c>chapters.txt</c>, MP4 chapters).</summary>
public sealed record ChapterMark(string Title, double OutputTimeSeconds);
