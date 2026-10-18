using SkiaSharp;
using Stagecraft.Render.Themes;
using Stagecraft.Slides.Assets;
using Stagecraft.Slides.Theming;
using Xunit;
using ZXing;

namespace Stagecraft.Slides.Tests;

public sealed class SlideAssetTests
{
    static SKBitmap Render(int w, int h, Action<SKCanvas> draw)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(new SKColor(14, 16, 23));
        draw(canvas);
        return bmp;
    }

    [Theory]
    [InlineData("midnight")]
    [InlineData("daylight")]
    public void Qr_DecodesToTheEncodedText(string themeName)
    {
        const string url = "https://github.com/fezcode/clockt";
        var theme = SlideTheme.For(RenderTheme.Resolve(themeName), 600, 600);
        using var bmp = Render(600, 600, c => QrRenderer.Draw(c, new SKRect(100, 100, 500, 500), url, theme, 1f));
        var source = new RGBLuminanceSource(bmp.Bytes, bmp.Width, bmp.Height, RGBLuminanceSource.BitmapFormat.BGRA32);
        var reader = new BarcodeReaderGeneric { Options = { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true } };
        var result = reader.Decode(source);
        Assert.NotNull(result);
        Assert.Equal(url, result.Text);
    }

    [Fact]
    public void Qr_MatrixIsQRCodersAndRenderingIsDeterministic()
    {
        var m = QrRenderer.Matrix("https://example.com");
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode("https://example.com", QRCoder.QRCodeGenerator.ECCLevel.Q);
        Assert.Equal(data.ModuleMatrix.Count - 8, m.GetLength(0)); // QRCoder adds a 4-module quiet zone per side
        for (var y = 0; y < m.GetLength(0); y++)
        {
            for (var x = 0; x < m.GetLength(1); x++) Assert.Equal(data.ModuleMatrix[y + 4][x + 4], m[y, x]);
        }

        var theme = SlideTheme.For(RenderTheme.Resolve("midnight"), 300, 300);
        using var a = Render(300, 300, c => QrRenderer.Draw(c, new SKRect(20, 20, 280, 280), "hello", theme, 1f));
        using var b = Render(300, 300, c => QrRenderer.Draw(c, new SKRect(20, 20, 280, 280), "hello", theme, 1f));
        Assert.Equal(a.Bytes, b.Bytes);
    }

    [Fact]
    public void LucideIcons_AreBundledAndRenderTinted()
    {
        Assert.True(SlideIcons.Count("lucide") > 1500);
        Assert.True(SlideIcons.Exists("lucide:git-merge"));
        Assert.True(SlideIcons.Exists("phosphor:rocket"));
        Assert.False(SlideIcons.Exists("lucide:definitely-not-an-icon"));

        var tint = new SKColor(255, 80, 40);
        using var bmp = Render(96, 96, c => SlideIcons.Draw(c, "lucide:git-merge", new SKRect(0, 0, 96, 96), tint, null, null));
        var tinted = 0;
        for (var y = 0; y < 96; y++)
        {
            for (var x = 0; x < 96; x++)
            {
                var p = bmp.GetPixel(x, y);
                if (p.Red > 200 && p.Green < 120) tinted++;
            }
        }
        Assert.True(tinted > 200, $"{tinted} tinted pixels");
    }

    [Fact]
    public void MissingIconOrLogo_WarnsAndStillDraws()
    {
        var warnings = new List<string>();
        using var bmp = Render(64, 64, c => SlideIcons.Draw(c, "lucide:no-such-icon", new SKRect(0, 0, 64, 64), SKColors.White, null, warnings));
        Assert.Contains(warnings, w => w.Contains("no-such-icon", StringComparison.Ordinal));

        warnings.Clear();
        Assert.Null(SlideLogos.Load(Path.Combine(Path.GetTempPath(), "nope", "missing-logo.svg"), warnings));
        Assert.Contains(warnings, w => w.Contains("missing-logo.svg", StringComparison.Ordinal));
    }

    [Fact]
    public void SvgLogo_LoadsFromFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stagecraft-logo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "logo.svg");
            File.WriteAllText(path, "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><rect width=\"10\" height=\"10\" fill=\"#00ff00\"/></svg>");
            var logo = SlideLogos.Load(path, []);
            Assert.NotNull(logo);
            using var bmp = Render(40, 40, c => logo!.Draw(c, new SKRect(0, 0, 40, 40), 1f));
            Assert.Equal(new SKColor(0, 255, 0), bmp.GetPixel(20, 20));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
