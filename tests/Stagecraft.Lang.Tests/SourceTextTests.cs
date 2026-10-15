using Stagecraft.Lang.Text;
using Xunit;

public class SourceTextTests
{
    [Fact]
    public void Positions_are_one_based_lines_and_columns()
    {
        var s = new SourceText("a.stage", "ab\ncd\r\nef");
        Assert.Equal(new SourcePosition(0, 1, 1), s.PositionAt(0));
        Assert.Equal(new SourcePosition(4, 2, 2), s.PositionAt(4));
        Assert.Equal(new SourcePosition(8, 3, 2), s.PositionAt(8));
        Assert.Equal("cd", s.LineText(2));
    }

    [Fact]
    public void Detects_crlf_and_bom()
    {
        var s = new SourceText("a.stage", "﻿x\r\ny");
        Assert.True(s.HasBom);
        Assert.Equal("\r\n", s.NewLine);
        Assert.Equal("x\r\ny", s.Text); // BOM stripped from Text
    }

    [Fact]
    public void Position_at_end_of_text_is_valid()
    {
        var s = new SourceText("a.stage", "ab\n");
        Assert.Equal(new SourcePosition(3, 2, 1), s.PositionAt(3));
    }
}
