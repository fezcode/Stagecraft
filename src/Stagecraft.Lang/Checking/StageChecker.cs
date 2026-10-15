using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Checking;

/// <summary>Public entry: imports, expansion, binding and validation of a parsed script.</summary>
public static class StageChecker
{
    public static CheckResult Check(ParseResult parsed, IFileSystem fs, StatementRegistry? registry = null)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(fs);
        var sink = new DiagnosticSink();
        sink.AddRange(parsed.Diagnostics);
        var expander = new Expander(fs, sink);
        var top = expander.Expand(parsed.Script);
        var script = new ScriptBinder(registry ?? StatementRegistry.Default, sink)
            .Bind(parsed.Script.Path, top, expander.ImportedMarkers, expander.SidecarMarkers);
        Validator.Validate(script, sink);
        return new CheckResult(parsed, script, sink.All());
    }

    /// <summary>Reads, parses and checks a file. Throws <see cref="FileNotFoundException"/> if it does not exist.</summary>
    public static CheckResult CheckFile(string path, IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        if (!fs.FileExists(path)) throw new FileNotFoundException("Script not found", path);
        return Check(StageParser.Parse(fs.ReadAllText(path), path), fs);
    }
}
