using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Checking;

/// <summary>Rules that need the whole script: markers, anchors, target names, privacy, concurrency (spec 01 §10).</summary>
internal static class Validator
{
    public static void Validate(BoundScript script, DiagnosticSink sink)
    {
        var parts = script.Targets.SelectMany(t => t.Parts).Select(p => p.Part).ToHashSet(StringComparer.Ordinal);
        var anchors = NameSets.Anchors.Names.Concat(parts).ToList();
        var targetNames = script.Targets.Select(t => t.Name)
            .Concat(AllStatements(script).Where(s => s.Verb == "launch" && s.Values.Has("as")).Select(s => s.Values.Get<StringLiteral>("as").Display))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var s in AllStatements(script))
        {
            var bag = sink.For(s.Path);
            foreach (var value in s.Values.All.Values) VisitValue(value, s, bag, script, anchors);
            CheckTargetNames(s, bag, targetNames);
            if (s.Verb == "together") CheckConcurrentPointer(s, bag);
        }
        foreach (var marker in script.Markers.Values)
        {
            VisitValue(marker.Target, null, sink.For(marker.Path), script, anchors, marker.Span);
        }
        foreach (var target in script.Targets.Where(t => t.Ready is not null))
        {
            VisitValue(target.Ready!, null, sink.For(script.Path), script, anchors, target.Span);
        }

        if (script.Capture is { } capture)
        {
            var bag = sink.For(script.Path);
            if (capture.Kind == CaptureKind.Window && capture.TargetName is { } name && !targetNames.Contains(name))
            {
                bag.Error(DiagnosticCodes.UnknownTarget, capture.Span, $"Unknown target `{name}`{Suggest.DidYouMean(name, targetNames)}");
            }
            if (capture.Kind is CaptureKind.Monitor or CaptureKind.Region)
            {
                var what = capture.Monitor is { Index: { } i } ? $"monitor {i}" : capture.Kind == CaptureKind.Region ? "a monitor region" : "a monitor";
                bag.Warning(DiagnosticCodes.PrivacyPreflight, capture.Span,
                    $"Capture is `{what}`: the privacy preflight will ask for confirmation before recording");
            }
        }

        if (script.Targets.Count == 0 && AllStatements(script).FirstOrDefault(s => s.Spec.Kind == StatementKind.Live) is { } live)
        {
            sink.For(live.Path).Warning(DiagnosticCodes.NoTarget, live.Span,
                "This script has live actions but no `target`; declare the application to drive with `target \"name\" { … }`");
        }
    }

    static IEnumerable<BoundStatement> AllStatements(BoundScript script) => script.Scenes.SelectMany(Flatten);

    static IEnumerable<BoundStatement> Flatten(BoundStatement s) => s.Children.SelectMany(Flatten).Prepend(s);

    static void VisitValue(object value, BoundStatement? s, DiagnosticBag bag, BoundScript script, IReadOnlyList<string> anchors,
                           Text.SourceSpan? where = null)
    {
        var span = where ?? s!.Span;
        switch (value)
        {
            case MarkerTarget m when !script.Markers.ContainsKey(m.Name):
                bag.Error(DiagnosticCodes.MarkerUndefined, span,
                    $"Marker `@{m.Name}` is not defined{Suggest.DidYouMean("@" + m.Name, script.Markers.Keys.Select(k => "@" + k))}");
                break;
            case AnchoredTarget a:
                if (!anchors.Contains(a.Anchor.Name))
                {
                    bag.Error(DiagnosticCodes.UnknownName, span,
                        $"Unknown anchor `.{a.Anchor.Name}` (define it with `part {a.Anchor.Name} of <role> = …`){Suggest.DidYouMean(a.Anchor.Name, anchors)}");
                }
                VisitValue(a.Inner, s, bag, script, anchors, where);
                break;
            case OffsetTarget o: VisitValue(o.Inner, s, bag, script, anchors, where); break;
            case BetweenTarget b:
                VisitValue(b.A, s, bag, script, anchors, where);
                VisitValue(b.B, s, bag, script, anchors, where);
                break;
            case TargetRect r: VisitValue(r.Target, s, bag, script, anchors, where); break;
            case PaddedRect p: VisitValue(p.Inner, s, bag, script, anchors, where); break;
            case UnionRect u:
                foreach (var part in u.Parts) VisitValue(part, s, bag, script, anchors, where);
                break;
            case ElementCondition c: VisitValue(c.Target, s, bag, script, anchors, where); break;
            case TextCondition c: VisitValue(c.Target, s, bag, script, anchors, where); break;
            case NotCondition c: VisitValue(c.Inner, s, bag, script, anchors, where); break;
            case AndCondition c:
                VisitValue(c.Left, s, bag, script, anchors, where);
                VisitValue(c.Right, s, bag, script, anchors, where);
                break;
            case OrCondition c:
                VisitValue(c.Left, s, bag, script, anchors, where);
                VisitValue(c.Right, s, bag, script, anchors, where);
                break;
        }
    }

    static void CheckTargetNames(BoundStatement s, DiagnosticBag bag, IReadOnlySet<string> targetNames)
    {
        var names = new List<string>();
        foreach (var p in s.Spec.Positionals.Where(p => p.Type == Registry.ValueType.WindowRef))
        {
            if (s.Values.GetOrDefault<string>(p.Name) is { Length: > 0 } name) names.Add(name);
        }
        if (s.Values.GetOrDefault<StringLiteral>("in") is { } inTarget) names.Add(inTarget.Display);
        foreach (var name in names.Where(n => !targetNames.Contains(n)))
        {
            bag.Error(DiagnosticCodes.UnknownTarget, s.Span, $"Unknown target `{name}`{Suggest.DidYouMean(name, targetNames)}");
        }
    }

    static void CheckConcurrentPointer(BoundStatement together, DiagnosticBag bag)
    {
        BoundStatement? first = null;
        foreach (var child in together.Children)
        {
            if (FirstPointer(child) is not { } pointer) continue;
            if (first is null)
            {
                first = pointer;
                continue;
            }
            bag.Add(new Diagnostic(DiagnosticCodes.ConcurrentPointer, Severity.Error,
                $"`{pointer.Verb}` and `{first.Verb}` would move the pointer at the same time; only one pointer action can run in a `together`",
                pointer.Span, bag.Path) { Related = [first.Span] });
        }
    }

    static BoundStatement? FirstPointer(BoundStatement s) =>
        s.Spec.UsesPointer ? s : s.Children.Select(FirstPointer).FirstOrDefault(p => p is not null);
}
