using System.Globalization;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;

namespace Stagecraft.Lang.Planning;

/// <summary>Lays the bound script out on a timeline with estimated times (spec 01 §4).</summary>
public static class Planner
{
    public static Plan Build(CheckResult checkedScript)
    {
        ArgumentNullException.ThrowIfNull(checkedScript);
        var state = new State(checkedScript.Script);
        var root = state.Root();
        return new Plan { Script = checkedScript.Script, Root = root, Diagnostics = state.Diagnostics.All() };
    }

    sealed class State(BoundScript script)
    {
        int next;
        readonly double speed = script.Header.Speed > 0 ? script.Header.Speed : 1;
        readonly EstimateContext context = new(script.Header.Fps);

        public DiagnosticSink Diagnostics { get; } = new();

        string NextId() => "s" + (++next).ToString(CultureInfo.InvariantCulture);

        public PlanNode Root()
        {
            var (children, end) = Sequence(script.Scenes, Estimate.Zero, Estimate.Zero);
            return new PlanNode { Id = "root", Kind = PlanNodeKind.Root, Start = Estimate.Zero, End = end, Own = end, Children = children };
        }

        (List<PlanNode> Children, Estimate End) Sequence(IEnumerable<BoundStatement> statements, Estimate start, Estimate sceneStart)
        {
            var nodes = new List<PlanNode>();
            var cursor = start;
            foreach (var s in statements)
            {
                var node = Layout(s, Pinned(s, cursor, sceneStart), sceneStart);
                nodes.Add(node);
                if (!node.Async) cursor = node.End;
            }
            return (nodes, cursor);
        }

        Estimate Pinned(BoundStatement s, Estimate cursor, Estimate sceneStart)
        {
            if (s.Pin is not { } pin) return cursor;
            var at = pin.FromTakeStart ? Estimate.Exactly(pin.Seconds) : sceneStart + Estimate.Exactly(pin.Seconds);
            if (cursor.Lo > at.Lo + 1e-9)
            {
                var previousEnd = pin.FromTakeStart ? cursor.Lo : cursor.Lo - sceneStart.Lo;
                var pinText = Formatting.TermPrinter.Print(s.Syntax.Pin!.Time);
                Diagnostics.For(s.Path).Warning(DiagnosticCodes.LatePin, s.Syntax.Pin.Span,
                    $"`at {(pin.FromTakeStart ? "take " : "")}{pinText}` starts before the previous statement is estimated to end (~{previousEnd.ToString("0.0", CultureInfo.InvariantCulture)} s)");
            }
            return cursor.Max(at);
        }

        PlanNode Layout(BoundStatement s, Estimate start, Estimate sceneStart)
        {
            var id = NextId();
            switch (s.Verb)
            {
                case "scene":
                {
                    var (children, end) = Sequence(s.Children, start, start);
                    return Group(id, PlanNodeKind.Scene, s, start, end, children) with { Hidden = s.Values.GetOrDefault<bool>("hidden") };
                }
                case "sequence":
                {
                    var (children, end) = Sequence(s.Children, start, sceneStart);
                    return Group(id, PlanNodeKind.Sequence, s, start, end, children);
                }
                case "together":
                {
                    var children = new List<PlanNode>();
                    var end = start;
                    foreach (var child in s.Children)
                    {
                        var node = Layout(child, Pinned(child, start, sceneStart), sceneStart);
                        children.Add(node);
                        if (!node.Async) end = end.Max(node.End);
                    }
                    return Group(id, PlanNodeKind.Together, s, start, end, children);
                }
                case "repeat":
                {
                    var count = Math.Max(1, s.Values.GetOrDefault<int>("count"));
                    var (children, bodyEnd) = Sequence(s.Children, start, sceneStart);
                    var body = new Estimate(bodyEnd.Lo - start.Lo, bodyEnd.Hi - start.Hi);
                    return Group(id, PlanNodeKind.Repeat, s, start, start + body.Times(count), children) with { Repeat = count };
                }
                default:
                {
                    var own = s.Spec.Estimate(s, context);
                    if (!own.Unscaled) own = own.Times(1 / speed);
                    var async = s.IsAsync || !s.Spec.Blocks || (s.Verb == "slide" && s.Values.GetOrDefault<bool>("over"));
                    return new PlanNode
                    {
                        Id = id, Kind = PlanNodeKind.Action, Statement = s, Start = start, End = start + own, Own = own, Async = async,
                    };
                }
            }
        }

        static PlanNode Group(string id, PlanNodeKind kind, BoundStatement s, Estimate start, Estimate end, List<PlanNode> children) => new()
        {
            Id = id, Kind = kind, Statement = s, Start = start, End = end, Own = new Estimate(end.Lo - start.Lo, end.Hi - start.Hi),
            Async = s.IsAsync, Children = children,
        };
    }
}
