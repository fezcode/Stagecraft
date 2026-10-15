using Stagecraft.Lang.Diagnostics;
using Xunit;

public class SuggestTests
{
    [Fact]
    public void Finds_close_names()
    {
        var names = new[] { "arrow-modern", "arrow-classic", "hand" };
        Assert.Equal("arrow-modern", Suggest.Best("arrow-modrn", names));
        Assert.Null(Suggest.Best("zzzzzz", names));
    }

    [Fact]
    public void DidYouMean_formats_the_hint()
    {
        Assert.Equal("; did you mean `Merge Into`?", Suggest.DidYouMean("Merge in", ["Merge Into", "Close"]));
        Assert.Equal("", Suggest.DidYouMean("qqq", ["Close"]));
    }

    [Fact]
    public void Distance_is_case_insensitive() => Assert.Equal(0, Suggest.Distance("Hand", "hand"));
}
