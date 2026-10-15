namespace Stagecraft.Lang.Registry;

static partial class Catalog
{
    /// <summary>Slide-body elements (spec 04 §2). Phase 1 checks names and keeps arguments for phase 3.</summary>
    static IEnumerable<VerbSpec> Slides()
    {
        const StatementKind S = StatementKind.SlideElement;
        foreach (var name in new[] { "kicker", "title", "subtitle", "body", "quote", "author", "code", "image", "video", "logo", "qr", "id", "label", "stat" })
        {
            yield return new(name, S, Ctx.Slide)
            {
                Positionals = [Req("text", ValueType.String)], AllowRest = true, Summary = $"Slide element `{name}`",
            };
        }
        yield return new("bullets", S, Ctx.Slide) { Positionals = [Req("items", ValueType.StringList)], AllowRest = true, Summary = "Bullet list" };
        yield return new("icon", S, Ctx.Slide) { Positionals = [Req("icon", ValueType.Icon)], AllowRest = true, Summary = "Icon from a bundled set (lucide:\"git-merge\")" };
        foreach (var name in new[] { "media", "chip", "shape", "text", "background", "divider" })
        {
            yield return new(name, S, Ctx.Slide) { AllowRest = true, Summary = $"Slide element `{name}`" };
        }
        yield return new("animate", S, Ctx.Slide)
        {
            Positionals = [Req("element", ValueType.Word)], AllowRest = true, Summary = "Animate an element: entrance, emphasis, stagger",
        };
        yield return new("group", S, Ctx.Slide) { Block = BlockRule.Optional, BlockContext = Ctx.Slide, AllowRest = true, Summary = "Group elements" };
        foreach (var side in new[] { "left", "right" })
        {
            yield return new(side, S, Ctx.Slide)
            {
                Block = BlockRule.Required, BlockContext = Ctx.Slide, AllowRest = true, Summary = $"The {side} half of a split slide",
            };
        }
    }
}
