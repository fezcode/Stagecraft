using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Xunit;

namespace Stagecraft.Runner.Tests;

static class Win32TestScripts
{
    public static BoundScript Parse(string text)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = text });
        var check = StageChecker.Check(StageParser.Parse(text, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));
        return check.Script;
    }
}
