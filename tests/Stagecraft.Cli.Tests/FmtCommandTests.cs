using Stagecraft.Cli;
using Xunit;

public class FmtCommandTests
{
    static readonly string P = Path.GetFullPath("demo.stage");

    [Fact]
    public void Formats_in_place_and_check_mode()
    {
        var fs = new MemoryScriptFiles { Files = { [P] = "wait   1s" } };
        Assert.Equal(1, CheckCommandTests.Run(fs, "fmt", "demo.stage", "--check").code);
        Assert.Equal("wait   1s", fs.Files[P]);
        Assert.Equal(0, CheckCommandTests.Run(fs, "fmt", "demo.stage").code);
        Assert.Equal("wait 1s\n", fs.Files[P]);
        Assert.Equal(0, CheckCommandTests.Run(fs, "fmt", "demo.stage", "--check").code);
    }

    [Fact]
    public void Refuses_on_syntax_errors_and_writes_nothing()
    {
        var fs = new MemoryScriptFiles { Files = { [P] = "scene \"a\" {\n  # keep me\n" } };
        var (code, stdout, _) = CheckCommandTests.Run(fs, "fmt", "demo.stage");
        Assert.Equal(1, code);
        Assert.Contains("STG0005", stdout);
        Assert.Equal("scene \"a\" {\n  # keep me\n", fs.Files[P]);
    }

    [Fact]
    public void Keeps_bom()
    {
        var fs = new MemoryScriptFiles { Files = { [P] = "﻿wait  1s" } };
        CheckCommandTests.Run(fs, "fmt", "demo.stage");
        Assert.Equal("﻿wait 1s\n", fs.Files[P]);
    }

    [Fact]
    public void Keeps_comments_in_odd_places()
    {
        var fs = new MemoryScriptFiles { Files = { [P] = "together {  # why\n  # first\n  wait 1s  # tail\n  # last\n}\n# end" } };
        Assert.Equal(0, CheckCommandTests.Run(fs, "fmt", "demo.stage").code);
        Assert.Equal("together {  # why\n  # first\n  wait 1s  # tail\n  # last\n}\n# end\n", fs.Files[P]);
    }
}
