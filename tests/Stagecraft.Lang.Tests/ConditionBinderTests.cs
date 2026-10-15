using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Semantics;
using Xunit;

public class ConditionBinderTests
{
    [Fact]
    public void Element_state_and_stops_before_options()
    {
        var (c, ctx) = ValueBinderTests.Cur("ui:\"New Terminal\" visible timeout 20s");
        var cond = ConditionBinder.Bind(c, ctx);
        Assert.Equal(ElementState.Visible, Assert.IsType<ElementCondition>(cond).State);
        Assert.True(c.IsWord("timeout"));
    }

    [Fact]
    public void Boolean_combinations_respect_precedence()
    {
        var (c, ctx) = ValueBinderTests.Cur("not window \"Save\" open or idle 500ms and file \"x.txt\" exists");
        var or = Assert.IsType<OrCondition>(ConditionBinder.Bind(c, ctx));
        Assert.IsType<NotCondition>(or.Left);
        var and = Assert.IsType<AndCondition>(or.Right);
        Assert.Equal(0.5, Assert.IsType<IdleCondition>(and.Left).Seconds);
        Assert.IsType<FileExistsCondition>(and.Right);
    }

    [Fact]
    public void Text_conditions()
    {
        var (c, ctx) = ValueBinderTests.Cur("field:\"Filter\" text ~ \"^a\"");
        Assert.True(Assert.IsType<TextCondition>(ConditionBinder.Bind(c, ctx)).IsRegex);
        (c, ctx) = ValueBinderTests.Cur("field:\"Filter\" text = \"abc\"");
        Assert.False(Assert.IsType<TextCondition>(ConditionBinder.Bind(c, ctx)).IsRegex);
    }

    [Fact]
    public void Garbage_is_reported()
    {
        var (c, ctx) = ValueBinderTests.Cur("42");
        Assert.Null(ConditionBinder.Bind(c, ctx));
        Assert.NotEmpty(ctx.Diagnostics);
    }

    [Fact]
    public void Target_without_state_is_reported()
    {
        var (c, ctx) = ValueBinderTests.Cur("ui:\"x\"");
        Assert.Null(ConditionBinder.Bind(c, ctx));
        Assert.Contains("visible", ctx.Diagnostics.Single().Message);
    }
}
