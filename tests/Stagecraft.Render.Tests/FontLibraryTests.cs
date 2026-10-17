using SkiaSharp;
using Stagecraft.Render.Text;
using Xunit;

public class FontLibraryTests
{
    [Theory]
    [InlineData(FontRole.Ui, 400, "Inter")]
    [InlineData(FontRole.Ui, 700, "Inter")]
    [InlineData(FontRole.Display, 800, "Inter")]
    [InlineData(FontRole.Mono, 400, "JetBrains Mono")]
    public void Bundled_fonts_load_instead_of_system_fallbacks(FontRole role, int weight, string family)
    {
        var face = FontLibrary.Get(role, weight);
        Assert.Equal(family, face.FamilyName);
        Assert.True(FontLibrary.IsBundled(face), "fell back to a system font");
    }

    [Fact]
    public void Nearest_weight_is_used()
    {
        Assert.Equal(600, FontLibrary.Get(FontRole.Ui, 640).FontStyle.Weight);
        Assert.Equal(400, FontLibrary.Get(FontRole.Ui, 100).FontStyle.Weight);
        Assert.Equal(800, FontLibrary.Get(FontRole.Display, 900).FontStyle.Weight);
    }

    [Fact]
    public void Typefaces_are_cached_and_shared()
    {
        Assert.Same(FontLibrary.Get(FontRole.Ui, 400), FontLibrary.Get(FontRole.Ui, 400));
    }

    [Fact]
    public void Text_renders_with_the_bundled_face()
    {
        using var surface = SKSurface.Create(new SKImageInfo(200, 60));
        using var font = new SKFont(FontLibrary.Get(FontRole.Ui, 600), 32);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        surface.Canvas.Clear(SKColors.Black);
        surface.Canvas.DrawText("Stage", 10, 44, font, paint);
        using var pixels = surface.PeekPixels();
        var lit = 0;
        for (var y = 0; y < 60; y++)
            for (var x = 0; x < 200; x++)
                if (pixels.GetPixelColor(x, y).Red > 128) lit++;
        Assert.InRange(lit, 300, 6000);
    }
}
