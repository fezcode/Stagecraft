using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Runner.Execution;

/// <summary>Executes live keyboard actions (<c>keys</c>, <c>type</c>, <c>hold-key</c>) (spec 01 §7.2, spec 02 §5.3).</summary>
public static class KeyboardExecutor
{
    public static Task ExecuteAsync(BoundStatement stmt, string stepId, RunnerExecutionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.InputQueue.RunKeyboardAsync(innerCt => ExecuteCoreAsync(stmt, stepId, ctx, innerCt), ct);
    }

    /// <summary>
    /// Keyboard input goes to whatever window is in front, so the target window must be foreground first
    /// (spec 02 §5.3). <see cref="IWindowController.FocusAsync"/> does the AttachThreadInput dance and fails with
    /// STG2203 when Windows refuses.
    /// </summary>
    static async Task EnsureForegroundAsync(BoundStatement stmt, RunnerExecutionContext ctx, CancellationToken ct)
    {
        var name = stmt.Values.GetOrDefault<StringLiteral>("in") is { } lit ? ctx.Interpolate(lit) : ctx.CaptureTargetName;
        if (name is null || ctx.WindowController.GetWindowState(name) is null) return;
        if (ctx.WindowController.IsForeground(name)) return;
        ctx.LogLine($"focusing `{name}` before keyboard input");
        await ctx.WindowController.FocusAsync(name, ct).ConfigureAwait(false);
    }

    static string? KeycastOverride(BoundValues v) =>
        v.GetOrDefault<bool>("show") ? "show" : v.GetOrDefault<bool>("hide") ? "hide" : null;

    static async Task ExecuteCoreAsync(BoundStatement stmt, string stepId, RunnerExecutionContext ctx, CancellationToken ct)
    {
        var v = stmt.Values;
        var src = RunnerExecutionContext.FormatSrc(stmt);
        var keycast = KeycastOverride(v);
        await EnsureForegroundAsync(stmt, ctx, ct).ConfigureAwait(false);

        switch (stmt.Verb)
        {
            case "keys":
            {
                var chords = v.Get<IReadOnlyList<KeyChord>>("chords");
                var gap = ctx.ScaleDuration(v.Has("gap") ? v.Get<double>("gap") : 0.12);
                var hold = ctx.ScaleDuration(0.03);

                for (var i = 0; i < chords.Count; i++)
                {
                    await ctx.Safety.WaitIfPausedAsync(ct).ConfigureAwait(false);
                    var chord = chords[i];
                    PressChord(chord, stepId, src, ctx, keycast);
                    if (hold > 0) await ctx.Clock.DelayAsync(hold, ct).ConfigureAwait(false);
                    ReleaseChord(chord, stepId, src, ctx, keycast);

                    if (i + 1 < chords.Count && gap > 0)
                    {
                        await ctx.Clock.DelayAsync(gap, ct).ConfigureAwait(false);
                    }
                }
                break;
            }

            case "type":
            {
                var textLit = v.Get<StringLiteral>("text");
                var text = ctx.Interpolate(textLit);
                var secret = v.GetOrDefault<bool>("secret");
                var rate = v.GetOrDefault<Rate>("rate")?.SecondsPerUnit ?? 0.04;
                var jitter = v.Has("jitter") ? v.Get<double>("jitter") : 0.015; // spec 01 §7.2 default
                var stepSeed = (uint)(ctx.Seed * 397 ^ ctx.NextStepIndex());

                for (var i = 0; i < text.Length; i++)
                {
                    await ctx.Safety.WaitIfPausedAsync(ct).ConfigureAwait(false);
                    var ch = text[i];
                    var keyLabel = secret ? "•" : ch.ToString();

                    ctx.Input.UnicodeChar(ch, down: true);
                    ctx.Emit(new KeyDownEvent
                    {
                        T = ctx.Clock.Now,
                        Step = stepId,
                        Src = src,
                        Key = keyLabel,
                        Vk = 0,
                        Display = keyLabel,
                        Keycast = keycast,
                    });

                    ctx.Input.UnicodeChar(ch, down: false);
                    ctx.Emit(new KeyUpEvent
                    {
                        T = ctx.Clock.Now,
                        Step = stepId,
                        Src = src,
                        Key = keyLabel,
                        Vk = 0,
                        Display = keyLabel,
                        Keycast = keycast,
                    });

                    var charDelay = rate;
                    if (jitter > 0)
                    {
                        // Deterministic jitter in [-jitter, +jitter]
                        var u = DeterministicSignedUnit(stepSeed, (uint)i);
                        charDelay = Math.Max(0.005, rate + u * jitter);
                    }
                    await ctx.Clock.DelayAsync(ctx.ScaleDuration(charDelay), ct).ConfigureAwait(false);
                }

                var loggedText = secret ? "•••" : text;
                ctx.Emit(new TextTypedEvent
                {
                    T = ctx.Clock.Now,
                    Step = stepId,
                    Src = src,
                    Text = loggedText,
                    Display = loggedText,
                    Keycast = keycast,
                });
                break;
            }

            case "hold-key":
            {
                var chord = v.Get<KeyChord>("chord");
                var holdFor = ctx.ScaleDuration(v.Get<double>("for"));
                PressChord(chord, stepId, src, ctx, keycast);
                try
                {
                    if (holdFor > 0)
                    {
                        await ctx.Clock.DelayAsync(holdFor, ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    ReleaseChord(chord, stepId, src, ctx, keycast);
                }
                break;
            }
        }
    }

    static void PressChord(KeyChord chord, string stepId, string src, RunnerExecutionContext ctx, string? keycast)
    {
        foreach (var mod in chord.Modifiers)
        {
            var vk = VirtualKeyMap.ToVk(mod);
            ctx.Input.Key(mod, vk, down: true);
            ctx.Emit(new KeyDownEvent
            {
                T = ctx.Clock.Now,
                Step = stepId,
                Src = src,
                Key = mod,
                Vk = vk,
                Chord = chord.Canonical,
                Display = KeyNames.Display(mod),
                Keycast = keycast,
            });
        }

        var mainVk = VirtualKeyMap.ToVk(chord.Key);
        ctx.Input.Key(chord.Key, mainVk, down: true);
        ctx.Emit(new KeyDownEvent
        {
            T = ctx.Clock.Now,
            Step = stepId,
            Src = src,
            Key = chord.Key,
            Vk = mainVk,
            Chord = chord.Canonical,
            Display = chord.Display,
            Keycast = keycast,
        });
    }

    static void ReleaseChord(KeyChord chord, string stepId, string src, RunnerExecutionContext ctx, string? keycast)
    {
        var mainVk = VirtualKeyMap.ToVk(chord.Key);
        ctx.Input.Key(chord.Key, mainVk, down: false);
        ctx.Emit(new KeyUpEvent
        {
            T = ctx.Clock.Now,
            Step = stepId,
            Src = src,
            Key = chord.Key,
            Vk = mainVk,
            Chord = chord.Canonical,
            Display = chord.Display,
            Keycast = keycast,
        });

        for (var i = chord.Modifiers.Count - 1; i >= 0; i--)
        {
            var mod = chord.Modifiers[i];
            var vk = VirtualKeyMap.ToVk(mod);
            ctx.Input.Key(mod, vk, down: false);
            ctx.Emit(new KeyUpEvent
            {
                T = ctx.Clock.Now,
                Step = stepId,
                Src = src,
                Key = mod,
                Vk = vk,
                Chord = chord.Canonical,
                Display = KeyNames.Display(mod),
                Keycast = keycast,
            });
        }
    }

    static double DeterministicSignedUnit(uint seed, uint index)
    {
        var h = seed ^ (index * 0x9E3779B9u);
        h ^= h >> 16;
        h *= 0x85EBCA6Bu;
        h ^= h >> 13;
        h *= 0xC2B2AE35u;
        h ^= h >> 16;
        return (h / (double)uint.MaxValue) * 2.0 - 1.0;
    }
}
