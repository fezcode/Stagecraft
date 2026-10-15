# Phase 1a — solution skeleton, release tooling and the `.stage` language — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A buildable, releasable Stagecraft solution whose `stagecraft check | fmt | plan` commands parse, validate,
format and time-plan the **entire** `.stage` language of spec 01, including `docs/examples/clockt-merge-and-drag.stage`.

**Architecture:** `Stagecraft.Lang` (net10.0, platform-neutral) = hand-written lexer → forgiving recursive-descent
parser producing a *generic* syntax tree (`verb term* [block]`) → checker (imports, `let`/`define`/`use` expansion,
markers) → **registry-driven binder** that turns generic terms into typed semantic values per verb → validator →
planner producing a timed tree. A formatter prints the syntax tree canonically. `Stagecraft.Cli` is a thin,
hand-rolled command dispatcher over the library. Release scripts are clockt's, adapted.

**Tech Stack:** .NET 10 (SDK 10.0.101), C# latest, xunit 2.9.3, PowerShell 5.1 release scripts, Forge installer.

**Spec:** `docs/specs/2026-10-16-01-stage-language-design.md` (language),
`docs/specs/2026-10-16-02-phase1-runner-recording-design.md` §1, §2, §11 slice 1–2 (CLI, release tooling),
`docs/specs/2026-10-16-00-overview-design.md` §4, §6.6 (layout, quality bar).

**Phase 1 plan sequence** (each plan ships working software; later plans are written when the previous lands):

| Plan | Content (spec 02 §11 slices) |
|---|---|
| **1a (this)** | slice 1 skeleton + release tooling; slice 2 Lang; TextMate grammar; `check`/`fmt`/`plan` |
| 1b | slice 3 Timeline; slice 4 runner core with fakes (scheduler, executors, input queue, safety cleanup) |
| 1c | slices 5–6: SendInput driver + high-res path sampler, window controller, target host, UIA/coordinate/marker resolvers, `dry-run --highlight`, `rehearse` |
| 1d | slice 7: WGC capture, FrameStamper, FFmpeg encoder, preflight, `run` end-to-end, `takes` |
| 1e | slices 8–10: TargetApp + RealScreen tests + sync probe, `pick`, `render --plain`, exit demo |

## Decisions taken in this plan (defaults from spec 00 §9, owner said "start implementing")

- Name **Stagecraft**, `.stage`; **.NET 10**; **FFmpeg external**; **CLI-only** in phase 1; **MIT** license; no audio.
- CLI arguments are parsed by a small hand-written dispatcher instead of System.CommandLine: four commands, exact
  control over `-h/-v`, exit codes and help text, fully unit-testable with `TextWriter`s, no API churn risk.
- Tests use plain xunit `Assert` (no FluentAssertions — v8 is commercially licensed; no Verify — goldens are plain
  files compared in tests).
- `#` followed **immediately** by a letter or digit is a colour (`#7c5cff`) or a selector index (`#2`); any other
  `#` starts a comment. (Spec 01 uses `#` for comments, colours and indexes; all its comments have `# `.)
- A `{name}` *term* (not inside a string) is a variable reference only when written without spaces; `{ … }` with
  spaces is a block. (`move to {src}` vs `slide stats 3s { stat … }`.)
- Raw strings `r"…"` have no escapes and no interpolation. Triple-quoted strings have no escapes but do interpolate.
- The formatter normalises layout (indentation, spacing, one statement per line, comment placement, blank lines) but
  **keeps the author's term order** — reordering options risks changing meaning when a word is both an option name
  and a value; it is not worth that risk.
- `slide … over` is non-blocking (it overlays live footage while the demo continues). Lifetime directives (`blur`,
  `redact`, `effect`, `follow`, `cut`, `speed-ramp`, standalone `transition`) do not block; other duration-bearing
  render directives block for their duration unless `async` (spec 01 §4).
- `zoom <rect> …` without `to` is accepted as `zoom to` (spec 01's opening example uses it). Slide layout `title` is
  accepted as an alias of `hero` (spec 01's opening example uses `slide title 2s`).
- Sidecar markers file is `<script file name>.markers.stage`, e.g. `demo.stage.markers.stage` (spec 05 §2).
- Slide bodies (phase 3) are validated leniently: element verbs are checked by name, their arguments are kept as
  generic terms. Phase 3 tightens them.

## Global Constraints

- .NET 10 SDK 10.0.101 pinned in `global.json` (`rollForward: latestFeature`); C# `latest`; `Nullable` enable;
  `TreatWarningsAsErrors` true; .NET analyzers on (`EnableNETAnalyzers`, `AnalysisLevel` `latest`).
- `Stagecraft.Lang` targets `net10.0` and must not reference anything Windows-specific.
- `Stagecraft.Cli` targets `net10.0-windows10.0.19041.0`, assembly name `stagecraft`, produces `stagecraft.exe`.
- Version `0.1.0`, kept in sync by `version.ps1` across `Directory.Build.props`, `src/Stagecraft.Cli/Stagecraft.Cli.csproj`
  (`Version`, `AssemblyVersion`, `FileVersion`) and `forge.toml` (app version, 3 wizard strings `Stagecraft x.y.z`,
  registry `Version`).
- `build.ps1` runs tests with `--filter "Category!=RealScreen"` and publishes self-contained `win-x64` to `dist/win-x64`.
- Installer: `dist/installer/Stagecraft-Setup-<version>.exe`, Mica theme, user data `%APPDATA%/fezcode/Stagecraft`.
- Exit codes: 0 ok, 1 script/validation error, 2 runtime failure, 3 aborted by user, 4 environment error.
- Diagnostics: severity, stable code `STG####`, message, `line:col` range; printed as
  `path:line:col  error STG0101  message`.
- Durations need a unit (`ms s m f`); bare numbers where a duration is expected → `STG0101` with a fix.
- Commits: plain title + body, **no attribution trailers**, multi-line messages via `git commit -F <file>` (AGENTS.md).
- One clear purpose per file; split files past ~400 lines.

## Review Focus

1. **Windows files: CRLF line endings and a UTF-8 BOM** — positions must stay correct, `fmt` must keep the file's
   newline style and BOM (test in Task 3 for lexing, Task 7 for `fmt`).
2. **Non-ASCII content** (em dash in `title`, emoji `\u{1F600}` and literal emoji, `•`) — must lex without errors and
   the column of the following token must be right (test in Task 4).
3. **Truncated input** — a script cut at any byte (missing `}`, unterminated string or block comment) must produce
   diagnostics, never an exception or a hang (prefix-robustness test over the example script in Task 6).
4. **`fmt` safety** — on a file with parse errors `fmt` refuses and writes nothing; comments in odd places (right
   after `{`, right before `}`, trailing on a line, at end of file) are never dropped (tests in Task 7 and Task 13).
5. **Pathological expansion** — mutual recursion between `define`s and import cycles must be reported as errors
   (`STG0405`, `STG0406`), never a stack overflow (tests in Task 11).

---

## File structure

```
Stagecraft/
├── Stagecraft.sln
├── global.json · Directory.Build.props · Directory.Packages.props · NuGet.Config
├── LICENSE.txt                         # MIT
├── version.ps1 · build.ps1 · installer.ps1 · forge.toml
├── assets/icon/stagecraft.ico          # generated by tools/make-icon.ps1
├── tools/make-icon.ps1 · tools/test-version-script.ps1
├── syntaxes/stage.tmLanguage.json      # TextMate grammar
├── docs/language-reference.md          # generated from the registry, kept in sync by a test
├── src/Stagecraft.Lang/
│   ├── Text/SourceText.cs              # SourcePosition, SourceSpan, SourceText (line map)
│   ├── Text/IFileSystem.cs             # IFileSystem, PhysicalFileSystem, InMemoryFileSystem
│   ├── Diagnostics/Diagnostic.cs       # Severity, TextEdit, Diagnostic
│   ├── Diagnostics/DiagnosticBag.cs
│   ├── Diagnostics/DiagnosticCodes.cs  # every STG code + title (docs)
│   ├── Diagnostics/Suggest.cs          # Levenshtein + closest names
│   ├── Syntax/Token.cs                 # TokenKind, Token
│   ├── Syntax/StringLiteral.cs         # StringLiteral, StringPart, StringStyle
│   ├── Syntax/Lexer.cs                 # numbers, identifiers, punctuation, comments, newlines
│   ├── Syntax/Lexer.Strings.cs         # partial: string forms
│   ├── Syntax/Terms.cs                 # Term hierarchy
│   ├── Syntax/SyntaxNodes.cs           # ScriptSyntax, StatementSyntax, BlockSyntax, PinSyntax, Trivia
│   ├── Syntax/ISyntaxHints.cs          # chord verbs + option names (implemented by the registry)
│   ├── Syntax/Parser.cs                # statements, blocks, trivia, recovery
│   ├── Syntax/Parser.Terms.cs          # partial: terms
│   ├── Syntax/StageParser.cs           # public entry: Parse(text, path) → ParseResult
│   ├── Formatting/StageFormatter.cs
│   ├── Formatting/TermPrinter.cs
│   ├── Semantics/Targets.cs            # Coord, TargetExpr, Anchor, Selector, NameMatch, RectExpr
│   ├── Semantics/Conditions.cs
│   ├── Semantics/KeyChord.cs           # KeyChord + KeyNames
│   ├── Semantics/Values.cs             # MonitorRef, TransitionSpec, MatchString, Assignment, LifeSpan, Rate, IconRef
│   ├── Binding/TermCursor.cs
│   ├── Binding/ValueBinder.cs          # Term(s) → semantic values for each ValueType
│   ├── Binding/ConditionBinder.cs
│   ├── Binding/StatementBinder.cs      # VerbSpec-driven positional/option matching
│   ├── Binding/BoundStatement.cs
│   ├── Registry/ValueType.cs · Registry/ArgSpec.cs · Registry/VerbSpec.cs
│   ├── Registry/NameSets.cs            # easings, cursors, transitions, … (registries by name)
│   ├── Registry/StatementRegistry.cs   # lookup, ISyntaxHints
│   ├── Registry/Catalog.Structure.cs   # header, structure, target-body, control verbs
│   ├── Registry/Catalog.Live.cs        # live actions
│   ├── Registry/Catalog.Render.cs      # render directives
│   ├── Registry/Catalog.Slides.cs      # slide + slide-body verbs
│   ├── Registry/Estimates.cs           # default duration estimators
│   ├── Checking/Expander.cs            # imports, lets, defines/use, interpolation
│   ├── Checking/BoundScript.cs         # BoundScript, TargetDecl, CaptureDecl, MarkerDecl, HeaderInfo
│   ├── Checking/ScriptBinder.cs        # contexts, header/target collection
│   ├── Checking/Validator.cs           # cross-statement rules
│   ├── Checking/StageChecker.cs        # public entry: Check(parsed, fs) → CheckResult
│   ├── Planning/Plan.cs                # Estimate, PlanNode, PlanNodeKind, Plan
│   ├── Planning/Planner.cs
│   └── Docs/LanguageReferenceWriter.cs
├── src/Stagecraft.Cli/
│   ├── Program.cs · CliApp.cs · HelpText.cs · AppVersion.cs
│   ├── Commands/CheckCommand.cs · Commands/FmtCommand.cs · Commands/PlanCommand.cs
│   └── Output/DiagnosticPrinter.cs
└── tests/
    ├── Stagecraft.Lang.Tests/          # one test file per Lang source area (names below)
    └── Stagecraft.Cli.Tests/
```

---

### Task 1: Solution skeleton, CLI stub with `-h`/`-v`, release tooling

**Files:**
- Create: `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `NuGet.Config`, `LICENSE.txt`,
  `Stagecraft.sln`, `src/Stagecraft.Lang/Stagecraft.Lang.csproj`, `src/Stagecraft.Cli/Stagecraft.Cli.csproj`,
  `src/Stagecraft.Cli/Program.cs`, `src/Stagecraft.Cli/CliApp.cs`, `src/Stagecraft.Cli/HelpText.cs`,
  `src/Stagecraft.Cli/AppVersion.cs`, `tests/Stagecraft.Lang.Tests/Stagecraft.Lang.Tests.csproj`,
  `tests/Stagecraft.Cli.Tests/Stagecraft.Cli.Tests.csproj`, `tests/Stagecraft.Cli.Tests/CliAppTests.cs`,
  `version.ps1`, `build.ps1`, `installer.ps1`, `forge.toml`, `tools/make-icon.ps1`, `assets/icon/stagecraft.ico`,
  `tools/test-version-script.ps1`
- Modify: `.gitignore` (add `dist/`), `README.md` (status + build section)

**Interfaces:**
- Produces: `CliApp.Run(string[] args, TextWriter stdout, TextWriter stderr, IFileSystem fs) → int`
  (the `IFileSystem` parameter is added in Task 13; in this task the signature is
  `CliApp.Run(string[] args, TextWriter stdout, TextWriter stderr)`); `AppVersion.Text → "0.1.0"`;
  `HelpText.Root`, `HelpText.For(string command)`; `ExitCodes` constants `Ok=0, ScriptError=1, RuntimeFailure=2,
  Aborted=3, Environment=4`.

- [ ] **Step 1: Write props, global.json, NuGet.Config, LICENSE, projects**

`global.json`:
```json
{ "sdk": { "version": "10.0.101", "rollForward": "latestFeature", "allowPrerelease": false } }
```

`Directory.Build.props`:
```xml
<Project>
  <PropertyGroup>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TargetFramework Condition="'$(TargetFramework)' == ''">net10.0</TargetFramework>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <EnableNETAnalyzers>true</EnableNETAnalyzers>
    <AnalysisLevel>latest</AnalysisLevel>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
    <Company>fezcode</Company>
    <Authors>Samil Bulbul</Authors>
    <Copyright>Copyright (c) 2026 Samil Bulbul</Copyright>
    <Product>Stagecraft</Product>
    <Description>Scripted demo videos for Windows applications.</Description>
    <Version>0.1.0</Version>
  </PropertyGroup>
</Project>
```

`Directory.Packages.props`:
```xml
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="xunit" Version="2.9.3" />
    <PackageVersion Include="xunit.runner.visualstudio" Version="3.1.4" />
    <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
  </ItemGroup>
</Project>
```

`NuGet.Config`: same as clockt (clear + nuget.org). `LICENSE.txt`: MIT, `Copyright (c) 2026 Samil Bulbul`.

`src/Stagecraft.Lang/Stagecraft.Lang.csproj`:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>Stagecraft.Lang</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Stagecraft.Lang.Tests" />
  </ItemGroup>
</Project>
```

`src/Stagecraft.Cli/Stagecraft.Cli.csproj`:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
    <AssemblyName>stagecraft</AssemblyName>
    <RootNamespace>Stagecraft.Cli</RootNamespace>
    <ApplicationIcon>..\..\assets\icon\stagecraft.ico</ApplicationIcon>
    <Version>0.1.0</Version>
    <AssemblyVersion>0.1.0.0</AssemblyVersion>
    <FileVersion>0.1.0.0</FileVersion>
    <IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\Stagecraft.Lang\Stagecraft.Lang.csproj" />
    <InternalsVisibleTo Include="Stagecraft.Cli.Tests" />
  </ItemGroup>
</Project>
```

Test projects (`IsPackable` false, reference xunit, runner, test sdk and the project under test; Cli.Tests uses
TFM `net10.0-windows10.0.19041.0`). Create the solution with `dotnet new sln --format sln -n Stagecraft` and
`dotnet sln add` the four projects.

- [ ] **Step 2: Write the failing CLI tests**

`tests/Stagecraft.Cli.Tests/CliAppTests.cs`:
```csharp
using Stagecraft.Cli;
using Xunit;

public class CliAppTests
{
    static (int code, string stdout, string stderr) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = CliApp.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Theory]
    [InlineData("-v")]
    [InlineData("--version")]
    public void Version_prints_name_and_version(string flag)
    {
        var (code, stdout, _) = Run(flag);
        Assert.Equal(0, code);
        Assert.Equal("stagecraft 0.1.0", stdout.Trim());
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    public void Help_lists_flags(string flag)
    {
        var (code, stdout, _) = Run(flag);
        Assert.Equal(0, code);
        Assert.Contains("--help", stdout);
        Assert.Contains("--version", stdout);
    }

    [Fact]
    public void No_arguments_prints_help_and_succeeds()
    {
        var (code, stdout, _) = Run();
        Assert.Equal(0, code);
        Assert.Contains("Usage: stagecraft", stdout);
    }

    [Fact]
    public void Unknown_command_is_a_script_error_with_hint()
    {
        var (code, _, stderr) = Run("frobnicate");
        Assert.Equal(1, code);
        Assert.Contains("unknown command 'frobnicate'", stderr);
        Assert.Contains("stagecraft --help", stderr);
    }
}
```

- [ ] **Step 3: Run tests to verify they fail**

Run: `dotnet test tests/Stagecraft.Cli.Tests --nologo`
Expected: build FAIL — `CliApp` does not exist.

- [ ] **Step 4: Implement the CLI stub**

`src/Stagecraft.Cli/AppVersion.cs`:
```csharp
using System.Reflection;

namespace Stagecraft.Cli;

static class AppVersion
{
    public static string Text { get; } = Read();

    static string Read()
    {
        var info = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                   ?? "0.0.0";
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? info : info[..plus];
    }
}
```

`src/Stagecraft.Cli/CliApp.cs`:
```csharp
namespace Stagecraft.Cli;

static class ExitCodes
{
    public const int Ok = 0, ScriptError = 1, RuntimeFailure = 2, Aborted = 3, Environment = 4;
}

public static class CliApp
{
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            stdout.Write(HelpText.Root);
            return ExitCodes.Ok;
        }
        if (args[0] is "-v" or "--version")
        {
            stdout.WriteLine($"stagecraft {AppVersion.Text}");
            return ExitCodes.Ok;
        }
        stderr.WriteLine($"stagecraft: unknown command '{args[0]}'. Run 'stagecraft --help' for the list of commands.");
        return ExitCodes.ScriptError;
    }
}
```

`src/Stagecraft.Cli/HelpText.cs` — `Root` is a raw string literal:
```
Stagecraft — scripted demo videos for Windows applications.

Usage: stagecraft <command> [options]

Commands:
  (none yet)

Options:
  -h, --help       Show help (also: stagecraft <command> --help)
  -v, --version    Show the version
```
`For(command)` returns `null` for now. `Program.cs`:
```csharp
using System.Text;
using Stagecraft.Cli;

Console.OutputEncoding = new UTF8Encoding(false);
return CliApp.Run(args, Console.Out, Console.Error);
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test --nologo`
Expected: PASS (4 tests + theory rows).

- [ ] **Step 6: Icon, release scripts, forge.toml**

`tools/make-icon.ps1` draws a 256/64/48/32/16 px icon with System.Drawing (rounded square, diagonal gradient
`#7C5CFF → #2E6BFF`, white rounded "play" triangle, a small white arrow-cursor in the lower right) and writes a
PNG-compressed ICO (ICONDIR + ICONDIRENTRY per size + PNG payloads) to `assets/icon/stagecraft.ico`. Run it once and
commit the `.ico`.

`version.ps1`: copy clockt's file and change only: the synopsis text (`Stagecraft`), `Get-CsprojPath` →
`src/Stagecraft.Cli/Stagecraft.Cli.csproj`, wizard regex `'Stagecraft (\d+\.\d+\.\d+)'` (match and replace), and the
`Show-Report`/error strings. Keep the 9-location rule (3 csproj, 1 props, forge app version, 3 wizard strings,
registry Version) and the dot-source guard.

`tools/test-version-script.ps1` (run by `build.ps1`): dot-sources `version.ps1`, asserts
`Step-SemVer '0.1.9' 'patch' -eq '0.1.10'`, `'minor'` → `0.2.0`, `'major'` → `1.0.0`, `Parse-SemVer 'x'` throws,
copies the four versioned files into a temp folder, runs `Set-Versions <tmp> '1.2.3'`, then asserts
`(Test-Consistent <tmp> '1.2.3').AllOk`; exits 1 with a message on the first failure.

`build.ps1`: clockt's structure minus plugins/session host/skills:
version check → `dotnet build -c Release` → unless `-SkipTests`: `tools/test-version-script.ps1` and
`dotnet test -c Release --no-build --filter "Category!=RealScreen"` → stop only `stagecraft` processes whose `Path`
is `dist\<rid>\stagecraft.exe` (print a warning that an in-progress recording from that copy is aborted) →
`Reset-BuildDirectory dist\<rid>` (same guard function as clockt) →
`dotnet publish src\Stagecraft.Cli -c Release -r <rid> --self-contained -p:PublishSingleFile=false
-p:DebugType=embedded -p:PublishReadyToRun=true -o dist\<rid>` → copy `LICENSE.txt`,
`assets/icon/stagecraft.ico` as `app.ico`, `docs/language-reference.md`, `syntaxes/` (when present) → verify
`stagecraft.exe` exists → print summary.

`installer.ps1`: clockt's file; setup name `Stagecraft-Setup-$version.exe`, payload check list
`stagecraft.exe, stagecraft.dll, app.ico, LICENSE.txt`, binary version check on `stagecraft.dll`, no plugin bundle
check, prune pattern `Stagecraft-Setup-*.exe`. Keep `Assert-GuiExecutable`, `Invoke-Forge`, `-KeepOldInstallers`.

`forge.toml`:
```toml
[app]
name    = "Stagecraft"
version = "0.1.0"
id      = "io.fezcode.stagecraft"
icon    = "assets/icon/stagecraft.ico"

[meta]
publisher = "Samil Bulbul"
comments  = "Scripted demo videos for Windows applications"

[ui]
theme        = "mica"
window_title = "Stagecraft Setup"

[install]
default_dir = "${LOCALAPPDATA}/Programs/Stagecraft"

# Takes, renders and project folders belong to the user and are never touched. Settings live in
# %APPDATA%\fezcode\Stagecraft and are only removed when the user ticks "Also remove my settings and data".
[uninstall]
settings_dirs = ["${APPDATA}/fezcode/Stagecraft"]

[[steps]]
type  = "welcome"
title = "Stagecraft 0.1.0"
body  = "This wizard will install Stagecraft 0.1.0 on your computer.\n\nStagecraft turns a .stage script into a produced demo video: it drives real Windows applications, records only the declared window and renders cursor, zooms, captions and slides.\n\nClick Next to continue."

[[steps]]
type  = "license"
title = "License Agreement"
body  = "Please review the license terms below before continuing the installation."
file  = "LICENSE.txt"

[[steps]]
type  = "folder"
title = "Select Folder"
body  = "Choose where to install Stagecraft 0.1.0."

[[steps]]
type  = "install"
title = "Installing..."
body  = "Copying files to your system."

[[steps]]
type  = "finish"
title = "Installation Complete"
body  = "Stagecraft has been installed and added to your PATH.\n\nOpen a new terminal and run `stagecraft --help`.\n\nClick Finish to close the installer."

[[dirs]]
src = "dist/win-x64"
dst = "${INSTALLDIR}"

[[env]]
scope   = "user"
name    = "PATH"
prepend = "${INSTALLDIR}"

[[registry]]
hive  = "HKCU"
key   = "Software\\fezcode\\Stagecraft"
value = "InstallDir"
data  = "${INSTALLDIR}"

[[registry]]
hive  = "HKCU"
key   = "Software\\fezcode\\Stagecraft"
value = "Version"
data  = "0.1.0"
```
(No launch-after-install yet: the CLI has no window. The Studio, phase 4, adds the launch option AGENTS.md asks for.)

- [ ] **Step 7: Verify the tooling**

Run: `./version.ps1` → all 9 locations `ok`. Run: `./tools/test-version-script.ps1` → exit 0.
Run: `./build.ps1` → tests pass, `dist/win-x64/stagecraft.exe` exists; `dist\win-x64\stagecraft.exe -v` prints
`stagecraft 0.1.0`. Run `../Forge/build/forge.exe validate forge.toml` through `installer.ps1 -SkipBuild` →
`dist/installer/Stagecraft-Setup-0.1.0.exe` exists and is GUI subsystem. (Do not launch it — no RELEASE requested.)

- [ ] **Step 8: Commit**

`.gitignore` gains `dist/`. README "Status" becomes "phase 1 in progress — language and CLI (`check`, `fmt`,
`plan`)" plus a "Build" section (`./build.ps1`, `dotnet test`). Commit with a message file:
`Add solution skeleton, CLI stub and release tooling`.

---

### Task 2: Source text, diagnostics and suggestions

**Files:**
- Create: `src/Stagecraft.Lang/Text/SourceText.cs`, `src/Stagecraft.Lang/Text/IFileSystem.cs`,
  `src/Stagecraft.Lang/Diagnostics/{Diagnostic,DiagnosticBag,DiagnosticCodes,Suggest}.cs`
- Test: `tests/Stagecraft.Lang.Tests/SourceTextTests.cs`, `tests/Stagecraft.Lang.Tests/SuggestTests.cs`

**Interfaces:**
- Produces:
  - `readonly record struct SourcePosition(int Offset, int Line, int Column)` (1-based line/column; `ToString()` = `"L:C"`)
  - `readonly record struct SourceSpan(SourcePosition Start, SourcePosition End)`; `static SourceSpan Cover(SourceSpan a, SourceSpan b)`; `bool IsEmpty`
  - `sealed class SourceText(string path, string text)`: `Path`, `Text`, `bool HasBom`, `string NewLine` ("\r\n" if the first line break is CRLF else "\n"), `SourcePosition PositionAt(int offset)`, `SourceSpan SpanOf(int start, int end)`, `string LineText(int line)`
  - `interface IFileSystem { bool FileExists(string path); string ReadAllText(string path); }`, `PhysicalFileSystem`, `InMemoryFileSystem(IDictionary<string,string>)` (paths normalised with `Path.GetFullPath`)
  - `enum Severity { Error, Warning, Info }`, `sealed record TextEdit(SourceSpan Span, string NewText)`,
    `sealed record Diagnostic(string Code, Severity Severity, string Message, SourceSpan Span, string Path)` with
    `init` lists `Fixes` (`IReadOnlyList<TextEdit>`) and `Related` (`IReadOnlyList<SourceSpan>`), and
    `string Format()` → `"{Path}:{Line}:{Col}  {error|warning|info} {Code}  {Message}"`
  - `sealed class DiagnosticBag : IEnumerable<Diagnostic>`: `Add(Diagnostic)`, `Error(code, span, message, fixes?)`,
    `Warning(...)`, `Info(...)`, `AddRange`, `bool HasErrors`, `int Count`, `IReadOnlyList<Diagnostic> Sorted()`
    (by path, offset, code). Constructed with the current `path`.
  - `static class DiagnosticCodes` with `const string` per code and `IReadOnlyList<(string Code, Severity Severity, string Title)> All`
  - `static class Suggest`: `int Distance(string a, string b)` (Levenshtein, case-insensitive),
    `IReadOnlyList<string> Closest(string input, IEnumerable<string> candidates, int maxDistance = 3, int max = 5)`
    (distance ≤ max **or** candidate starts with input, sorted by distance then name), `string? Best(...)`,
    `string DidYouMean(string input, IEnumerable<string> candidates)` → `"; did you mean `x`?"` or `""`.

Diagnostic codes (all of them, used by later tasks):

| Code | Sev | Title |
|---|---|---|
| STG0001 | error | Unexpected token; expected something else |
| STG0002 | error | Unterminated string |
| STG0003 | error | Unterminated block comment |
| STG0004 | error | Unexpected character |
| STG0005 | error | Missing closing `}`, `)` or `]` |
| STG0006 | error | Invalid escape sequence |
| STG0101 | error | Duration needs a unit |
| STG0102 | error | Unknown unit suffix |
| STG0103 | error | Value has the wrong type |
| STG0104 | error | Value out of range |
| STG0201 | error | Unknown name (cursor, easing, transition, layout, role, …) |
| STG0202 | error | Unknown statement |
| STG0203 | error | Unknown option |
| STG0204 | error | Missing required argument |
| STG0205 | error | Option given twice |
| STG0206 | error | Unexpected argument |
| STG0207 | error | Statement not allowed here |
| STG0208 | error | Block required or not allowed |
| STG0301 | warning | Pinned statement starts before the previous one ends |
| STG0302 | error | Two pointer actions run at the same time |
| STG0401 | error | Marker is not defined |
| STG0402 | error | Unknown variable |
| STG0403 | error | Unknown define |
| STG0404 | error | Wrong number of arguments |
| STG0405 | error | Recursive define |
| STG0406 | error | Import not found or cyclic |
| STG0407 | warning | Marker defined in both script and sidecar |
| STG0408 | error | Duplicate definition |
| STG0409 | error | Unknown target |
| STG0501 | warning | Monitor/region capture needs privacy confirmation |
| STG0502 | warning | Absolute screen coordinates are fragile |
| STG0503 | warning | Live actions but no target declared |
| STG0601 | error | Key chord cannot be injected |
| STG0602 | error | Unknown key name |
| STG0701 | error | Invalid regular expression |
| STG0702 | warning | Window resized during a take (runtime) |

Constant names in `DiagnosticCodes` (value = the code string):
STG0001 `UnexpectedToken`, 0002 `UnterminatedString`, 0003 `UnterminatedComment`, 0004 `UnexpectedCharacter`,
0005 `MissingClose`, 0006 `InvalidEscape`, 0101 `DurationNeedsUnit`, 0102 `UnknownUnit`, 0103 `WrongType`,
0104 `OutOfRange`, 0201 `UnknownName`, 0202 `UnknownStatement`, 0203 `UnknownOption`, 0204 `MissingArgument`,
0205 `DuplicateOption`, 0206 `UnexpectedArgument`, 0207 `NotAllowedHere`, 0208 `BlockRule`, 0301 `LatePin`,
0302 `ConcurrentPointer`, 0401 `MarkerUndefined`, 0402 `UnknownVariable`, 0403 `UnknownDefine`,
0404 `WrongArgumentCount`, 0405 `RecursiveDefine`, 0406 `ImportProblem`, 0407 `MarkerConflict`,
0408 `DuplicateDefinition`, 0409 `UnknownTarget`, 0501 `PrivacyPreflight`, 0502 `ScreenCoordinates`,
0503 `NoTarget`, 0601 `ForbiddenChord`, 0602 `UnknownKey`, 0701 `InvalidRegex`, 0702 `WindowResized`.

- [ ] **Step 1: Write the failing tests**

```csharp
// SourceTextTests.cs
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
        var s = new SourceText("a.stage", "\uFEFFx\r\ny");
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

// SuggestTests.cs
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
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Stagecraft.Lang.Tests --nologo` → build FAIL (types missing).

- [ ] **Step 3: Implement**

`SourceText`: strip a leading `\uFEFF` (set `HasBom`), compute `lineStarts` by scanning for `\n` (a `\r\n` pair is one
break; a lone `\r` is also a break), `PositionAt` does a binary search over `lineStarts`; column = offset − lineStart + 1.
`LineText` trims the trailing `\r`. `Suggest.Distance` is the classic two-row Levenshtein over
`char.ToLowerInvariant`. `Closest` filters, orders and takes `max`. Everything else is direct from the interface list.

- [ ] **Step 4: Run tests to verify they pass** — `dotnet test tests/Stagecraft.Lang.Tests --nologo` → PASS.

- [ ] **Step 5: Commit** — `Add source text, diagnostics and name suggestions`.

---

### Task 3: Lexer — numbers, units, identifiers, punctuation, comments, newlines

**Files:**
- Create: `src/Stagecraft.Lang/Syntax/Token.cs`, `src/Stagecraft.Lang/Syntax/Lexer.cs`
- Test: `tests/Stagecraft.Lang.Tests/LexerTests.cs`

**Interfaces:**
- Consumes: `SourceText`, `DiagnosticBag`, `DiagnosticCodes`.
- Produces:
```csharp
public enum TokenKind
{
    EndOfFile, Newline, Semicolon, Comment,
    Identifier, String, Number, Duration, Scale, Percent, Angle, Dimension, Size, Hash,
    LBrace, RBrace, LParen, RParen, LBracket, RBracket,
    Comma, Colon, Dot, At, Tilde, Plus, Minus, Equals, Greater, GreaterGreater, Slash, Other, Bad,
}

public sealed class Token
{
    public required TokenKind Kind { get; init; }
    public required string Text { get; init; }        // exact source text
    public required SourceSpan Span { get; init; }
    public bool LeadingSpace { get; init; }            // whitespace, comment, line start or file start before it
    public double Number { get; init; }                // numeric tokens: the number part
    public string Unit { get; init; } = "";            // ms s m f | x | % | deg | dp px
    public int Width { get; init; }                    // Size
    public int Height { get; init; }                   // Size
    public StringLiteral? StringValue { get; init; }   // String (Task 4)
    public override string ToString() => $"{Kind} '{Text}'";
}

public sealed partial class Lexer
{
    public Lexer(SourceText source, DiagnosticBag diagnostics);
    public IReadOnlyList<Token> Lex();   // always ends with EndOfFile
}
```

Rules (spec 01 §2 plus the plan's decisions):
- Whitespace: space, tab. Newline (`\n`, `\r\n`, `\r`) → `Newline` token **only when paren/bracket depth is 0**.
- `\` followed by optional spaces/tabs and a line break: line continuation, no token.
- Comments → `Comment` token (text = whole comment): `//…` to end of line; `#` followed by end of input or a
  character that is not `[A-Za-z0-9]` to end of line; `/* … */` (non-nesting; unterminated → STG0003, comment runs to
  end of input).
- `#` followed by `[A-Za-z0-9]+` → `Hash`, `Text` = `#` + run.
- Identifier `[A-Za-z_][A-Za-z0-9_-]*`, a `-` is part of it only when followed by `[A-Za-z0-9_]` (`a-b` one token,
  `a -` two). `r"` starts a raw string (Task 4).
- Number: `[0-9][0-9_]*(\.[0-9]+)?` or `\.[0-9]+` (the `.5` form only when the previous char is whitespace, `(`, `,`,
  `[`, or start). Underscores are dropped from the value. Then an immediately adjacent suffix run `[A-Za-z%]+`:
  `ms|s|m|f` → `Duration`; `x` followed by a digit → `Size` (second integer read; both parts must be integers, else
  STG0102); `x` → `Scale`; `%` → `Percent`; `deg` → `Angle`; `dp|px` → `Dimension`; anything else → `Bad` + STG0102
  "Unknown unit `sec` (use ms, s, m, f, x, %, deg, dp or px)".
- `>>` → `GreaterGreater`; single chars `{ } ( ) [ ] , : . @ ~ + - = > / ;` map to their kinds; any other printable
  char (`'`, `` ` ``, `\` not before a newline, `*`, `!`, `?`, `&`, `|`, `$`, `^`) → `Other`; control chars / others →
  `Bad` + STG0004.
- `LeadingSpace` is true at file start, after whitespace, after a newline, after a comment, after a line continuation.

- [ ] **Step 1: Write the failing tests**

```csharp
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Xunit;

public class LexerTests
{
    internal static (List<Token> tokens, DiagnosticBag diags) Lex(string text)
    {
        var d = new DiagnosticBag("t.stage");
        var toks = new Lexer(new SourceText("t.stage", text), d).Lex().ToList();
        return (toks, d);
    }

    static TokenKind[] Kinds(string text) => Lex(text).tokens.Select(t => t.Kind).ToArray();

    [Theory]
    [InlineData("600ms", TokenKind.Duration, 600, "ms")]
    [InlineData("0.6s", TokenKind.Duration, 0.6, "s")]
    [InlineData("1.5m", TokenKind.Duration, 1.5, "m")]
    [InlineData("12f", TokenKind.Duration, 12, "f")]
    [InlineData("1.4x", TokenKind.Scale, 1.4, "x")]
    [InlineData("50%", TokenKind.Percent, 50, "%")]
    [InlineData("15deg", TokenKind.Angle, 15, "deg")]
    [InlineData("12dp", TokenKind.Dimension, 12, "dp")]
    [InlineData("120px", TokenKind.Dimension, 120, "px")]
    [InlineData("1_000", TokenKind.Number, 1000, "")]
    [InlineData(".5", TokenKind.Number, 0.5, "")]
    public void Lexes_numbers_with_units(string text, TokenKind kind, double value, string unit)
    {
        var (toks, d) = Lex(text);
        Assert.Empty(d);
        Assert.Equal(kind, toks[0].Kind);
        Assert.Equal(value, toks[0].Number, 6);
        Assert.Equal(unit, toks[0].Unit);
    }

    [Fact]
    public void Lexes_sizes()
    {
        var t = Lex("1600x960").tokens[0];
        Assert.Equal(TokenKind.Size, t.Kind);
        Assert.Equal((1600, 960), (t.Width, t.Height));
    }

    [Fact]
    public void Unknown_unit_is_reported()
    {
        var (toks, d) = Lex("0.6sec");
        Assert.Equal(TokenKind.Bad, toks[0].Kind);
        Assert.Equal(DiagnosticCodes.UnknownUnit, d.Single().Code);
    }

    [Fact]
    public void Identifiers_allow_inner_hyphens()
    {
        var (toks, _) = Lex("arrow-modern pause-after a -");
        Assert.Equal(["arrow-modern", "pause-after", "a", "-"], toks.Where(t => t.Kind != TokenKind.EndOfFile).Select(t => t.Text));
    }

    [Fact]
    public void Hash_comment_versus_colour_and_index()
    {
        var (toks, _) = Lex("x #7c5cff #2 # a comment\n#also comment? no: this is Hash");
        Assert.Equal(TokenKind.Hash, toks[1].Kind);
        Assert.Equal("#7c5cff", toks[1].Text);
        Assert.Equal(TokenKind.Hash, toks[2].Kind);
        Assert.Equal(TokenKind.Comment, toks[3].Kind);
        Assert.Equal("# a comment", toks[3].Text);
        Assert.Equal(TokenKind.Hash, toks[5].Kind); // "#also" directly followed by a letter
    }

    [Fact]
    public void Line_and_block_comments()
    {
        Assert.Equal(
            [TokenKind.Identifier, TokenKind.Comment, TokenKind.Newline, TokenKind.Comment, TokenKind.Identifier, TokenKind.EndOfFile],
            Kinds("a // x\n/* multi\nline */b"));
    }

    [Fact]
    public void Unterminated_block_comment_is_reported()
    {
        var (_, d) = Lex("a /* never closed");
        Assert.Equal(DiagnosticCodes.UnterminatedComment, d.Single().Code);
    }

    [Fact]
    public void Newlines_inside_parens_and_brackets_are_suppressed()
    {
        Assert.Equal(
            [TokenKind.LParen, TokenKind.Number, TokenKind.Comma, TokenKind.Number, TokenKind.RParen, TokenKind.Newline, TokenKind.EndOfFile],
            Kinds("(1,\n 2)\n"));
    }

    [Fact]
    public void Backslash_continues_a_line()
    {
        Assert.Equal([TokenKind.Identifier, TokenKind.Identifier, TokenKind.EndOfFile], Kinds("a \\\n  b"));
    }

    [Fact]
    public void Punctuation_and_leading_space()
    {
        var (toks, _) = Lex("ctrl+shift+p a>>b tab:\"x\".middle");
        Assert.Equal(TokenKind.Plus, toks[1].Kind);
        Assert.False(toks[1].LeadingSpace);
        Assert.True(toks[5].LeadingSpace);
        Assert.Equal(TokenKind.GreaterGreater, toks[6].Kind);
        Assert.Equal(TokenKind.Colon, toks[9].Kind);
        Assert.Equal(TokenKind.Dot, toks[11].Kind);
    }

    [Fact]
    public void Crlf_positions_are_correct()
    {
        var (toks, _) = Lex("a\r\nb");
        Assert.Equal(TokenKind.Newline, toks[1].Kind);
        Assert.Equal((2, 1), (toks[2].Span.Start.Line, toks[2].Span.Start.Column));
    }

    [Fact]
    public void Control_character_is_bad()
    {
        var (toks, d) = Lex("a \u0001 b");
        Assert.Contains(toks, t => t.Kind == TokenKind.Bad);
        Assert.Equal(DiagnosticCodes.UnexpectedCharacter, d.Single().Code);
    }

    [Fact]
    public void Duration_slash_char_rate()
    {
        Assert.Equal([TokenKind.Duration, TokenKind.Slash, TokenKind.Identifier, TokenKind.EndOfFile], Kinds("60ms/char"));
    }
}
```
(`DiagnosticCodes` constant names are listed in Task 2.)

- [ ] **Step 2: Run tests to verify they fail** — build FAIL (`Lexer` missing).

- [ ] **Step 3: Implement `Token.cs` and `Lexer.cs`**

Structure of `Lexer.Lex()`:
```csharp
public IReadOnlyList<Token> Lex()
{
    var tokens = new List<Token>();
    var leading = true;
    while (true)
    {
        if (pos >= text.Length) { tokens.Add(Make(TokenKind.EndOfFile, pos, pos, leading)); return tokens; }
        var c = text[pos];
        if (c is ' ' or '\t') { pos++; leading = true; continue; }
        if (c == '\\' && IsContinuation()) { SkipContinuation(); leading = true; continue; }
        if (c is '\r' or '\n')
        {
            var start = pos;
            pos += c == '\r' && Peek(1) == '\n' ? 2 : 1;
            if (depth == 0) tokens.Add(Make(TokenKind.Newline, start, pos, leading));
            leading = true;
            continue;
        }
        if (TryComment(out var comment)) { tokens.Add(comment with leading); leading = true; continue; }
        var token = c switch
        {
            '"' => LexString(leading),
            'r' when Peek(1) == '"' => LexRawString(leading),
            _ when char.IsAsciiLetter(c) || c == '_' => LexIdentifier(leading),
            _ when char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(Peek(1)) && DotCanStartNumber()) => LexNumber(leading),
            '#' => LexHash(leading),
            _ => LexPunctuation(leading),
        };
        tokens.Add(token);
        leading = false;
    }
}
```
`depth` increments on `(`/`[` and decrements (not below 0) on `)`/`]`. `Make` builds a `Token` with
`source.SpanOf(start, end)` and `Text = text[start..end]`. Until Task 4, `LexString`/`LexRawString` live in
`Lexer.Strings.cs` as a minimal version: read to the closing `"` without escapes (Task 4 replaces it).

- [ ] **Step 4: Run tests to verify they pass** — PASS.

- [ ] **Step 5: Commit** — `Add lexer for numbers, units, identifiers, punctuation and comments`.

---

### Task 4: Lexer — strings, escapes, raw, triple-quoted, interpolation

**Files:**
- Create: `src/Stagecraft.Lang/Syntax/StringLiteral.cs`; complete `src/Stagecraft.Lang/Syntax/Lexer.Strings.cs`
- Test: `tests/Stagecraft.Lang.Tests/LexerStringTests.cs`

**Interfaces:**
- Produces:
```csharp
public enum StringStyle { Normal, Raw, Triple }
public abstract record StringPart;
public sealed record TextPart(string Text) : StringPart;
public sealed record InterpolationPart(string Name, SourceSpan Span) : StringPart;

public sealed record StringLiteral(IReadOnlyList<StringPart> Parts, StringStyle Style)
{
    public bool IsConstant => Parts.All(p => p is TextPart);
    public string ConstantText => string.Concat(Parts.OfType<TextPart>().Select(p => p.Text)); // only meaningful if IsConstant
    public IEnumerable<InterpolationPart> Interpolations => Parts.OfType<InterpolationPart>();
    public string Render(Func<string, string?> resolve);  // unresolved names stay "{name}"
    public string Display => string.Concat(Parts.Select(p => p is TextPart t ? t.Text : "{" + ((InterpolationPart)p).Name + "}"));
    public static StringLiteral Constant(string text) => new([new TextPart(text)], StringStyle.Normal);
    public StringLiteral Substitute(Func<string, StringLiteral?> lookup); // splices parts of found names, merges adjacent text
}
```

Rules:
- Normal `"…"`: escapes `\"` `\\` `\n` `\t` `\u{hex}` (1–6 hex digits, valid scalar); other `\x` → STG0006, keep `x`.
  `{{` → `{`, `}}` → `}`, `{name}` with name `[A-Za-z_][A-Za-z0-9_-]*` → `InterpolationPart`; a `{` not starting a
  valid `{name}` and a lone `}` are literal. A line break or end of input before the closing quote → STG0002, the token
  ends there (the line break is not consumed).
- Raw `r"…"`: no escapes, no interpolation, cannot contain `"`; unterminated → STG0002.
- Triple `"""…"""`: may span lines; no escapes; interpolation and `{{ }}` as normal. If the content starts with a line
  break it is dropped; if the last line is only whitespace it is dropped; the common leading whitespace of the
  non-blank lines is removed; line breaks inside become `\n`. Unterminated → STG0002.

- [ ] **Step 1: Write the failing tests**

```csharp
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Syntax;
using Xunit;

public class LexerStringTests
{
    static (Token token, Stagecraft.Lang.Diagnostics.DiagnosticBag d) One(string text)
    {
        var (toks, d) = LexerTests.Lex(text);
        return (toks[0], d);
    }

    [Fact]
    public void Escapes()
    {
        var (t, d) = One("\"a\\\"b\\\\c\\nd\\te\\u{1F600}\"");
        Assert.Empty(d);
        Assert.Equal("a\"b\\c\nd\te😀", t.StringValue!.ConstantText);
    }

    [Fact]
    public void Invalid_escape_is_reported_and_kept()
    {
        var (t, d) = One("\"a\\qb\"");
        Assert.Equal(DiagnosticCodes.InvalidEscape, d.Single().Code);
        Assert.Equal("aqb", t.StringValue!.ConstantText);
    }

    [Fact]
    public void Interpolation_and_literal_braces()
    {
        var (t, _) = One("\"{take}/home {{x}} {run-id} { not\"");
        var parts = t.StringValue!.Parts;
        Assert.Equal(new InterpolationPart("take", parts.OfType<InterpolationPart>().First().Span), parts[0]);
        Assert.Equal(["take", "run-id"], t.StringValue.Interpolations.Select(i => i.Name));
        Assert.Equal("{take}/home {x} {run-id} { not", t.StringValue.Display);
    }

    [Fact]
    public void Raw_string_keeps_backslashes_and_braces()
    {
        var (t, d) = One("r\"D:\\Apps\\{x}\"");
        Assert.Empty(d);
        Assert.Equal(StringStyle.Raw, t.StringValue!.Style);
        Assert.Equal("D:\\Apps\\{x}", t.StringValue.ConstantText);
    }

    [Fact]
    public void Triple_quoted_dedents()
    {
        var (t, d) = One("\"\"\"\n    line one\n      two {x}\n    \"\"\"");
        Assert.Empty(d);
        Assert.Equal("line one\n  two {x}", t.StringValue!.Display);
        Assert.Equal(StringStyle.Triple, t.StringValue.Style);
    }

    [Fact]
    public void Unterminated_string_stops_at_line_end()
    {
        var (toks, d) = LexerTests.Lex("\"abc\nnext");
        Assert.Equal(DiagnosticCodes.UnterminatedString, d.Single().Code);
        Assert.Equal(TokenKind.Newline, toks[1].Kind);
        Assert.Equal("next", toks[2].Text);
    }

    [Fact]
    public void Non_ascii_text_and_columns()
    {
        var (toks, d) = LexerTests.Lex("title \"clockt — merge 😀 •\" x");
        Assert.Empty(d);
        Assert.Equal("clockt — merge 😀 •", toks[1].StringValue!.ConstantText);
        // column counts UTF-16 code units: "title " (6) + string (21 incl. quotes, 😀 = 2 units) + space
        Assert.Equal(1 + 6 + toks[1].Text.Length + 1, toks[2].Span.Start.Column);
    }

    [Fact]
    public void Render_resolves_known_names_only()
    {
        var (t, _) = One("\"{take}/{other}\"");
        Assert.Equal("C:/t/{other}", t.StringValue!.Render(n => n == "take" ? "C:/t" : null));
    }
}
```

- [ ] **Step 2: Run tests to verify they fail** — FAIL (`StringValue` null / types missing).

- [ ] **Step 3: Implement** `StringLiteral` (parts list built with a `StringBuilder` for text runs; adjacent text
parts merged) and the three lexing functions per the rules. `Substitute` maps each `InterpolationPart` through
`lookup`; a non-null result's parts are spliced in.

- [ ] **Step 4: Run tests to verify they pass** — PASS (also re-run `LexerTests`).

- [ ] **Step 5: Commit** — `Lex strings: escapes, raw, triple-quoted and interpolation`.

---

### Task 5: Parser — statements, blocks, pins, `async`, trivia and recovery

**Files:**
- Create: `src/Stagecraft.Lang/Syntax/Terms.cs`, `src/Stagecraft.Lang/Syntax/SyntaxNodes.cs`,
  `src/Stagecraft.Lang/Syntax/ISyntaxHints.cs`, `src/Stagecraft.Lang/Syntax/Parser.cs`,
  `src/Stagecraft.Lang/Syntax/Parser.Terms.cs`, `src/Stagecraft.Lang/Syntax/StageParser.cs`
- Test: `tests/Stagecraft.Lang.Tests/ParserStatementTests.cs`

**Interfaces:**
- Produces (terms — all `sealed record`s deriving from `Term`):
```csharp
public abstract record Term(SourceSpan Span)
{
    public bool BreakBefore { get; init; }   // first term of a continuation line
    public bool Glued { get; init; }         // no whitespace between this term and the previous one in the source
}
public sealed record StringTerm(StringLiteral Value, string RawText, SourceSpan Span) : Term(Span);
public sealed record NumberTerm(double Value, string Text, SourceSpan Span) : Term(Span);
public enum UnitKind { Duration, Scale, Percent, Angle, Dimension }
public sealed record UnitTerm(UnitKind Kind, double Value, string Unit, string Text, SourceSpan Span) : Term(Span);
public sealed record SizeTerm(int Width, int Height, string Text, SourceSpan Span) : Term(Span);
public sealed record ColorTerm(string Hex, SourceSpan Span) : Term(Span);            // Hex includes '#'
public sealed record WordTerm(string Name, SourceSpan Span) : Term(Span);
public sealed record VarTerm(string Name, SourceSpan Span) : Term(Span);              // {name}
public sealed record OpTerm(string Op, SourceSpan Span) : Term(Span);                 // = ~ / + - > >> and Other chars
public sealed record PointTerm(Term X, Term Y, SourceSpan Span) : Term(Span);
public sealed record CallTerm(string Name, IReadOnlyList<Term> Args, SourceSpan Span) : Term(Span);
public sealed record ListTerm(IReadOnlyList<Term> Items, SourceSpan Span) : Term(Span);
public sealed record MarkerTerm(string Name, SourceSpan Span) : Term(Span);           // @name
public sealed record SelectorTerm(string Kind, bool IsRegex, Term Value, int? Index, SourceSpan Span) : Term(Span); // Value: StringTerm | VarTerm
public sealed record SelectorAttr(string Name, Term Value, SourceSpan Span);
public sealed record AttrSelectorTerm(string Kind, IReadOnlyList<SelectorAttr> Attrs, int? Index, SourceSpan Span) : Term(Span);
public sealed record ChainTerm(Term Left, bool DirectChild, Term Right, SourceSpan Span) : Term(Span); // '>' descendant, '>>' child
public sealed record AnchorTerm(Term Target, string Name, IReadOnlyList<Term>? Args, SourceSpan Span) : Term(Span); // Args null = no parens
public sealed record OffsetTerm(Term Target, bool Negative, PointTerm Delta, SourceSpan Span) : Term(Span);
public sealed record ChordTerm(string Text, SourceSpan Span) : Term(Span);
public sealed record RateTerm(UnitTerm Duration, string Per, SourceSpan Span) : Term(Span); // 60ms/char
```
- Syntax nodes:
```csharp
public enum TriviaKind { Comment, BlankLine }
public sealed record Trivia(TriviaKind Kind, string Text, SourceSpan Span);
public sealed record PinSyntax(bool FromTakeStart, Term Time, SourceSpan Span);
public sealed record BlockSyntax(IReadOnlyList<StatementSyntax> Statements, IReadOnlyList<Trivia> TrailingTrivia, bool Closed, SourceSpan Span);
public sealed record StatementSyntax(string Verb, SourceSpan VerbSpan, IReadOnlyList<Term> Terms, BlockSyntax? Block,
                                     PinSyntax? Pin, bool IsAsync, SourceSpan Span)
{
    public IReadOnlyList<Trivia> LeadingTrivia { get; init; } = [];
    public Trivia? TrailingComment { get; init; }
}
public sealed record ScriptSyntax(string Path, IReadOnlyList<StatementSyntax> Statements, IReadOnlyList<Trivia> TrailingTrivia, SourceText Source);
public sealed record ParseResult(ScriptSyntax Script, IReadOnlyList<Diagnostic> Diagnostics) { public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error); }
```
- Hints and entry:
```csharp
public interface ISyntaxHints
{
    bool IsChordVerb(string verb);                    // keys, hold-key
    bool IsOptionOf(string verb, string option);      // for continuation lines
}
public sealed class NoSyntaxHints : ISyntaxHints { public static readonly NoSyntaxHints Instance = new(); … false … }
public static class StageParser
{
    public static ISyntaxHints DefaultHints { get; set; } = NoSyntaxHints.Instance; // Task 9 sets it to the registry
    public static ParseResult Parse(string text, string path, ISyntaxHints? hints = null);
}
```

Statement rules:
- A script / block body is a sequence of statements separated by `Newline` or `;`.
- A statement whose verb could not be parsed is reported and skipped — it is **not** added to the list.
- Before each statement, collect leading trivia: each `Comment` token on its own line → `Comment` trivia; two or more
  consecutive `Newline`s before a statement (i.e. at least one empty line) → one `BlankLine` trivia. Comments directly
  before `}` or EOF → the block's / script's `TrailingTrivia`.
- `at [take] <duration>` at statement start → `PinSyntax` (time must be a Duration `UnitTerm`; otherwise STG0001
  "expected a duration after `at`").
- The verb must be an `Identifier`; otherwise STG0001 "Unexpected `X`; expected a statement" and skip to the next
  `Newline`/`;`/`}` (a stray `}` at top level is reported and skipped).
- Terms until `Newline`, `;`, `}`, EOF, or a block-opening `{` (a `{` that is not a `{name}` VarTerm). After a block
  the statement ends.
- A `Comment` token before the line end → `TrailingComment`.
- Trailing `WordTerm("async")` is removed and sets `IsAsync`.
- `{` without its `}` before EOF → STG0005 at the `{` ("Missing `}` for the block opened here"), `Closed = false`.

- [ ] **Step 1: Write the failing tests**

```csharp
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Syntax;
using Xunit;

public class ParserStatementTests
{
    internal static ParseResult P(string text, ISyntaxHints? hints = null) => StageParser.Parse(text, "t.stage", hints);

    [Fact]
    public void Parses_verbs_terms_and_blocks()
    {
        var r = P("scene \"Intro\" {\n  move to tab:\"web\"\n  wait 1s\n}\n");
        Assert.False(r.HasErrors);
        var scene = Assert.Single(r.Script.Statements);
        Assert.Equal("scene", scene.Verb);
        Assert.IsType<StringTerm>(scene.Terms[0]);
        Assert.Equal(["move", "wait"], scene.Block!.Statements.Select(s => s.Verb));
    }

    [Fact]
    public void Semicolons_and_single_line_blocks()
    {
        var r = P("slide stats 3s { stat \"0\" label \"x\" ; stat \"3\" label \"y\" ; animate stats count-up }");
        Assert.False(r.HasErrors);
        Assert.Equal(["stat", "stat", "animate"], r.Script.Statements[0].Block!.Statements.Select(s => s.Verb));
    }

    [Fact]
    public void Pins_and_async()
    {
        var s = P("at take 12s caption \"x\" 2s async").Script.Statements[0];
        Assert.True(s.Pin!.FromTakeStart);
        Assert.Equal(12, ((UnitTerm)s.Pin.Time).Value);
        Assert.True(s.IsAsync);
        Assert.Equal(2, s.Terms.Count);
    }

    [Fact]
    public void Trivia_is_attached()
    {
        var r = P("# head\nwait 1s  # trailing\n\n# before b\nwait 2s\n# end\n");
        var (a, b) = (r.Script.Statements[0], r.Script.Statements[1]);
        Assert.Equal("# head", a.LeadingTrivia.Single().Text);
        Assert.Equal("# trailing", a.TrailingComment!.Text);
        Assert.Equal([TriviaKind.BlankLine, TriviaKind.Comment], b.LeadingTrivia.Select(t => t.Kind));
        Assert.Equal("# end", r.Script.TrailingTrivia.Single().Text);
    }

    [Fact]
    public void Comments_inside_blocks_before_close_brace_are_kept()
    {
        var r = P("together {\n  # first\n  wait 1s\n  # last\n}\n");
        var block = r.Script.Statements[0].Block!;
        Assert.Equal("# first", block.Statements[0].LeadingTrivia.Single().Text);
        Assert.Equal("# last", block.TrailingTrivia.Single().Text);
    }

    [Fact]
    public void Recovers_and_reports_several_errors()
    {
        var r = P("wait 1s\n) oops\nwait 2s\n} \nwait 3s\n");
        Assert.Equal(2, r.Diagnostics.Count(d => d.Code == DiagnosticCodes.UnexpectedToken));
        Assert.Equal(3, r.Script.Statements.Count);
    }

    [Fact]
    public void Missing_close_brace_is_reported_at_open_brace()
    {
        var r = P("scene \"a\" {\n  wait 1s\n");
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal(DiagnosticCodes.MissingClose, d.Code);
        Assert.Equal(1, d.Span.Start.Line);
        Assert.False(r.Script.Statements[0].Block!.Closed);
    }

    [Fact]
    public void Var_reference_versus_block()
    {
        var r = P("move to {src}\nrepeat 2 { wait 1s }");
        Assert.IsType<VarTerm>(r.Script.Statements[0].Terms[1]);
        Assert.NotNull(r.Script.Statements[1].Block);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail** — build FAIL.

- [ ] **Step 3: Implement**

`Parser` holds the token list (comments included) and an index. Helpers: `Current`, `PeekKind(n)`, `Advance()`,
`AtStatementEnd` (`Newline | Semicolon | RBrace | EndOfFile`), `IsVarRefAt(i)` (`LBrace` + `Identifier` + `RBrace`
with `LeadingSpace` false on the 2nd and 3rd tokens), `SkipToStatementEnd()`.

```csharp
List<StatementSyntax> ParseStatements(bool inBlock, out List<Trivia> trailing)
{
    var list = new List<StatementSyntax>();
    var pending = new List<Trivia>();
    var newlines = 0;
    while (true)
    {
        switch (Current.Kind)
        {
            case TokenKind.Newline: newlines++; Advance(); continue;
            case TokenKind.Semicolon: Advance(); continue;
            case TokenKind.Comment:
                if (newlines >= 2 && (list.Count > 0 || pending.Count > 0)) pending.Add(Blank());
                newlines = 0; pending.Add(new Trivia(TriviaKind.Comment, Current.Text, Current.Span)); Advance(); continue;
            case TokenKind.EndOfFile: trailing = pending; return list;
            case TokenKind.RBrace when inBlock: trailing = pending; return list;
            case TokenKind.RBrace: Error(UnexpectedToken, "Unexpected `}`; expected a statement"); Advance(); continue;
        }
        if (newlines >= 2 && list.Count > 0) pending.Insert(0, Blank());   // blank line before the statement's comments
        newlines = 0;
        var stmt = ParseStatement() with { LeadingTrivia = pending };
        pending = [];
        list.Add(stmt);
    }
}
```
(Precise blank-line placement: a `BlankLine` trivia is recorded where ≥ 2 newlines separate two items — previous
statement/comment and the next comment/statement; never at the very start of a block or file.)

`ParseStatement()`: pin → verb (`Identifier` expected; else error + `SkipToStatementEnd()` and return `null`;
the caller does not add it) → `ParseTerms(verb)` loop (Task 6 completes term parsing; in this
task `ParseTerm` handles strings, numbers/units, sizes, words, `{name}`, `@name`, `(x, y)` and `kind:"…"`) → if
`LBrace` and not a VarRef: `ParseBlock()` → trailing comment → async stripping → span = verb start … last consumed
token end. `ParseBlock()`: consume `{`, `ParseStatements(inBlock: true)`, expect `}` (else STG0005 at the `{`).

- [ ] **Step 4: Run tests to verify they pass** — PASS.

- [ ] **Step 5: Commit** — `Parse statements, blocks, pins, trivia with error recovery`.

---

### Task 6: Parser — full term grammar, chords, continuation lines, robustness

**Files:**
- Modify: `src/Stagecraft.Lang/Syntax/Parser.Terms.cs`, `src/Stagecraft.Lang/Syntax/Parser.cs`
- Test: `tests/Stagecraft.Lang.Tests/ParserTermTests.cs`, `tests/Stagecraft.Lang.Tests/ParserRobustnessTests.cs`
- Copy into tests: `tests/Stagecraft.Lang.Tests/Scripts/clockt-merge-and-drag.stage` is **not** copied — tests read
  `docs/examples/clockt-merge-and-drag.stage` via a `RepoPaths.Example(name)` helper that walks up from
  `AppContext.BaseDirectory` to the folder containing `Stagecraft.sln`.

**Interfaces:**
- Consumes: Task 5 node and term types, `ISyntaxHints`.
- Produces: `internal static class RepoPaths` (tests) with `Root`, `Example(string fileName)`.

Term grammar (primary, then postfix while applicable):
- primary: `String` · `Number`/units/`Size` · `Minus` immediately followed (no space) by a numeric token → negated
  number · `Hash` → `ColorTerm` when the text after `#` is 3, 4, 6 or 8 hex digits, else STG0001 "expected a colour
  like `#7c5cff`" · `@`+adjacent `Identifier` → `MarkerTerm` · `(` term `,` term `)` → `PointTerm` (any other count →
  STG0001 "a point needs two coordinates") · `[` terms separated by `,` `]` → `ListTerm` · `{name}` → `VarTerm` ·
  `Identifier` + adjacent `:` → selector: optional `~` (regex), then `String` or `{name}` → `SelectorTerm`
  · `Identifier` + adjacent `[` → `AttrSelectorTerm` with `name = term` pairs separated by `,` · `Identifier` +
  adjacent `(` → `CallTerm` (args separated by `,`, may be empty) · `Identifier` → `WordTerm` · `= ~ / + - > >>`
  and `Other` → `OpTerm`.
- postfix (only on Selector, AttrSelector, Chain, Anchor, Offset, Marker, Var, Call, and the words `cursor`,
  `window`, `focused`, `theme`):
  - `Hash` with all-digit text after a selector (space allowed) → its `Index`;
  - `.` adjacent `Identifier` (no space before `.`) → `AnchorTerm`, with an adjacent `( args )` → `Args`;
  - `>`/`>>` followed by a token that starts a selector (`Identifier` + adjacent `:` or `[`) → `ChainTerm`;
  - `+`/`-` followed by `(` → `OffsetTerm` with the parsed point.
- Duration `UnitTerm` + adjacent `/` + adjacent `Identifier` → `RateTerm`.
- **Chord mode** (`hints.IsChordVerb(verb)`): before normal term parsing, repeatedly: if the current token is an
  `Identifier` for which `hints.IsOptionOf(verb, name)` is true, leave chord mode; otherwise glue the current token and
  every following token with `LeadingSpace == false` (stopping at `Newline`, `;`, `}`, EOF, `Comment`) into one
  `ChordTerm` whose `Text` is the concatenated source text.
- **Glued terms**: a term whose first token has `LeadingSpace == false` (and is not the statement's first term) gets
  `Glued = true`; the formatter prints it without a separating space (so `ctrl+shift` stays `ctrl+shift` even when
  parsed without chord hints).
- **Continuation lines**: when a statement's terms stop at a `Newline`, look past the newline(s)… only one `Newline`
  (no blank line), then if the next token is an `Identifier` whose column is greater than the column of the
  statement's first token (the `at` of a pin, else the verb)
  and `hints.IsOptionOf(verb, text)` — consume the newline and continue parsing terms; the first term parsed from the
  new line gets `BreakBefore = true`.

- [ ] **Step 1: Write the failing tests**

```csharp
using Stagecraft.Lang.Syntax;
using Xunit;

public class ParserTermTests
{
    sealed class Hints : ISyntaxHints
    {
        public bool IsChordVerb(string verb) => verb is "keys" or "hold-key";
        public bool IsOptionOf(string verb, string option) => (verb, option) is ("keys", "gap") or ("caption", "style") or ("hold-key", "for");
    }

    static IReadOnlyList<Term> Terms(string line) =>
        ParserStatementTests.P(line, new Hints()).Script.Statements[0].Terms;

    [Fact]
    public void Selector_with_regex_index_and_anchor_with_args()
    {
        var t = Terms("click ui:~\"^Merge\" #2")[0];
        var sel = Assert.IsType<SelectorTerm>(t);
        Assert.True(sel.IsRegex);
        Assert.Equal(2, sel.Index);

        var a = Assert.IsType<AnchorTerm>(Terms("move to tab:\"api\".at(0.3, 0.9)")[1]);
        Assert.Equal("at", a.Name);
        Assert.Equal(2, a.Args!.Count);
    }

    [Fact]
    public void Attribute_selector_with_var_value()
    {
        var s = Assert.IsType<AttrSelectorTerm>(Terms("role tab = ui[type=ListItem, class=\"SidebarItem\", name={name}]")[2]);
        Assert.Equal(["type", "class", "name"], s.Attrs.Select(a => a.Name));
        Assert.IsType<VarTerm>(s.Attrs[2].Value);
    }

    [Fact]
    public void Chains_and_offsets()
    {
        var c = Assert.IsType<ChainTerm>(Terms("click ui:\"Workspaces\" > ui:\"api\"")[0]);
        Assert.False(c.DirectChild);
        var o = Assert.IsType<OffsetTerm>(Terms("marker @p = ui:\"New Terminal\".right + (-12, 0)")[2]);
        Assert.False(o.Negative);
        Assert.Equal(-12, ((NumberTerm)o.Delta.X).Value);
        Assert.IsType<AnchorTerm>(o.Target);
    }

    [Fact]
    public void Calls_lists_points_markers_colours_rates()
    {
        var t = Terms("x between(@a, @b) [ \"one\", \"two\" ] (50%, 12dp) #7c5cff 60ms/char");
        Assert.IsType<CallTerm>(t[0]);
        Assert.Equal(2, Assert.IsType<ListTerm>(t[1]).Items.Count);
        Assert.IsType<PointTerm>(t[2]);
        Assert.Equal("#7c5cff", Assert.IsType<ColorTerm>(t[3]).Hex);
        Assert.Equal("char", Assert.IsType<RateTerm>(t[4]).Per);
    }

    [Fact]
    public void Chords_glue_adjacent_tokens_until_an_option()
    {
        var t = Terms("keys ctrl+shift+p alt+f4 ctrl+, gap 200ms");
        Assert.Equal(["ctrl+shift+p", "alt+f4", "ctrl+,"], t.OfType<ChordTerm>().Select(c => c.Text));
        Assert.Equal("gap", Assert.IsType<WordTerm>(t[3]).Name);
    }

    [Fact]
    public void Continuation_line_with_known_option()
    {
        var r = ParserStatementTests.P("caption \"x\" 2s\n    style lower-third\nwait 1s", new Hints());
        Assert.Equal(2, r.Script.Statements.Count);
        var cap = r.Script.Statements[0];
        Assert.True(cap.Terms[3].BreakBefore);
        Assert.Equal("lower-third", ((WordTerm)cap.Terms[3]).Name);
    }

    [Fact]
    public void Indented_line_with_unknown_word_is_a_new_statement()
    {
        var r = ParserStatementTests.P("caption \"x\"\n    wait 1s", new Hints());
        Assert.Equal(2, r.Script.Statements.Count);
    }

    [Fact]
    public void Theme_token_anchor()
    {
        var a = Assert.IsType<AnchorTerm>(Terms("set theme.accent #7c5cff")[0]);
        Assert.Equal("accent", a.Name);
    }
}
```

```csharp
// ParserRobustnessTests.cs
using Stagecraft.Lang.Syntax;
using Xunit;

public class ParserRobustnessTests
{
    [Fact]
    public void Example_script_parses_without_syntax_errors()
    {
        var text = File.ReadAllText(RepoPaths.Example("clockt-merge-and-drag.stage"));
        var r = StageParser.Parse(text, "clockt-merge-and-drag.stage");
        Assert.Empty(r.Diagnostics);
    }

    [Fact]
    public void Every_prefix_of_the_example_parses_without_throwing()
    {
        var text = File.ReadAllText(RepoPaths.Example("clockt-merge-and-drag.stage"));
        for (var i = 0; i <= text.Length; i += 7)
        {
            var ex = Record.Exception(() => StageParser.Parse(text[..i], "p.stage"));
            Assert.True(ex is null, $"prefix {i}: {ex}");
        }
    }

    [Theory]
    [InlineData("scene \"a\" {")]
    [InlineData("caption \"unterminated")]
    [InlineData("/* never")]
    [InlineData("move to (1,")]
    [InlineData("role x = ui[name=")]
    [InlineData("}}}}")]
    [InlineData("at")]
    public void Truncated_input_yields_diagnostics(string text)
    {
        var r = StageParser.Parse(text, "t.stage");
        Assert.NotEmpty(r.Diagnostics);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail** — FAIL (new term kinds not produced).

- [ ] **Step 3: Implement** the grammar above in `Parser.Terms.cs`. Every loop must advance at least one token or
exit (guard: if a term parse consumed nothing, report STG0001 and `Advance()`), which is what makes the prefix test
terminate. Unclosed `(`/`[` at a statement end → STG0005 at the opener.

- [ ] **Step 4: Run tests to verify they pass** — PASS (all Lang tests).

- [ ] **Step 5: Commit** — `Parse the full term grammar, key chords and continuation lines`.

---

### Task 7: Formatter

**Files:**
- Create: `src/Stagecraft.Lang/Formatting/StageFormatter.cs`, `src/Stagecraft.Lang/Formatting/TermPrinter.cs`
- Test: `tests/Stagecraft.Lang.Tests/FormatterTests.cs`

**Interfaces:**
- Consumes: `ParseResult`, terms, trivia, `SourceText.NewLine`/`HasBom`.
- Produces: `public static class StageFormatter { public static string Format(ParseResult parsed); }` (throws
  `InvalidOperationException` if `parsed.HasErrors`); `internal static class TermPrinter { public static string Print(Term t); }`.
  The returned text uses the source's newline style and **does not** include the BOM (the CLI writes the BOM back
  when the source had one).

Canonical layout:
- Indent 2 spaces per block depth. One statement per line (semicolon-joined statements are split).
- Statement = `[at [take ]<time> ]<verb> <terms joined by ' ' — no space before a Glued term>[ async][ {`…`}]`. A term with `BreakBefore` starts a
  new line indented by the statement indent + 4.
- Block: ` {` + newline + children + indent + `}`. Empty block: ` {}`.
- Trailing comment: two spaces then the comment text. Leading comments: one per line at the statement's indent.
  Blank lines: at most one, never right after `{`, never right before `}`, never at file start. File ends with exactly
  one newline.
- Terms print canonically: strings, numbers and units use their source text; `(x, y)`; `name(a, b)`;
  `[ a, b ]` (`[]` when empty); `kind:"…"`/`kind:~"…"` + ` #n`; `ui[a=b, c="d"]`; `a > b`, `a >> b`; `t.name`,
  `t.name(a, b)`; `t + (x, y)`, `t - (x, y)`; `{x}`; `@x`; chords and rates as written; `OpTerm` as its op.

- [ ] **Step 1: Write the failing tests**

```csharp
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Syntax;
using Xunit;

public class FormatterTests
{
    static string F(string text) => StageFormatter.Format(StageParser.Parse(text, "t.stage"));

    [Fact]
    public void Normalises_indentation_spacing_and_separators()
    {
        var input = "scene   \"a\"{\n      move to   tab:\"web\"  ;  wait 1s\n   together {  drag to (1,2) ; caption \"x\" }\n}";
        var expected = "scene \"a\" {\n  move to tab:\"web\"\n  wait 1s\n  together {\n    drag to (1, 2)\n    caption \"x\"\n  }\n}\n";
        Assert.Equal(expected, F(input));
    }

    [Fact]
    public void Keeps_comments_and_collapses_blank_lines()
    {
        var input = "\n\n# top\nwait 1s   # why\n\n\n\n# section\nscene \"a\" {\n\n  # first\n  wait 1s\n  # last\n\n}\n# eof";
        var expected = "# top\nwait 1s  # why\n\n# section\nscene \"a\" {\n  # first\n  wait 1s\n  # last\n}\n# eof\n";
        Assert.Equal(expected, F(input));
    }

    [Fact]
    public void Preserves_crlf()
    {
        Assert.Equal("wait 1s\r\nwait 2s\r\n", F("wait 1s\r\nwait 2s"));
    }

    [Fact]
    public void Keeps_continuation_lines_and_pins()
    {
        var hints = new ContinuationHints();
        var parsed = StageParser.Parse("at 4s caption \"x\" 2s\n  style lower-third async", "t.stage", hints);
        Assert.Equal("at 4s caption \"x\" 2s\n    style lower-third async\n", StageFormatter.Format(parsed));
    }

    sealed class ContinuationHints : ISyntaxHints
    {
        public bool IsChordVerb(string verb) => false;
        public bool IsOptionOf(string verb, string option) => option == "style";
    }

    [Fact]
    public void Formatting_is_idempotent_on_the_example()
    {
        var text = File.ReadAllText(RepoPaths.Example("clockt-merge-and-drag.stage"));
        var once = F(text);
        Assert.Equal(once, F(once));
        Assert.Equal(StageParser.Parse(text, "x").Script.Statements.Count, StageParser.Parse(once, "x").Script.Statements.Count);
        foreach (var line in text.Split('\n').Where(l => l.TrimStart().StartsWith('#')))
            Assert.Contains(line.Trim(), once);   // no comment lost
    }

    [Fact]
    public void Refuses_to_format_a_script_with_errors()
    {
        Assert.Throws<InvalidOperationException>(() => F("scene \"a\" {"));
    }
}
```

- [ ] **Step 2: Run tests to verify they fail** — build FAIL.

- [ ] **Step 3: Implement** with a `StringBuilder` writer that tracks indent and emits `\n`, then replaces `\n` with
`source.NewLine` at the end. Blank-line trivia are emitted as one empty line, skipped when they would be the first
thing in a block/file or the last thing before `}`.

- [ ] **Step 4: Run tests to verify they pass** — PASS.

- [ ] **Step 5: Commit** — `Add canonical formatter that keeps comments and term order`.

---

### Task 8: Semantic values, key chords and term binders

**Files:**
- Create: `src/Stagecraft.Lang/Semantics/{Targets,Conditions,KeyChord,Values}.cs`,
  `src/Stagecraft.Lang/Binding/{TermCursor,ValueBinder,ConditionBinder}.cs`
- Test: `tests/Stagecraft.Lang.Tests/KeyChordTests.cs`, `tests/Stagecraft.Lang.Tests/ValueBinderTests.cs`,
  `tests/Stagecraft.Lang.Tests/ConditionBinderTests.cs`

**Interfaces:**
- Produces (namespace `Stagecraft.Lang.Semantics`):
```csharp
public enum CoordUnit { Px, Dp, Percent }
public readonly record struct Coord(double Value, CoordUnit Unit);

public abstract record NameMatch;
public sealed record ExactName(StringLiteral Text) : NameMatch;
public sealed record RegexName(string Pattern) : NameMatch;
public sealed record ParameterName(string Parameter) : NameMatch;          // {name} in role templates

public abstract record Selector;
public sealed record SimpleSelector(string Kind, NameMatch? Name, IReadOnlyDictionary<string, NameMatch> Attributes, int? Index) : Selector;
public sealed record ChainSelector(Selector Ancestor, bool DirectChild, Selector Descendant) : Selector;

public sealed record Anchor(string Name, IReadOnlyList<double> Fractions, Coord? Inset); // .at(fx, fy) → Fractions; .bottom(25%) → Inset

public abstract record TargetExpr;
public sealed record SelectorTarget(Selector Selector) : TargetExpr;
public sealed record WindowPointTarget(Coord X, Coord Y) : TargetExpr;
public sealed record ScreenPointTarget(double X, double Y) : TargetExpr;
public sealed record MarkerTarget(string Name) : TargetExpr;
public sealed record CursorTarget : TargetExpr;
public sealed record FocusedTarget : TargetExpr;
public sealed record WindowTarget : TargetExpr;
public sealed record AnchoredTarget(TargetExpr Inner, Anchor Anchor) : TargetExpr;
public sealed record OffsetTarget(TargetExpr Inner, Coord Dx, Coord Dy) : TargetExpr;   // sign already applied
public sealed record BetweenTarget(TargetExpr A, TargetExpr B, double Fraction) : TargetExpr;

public abstract record RectExpr;
public sealed record TargetRect(TargetExpr Target) : RectExpr;
public sealed record PaddedRect(RectExpr Inner, double Padding) : RectExpr;
public sealed record UnionRect(IReadOnlyList<RectExpr> Parts) : RectExpr;
public sealed record LiteralRect(Coord X, Coord Y, int Width, int Height) : RectExpr;
public sealed record WindowRect : RectExpr;

public enum ElementState { Visible, Hidden, Enabled, Focused }
public abstract record Condition;
public sealed record ElementCondition(TargetExpr Target, ElementState State) : Condition;
public sealed record TextCondition(TargetExpr Target, bool IsRegex, StringLiteral Text) : Condition;
public sealed record WindowCondition(StringLiteral Title, bool Open) : Condition;
public sealed record IdleCondition(double Seconds) : Condition;
public sealed record FileExistsCondition(StringLiteral Path) : Condition;
public sealed record NotCondition(Condition Inner) : Condition;
public sealed record AndCondition(Condition Left, Condition Right) : Condition;
public sealed record OrCondition(Condition Left, Condition Right) : Condition;

public sealed record KeyChord(IReadOnlyList<string> Modifiers, string Key)
{
    public string Canonical { get; }   // "ctrl+shift+p" — modifiers ordered ctrl, shift, alt, win
    public string Display { get; }     // "Ctrl+Shift+P"; named keys title-cased ("Escape", "PageDown", "F5")
    public static bool TryParse(string text, out KeyChord? chord, out string? error, out bool forbidden);
}
public static class KeyNames { public static IReadOnlySet<string> All { get; } public static string? Canonicalize(string name); }

// Values.cs
public sealed record MonitorRef(int? Index, bool Primary, string? Device);
public sealed record TransitionSpec(string Name, double? Seconds, string? Color);
public sealed record MatchString(bool IsRegex, StringLiteral Text);         // window title ~ "…" | = "…"
public sealed record Assignment(string Name, StringLiteral Value);          // env K = "v"
public sealed record LifeSpan(double? Seconds, string? Scope);              // 2s | scene | take
public sealed record Rate(double SecondsPerUnit, string Unit);              // 60ms/char
public sealed record IconRef(string Set, string Name);                      // lucide:"git-merge"
public sealed record TimePoint(double Seconds, bool FromTakeStart);         // [take] <duration>
```
- Binders (namespace `Stagecraft.Lang.Binding`):
```csharp
public sealed class TermCursor   // over IReadOnlyList<Term>
{
    public TermCursor(IReadOnlyList<Term> terms, int start = 0);
    public Term? Current { get; }  public bool AtEnd { get; }  public int Position { get; set; }
    public Term? Peek(int n = 0);  public Term Take();
    public bool IsWord(string name, int n = 0);
}
public sealed class BindContext
{
    public BindContext(DiagnosticBag diagnostics, double fps = 60);
    public DiagnosticBag Diagnostics { get; }  public double Fps { get; set; }
    public IReadOnlySet<string> RoleNames { get; set; }   // builtin roles ∪ declared `role`s
}
public static class ValueBinder
{
    // Each Try* returns false without consuming and without diagnostics when the term cannot be that type;
    // returns true and may add *warnings* (e.g. STG0502) when it can.
    public static bool TryDuration(TermCursor c, BindContext ctx, out double seconds);   // UnitTerm Duration (f uses ctx.Fps)
    public static bool TryTarget(TermCursor c, BindContext ctx, out TargetExpr? target);
    public static bool TryRect(TermCursor c, BindContext ctx, out RectExpr? rect);      // consumes trailing `padded <n>`
    public static bool TrySelector(Term t, BindContext ctx, out Selector? selector);
    public static bool TryChord(Term t, BindContext ctx, out KeyChord? chord);          // ChordTerm or Word/Number; reports STG0601/0602 and returns true with null on a bad chord
    public static bool TryMonitor(TermCursor c, out MonitorRef? monitor);              // [monitor] (n | primary | "\\.\DISPLAY2")
    public static bool TryCoord(Term t, out Coord coord);
    public static TimePoint? TryTime(TermCursor c, BindContext ctx);                   // [take] <duration>
}
public static class ConditionBinder
{
    public static Condition? Bind(TermCursor c, BindContext ctx);   // reports STG0001-style "expected a condition" when it cannot
}
```

Rules:
- `TryTarget` maps: Selector/AttrSelector/Chain → `SelectorTarget` (selector `Kind` must be in `ctx.RoleNames` or be
  `ui`/`window`, else STG0201 with suggestions; `IsRegex` value → `RegexName`, regex compiled with
  `RegexOptions.CultureInvariant` and a 1 s timeout, invalid → STG0701); `PointTerm` → `WindowPointTarget`
  (Number → Px, `px`/`dp` Dimension, Percent); `CallTerm screen(x, y)` → `ScreenPointTarget` + STG0502 warning;
  `CallTerm between(a, b)` → `BetweenTarget(a, b, 0.5)` and a following `at <number>` sets the fraction;
  `MarkerTerm` → `MarkerTarget`; words `cursor`/`focused`/`window` → their targets; `AnchorTerm` → `AnchoredTarget`
  (anchor arguments: `at(fx, fy)` with two numbers in 0..1; edge anchors take one Number(px)/Percent inset);
  `OffsetTerm` → `OffsetTarget` with negated coords when `Negative`.
- Attribute selector attributes: `name id type class help` (others STG0203 with suggestions); `type` values are
  validated against the UIA control type list (`NameSets.ControlTypes`, Task 10; until then any word) — STG0201.
- Role shorthand kinds: `button tab item menu field check radio combo link text pane header slider window`.
- `TryRect`: `rect(target)` → `TargetRect`; `rect((x, y), WxH)` → `LiteralRect`; `union(a, b, …)` → `UnionRect`;
  word `window` → `WindowRect`; any target → `TargetRect`; then `padded <number>` → `PaddedRect`.
- Key names: modifiers `ctrl shift alt win`; `a`–`z`, `0`–`9`, `f1`–`f24`; `enter tab space backspace delete del
  escape esc insert home end pageup pagedown up down left right capslock printscreen pause menu`; `comma period slash
  minus plus equals semicolon quote backquote lbracket rbracket backslash` and their characters
  `, . / - = ; ' `` ` `` [ ] \`; media `volumeup volumedown volumemute medianext mediaprev mediastop mediaplay`.
  Aliases: `esc`→`escape`, `del`→`delete`, `control`→`ctrl`, `windows`→`win`. A chord is `+`-separated, exactly one
  non-modifier key unless the chord is a lone modifier, case-insensitive. `ctrl+alt+delete` (any order/alias) is
  forbidden → STG0601.
- Conditions (spec 01 §7.5):
  `or := and ('or' and)*`, `and := unary ('and' unary)*`, `unary := 'not' unary | primary`,
  `primary := 'idle' DURATION | 'file' STRING 'exists' | 'window' STRING ('open'|'closed')
            | TARGET ('visible'|'hidden'|'enabled'|'focused') | TARGET 'text' ('='|'~') STRING`.

- [ ] **Step 1: Write the failing tests**

```csharp
// KeyChordTests.cs
using Stagecraft.Lang.Semantics;
using Xunit;

public class KeyChordTests
{
    [Theory]
    [InlineData("ctrl+shift+p", "ctrl+shift+p", "Ctrl+Shift+P")]
    [InlineData("Shift+Ctrl+P", "ctrl+shift+p", "Ctrl+Shift+P")]
    [InlineData("alt+f4", "alt+f4", "Alt+F4")]
    [InlineData("esc", "escape", "Escape")]
    [InlineData("ctrl+,", "ctrl+comma", "Ctrl+,")]
    [InlineData("win+d", "win+d", "Win+D")]
    [InlineData("pagedown", "pagedown", "PageDown")]
    [InlineData("shift", "shift", "Shift")]
    public void Parses_and_canonicalises(string text, string canonical, string display)
    {
        Assert.True(KeyChord.TryParse(text, out var c, out var err, out var forbidden), err);
        Assert.False(forbidden);
        Assert.Equal(canonical, c!.Canonical);
        Assert.Equal(display, c.Display);
    }

    [Theory]
    [InlineData("ctrl+alt+delete")]
    [InlineData("alt+ctrl+del")]
    public void Secure_attention_sequence_is_forbidden(string text)
    {
        Assert.False(KeyChord.TryParse(text, out _, out _, out var forbidden));
        Assert.True(forbidden);
    }

    [Theory]
    [InlineData("ctrl+foo")]
    [InlineData("ctrl+")]
    [InlineData("a+b")]
    public void Rejects_bad_chords(string text) => Assert.False(KeyChord.TryParse(text, out _, out _, out _));
}
```

```csharp
// ValueBinderTests.cs
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Xunit;

public class ValueBinderTests
{
    internal static (TermCursor cursor, BindContext ctx) Cur(string termsText)
    {
        var parsed = StageParser.Parse("x " + termsText, "t.stage");
        Assert.False(parsed.HasErrors, string.Join("\n", parsed.Diagnostics.Select(d => d.Format())));
        var ctx = new BindContext(new DiagnosticBag("t.stage"), fps: 50)
        { RoleNames = new HashSet<string>(["button", "tab", "item", "menu", "pane", "ui", "window"]) };
        return (new TermCursor(parsed.Script.Statements[0].Terms), ctx);
    }

    [Theory]
    [InlineData("600ms", 0.6)]
    [InlineData("1.5m", 90)]
    [InlineData("25f", 0.5)]
    public void Durations(string text, double seconds)
    {
        var (c, ctx) = Cur(text);
        Assert.True(ValueBinder.TryDuration(c, ctx, out var s));
        Assert.Equal(seconds, s, 9);
        Assert.True(c.AtEnd);
    }

    [Fact]
    public void Bare_number_is_not_a_duration()
    {
        var (c, ctx) = Cur("0.9");
        Assert.False(ValueBinder.TryDuration(c, ctx, out _));
        Assert.Equal(0, c.Position);
    }

    [Fact]
    public void Anchored_role_selector()
    {
        var (c, ctx) = Cur("tab:\"api\".middle");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var t));
        var a = Assert.IsType<AnchoredTarget>(t);
        Assert.Equal("middle", a.Anchor.Name);
        var sel = Assert.IsType<SimpleSelector>(Assert.IsType<SelectorTarget>(a.Inner).Selector);
        Assert.Equal("tab", sel.Kind);
        Assert.Equal("api", Assert.IsType<ExactName>(sel.Name).Text.ConstantText);
    }

    [Fact]
    public void Points_offsets_and_between()
    {
        var (c, ctx) = Cur("(50%, 12dp)");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var p));
        Assert.Equal(new WindowPointTarget(new Coord(50, CoordUnit.Percent), new Coord(12, CoordUnit.Dp)), p);

        (c, ctx) = Cur("@a - (0, 4dp)");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var o));
        Assert.Equal(new Coord(-4, CoordUnit.Dp), Assert.IsType<OffsetTarget>(o).Dy);

        (c, ctx) = Cur("between(@a, @b) at 0.3");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var b));
        Assert.Equal(0.3, Assert.IsType<BetweenTarget>(b).Fraction);
        Assert.True(c.AtEnd);
    }

    [Fact]
    public void Screen_point_warns()
    {
        var (c, ctx) = Cur("screen(4320, 500)");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var t));
        Assert.IsType<ScreenPointTarget>(t);
        Assert.Equal(DiagnosticCodes.ScreenCoordinates, ctx.Diagnostics.Single().Code);
    }

    [Fact]
    public void Unknown_role_and_bad_regex_are_errors()
    {
        var (c, ctx) = Cur("tabb:\"x\"");
        Assert.True(ValueBinder.TryTarget(c, ctx, out _));
        Assert.Contains("did you mean `tab`", ctx.Diagnostics.Single().Message);

        (c, ctx) = Cur("ui:~\"([\"");
        Assert.True(ValueBinder.TryTarget(c, ctx, out _));
        Assert.Equal(DiagnosticCodes.InvalidRegex, ctx.Diagnostics.Single().Code);
    }

    [Fact]
    public void Rects_with_padding_and_union()
    {
        var (c, ctx) = Cur("rect(ui:\"x\") padded 24");
        Assert.True(ValueBinder.TryRect(c, ctx, out var r));
        Assert.Equal(24, Assert.IsType<PaddedRect>(r).Padding);

        (c, ctx) = Cur("union(@a, @b)");
        Assert.True(ValueBinder.TryRect(c, ctx, out var u));
        Assert.Equal(2, Assert.IsType<UnionRect>(u).Parts.Count);
    }

    [Fact]
    public void Monitors()
    {
        var (c, _) = Cur("monitor 2");
        Assert.True(ValueBinder.TryMonitor(c, out var m));
        Assert.Equal(2, m!.Index);
        (c, _) = Cur("monitor primary");
        Assert.True(ValueBinder.TryMonitor(c, out m));
        Assert.True(m!.Primary);
    }
}
```

```csharp
// ConditionBinderTests.cs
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
    }

    [Fact]
    public void Garbage_is_reported()
    {
        var (c, ctx) = ValueBinderTests.Cur("42");
        Assert.Null(ConditionBinder.Bind(c, ctx));
        Assert.NotEmpty(ctx.Diagnostics);
    }
}
```
(Add `"field"` to the role names set in `Cur`.)

- [ ] **Step 2: Run tests to verify they fail** — build FAIL.

- [ ] **Step 3: Implement** the records, `KeyNames` table, `KeyChord.TryParse`, `TermCursor` and binders per the
rules. `TryTarget` must restore `c.Position` when it returns false.

- [ ] **Step 4: Run tests to verify they pass** — PASS.

- [ ] **Step 5: Commit** — `Add semantic values, key chords and term binders`.

---

### Task 9: Statement registry, binder, structure/header/target/live catalog

**Files:**
- Create: `src/Stagecraft.Lang/Registry/{ValueType,ArgSpec,VerbSpec,NameSets,StatementRegistry,Catalog.Structure,Catalog.Live,Estimates}.cs`,
  `src/Stagecraft.Lang/Binding/{StatementBinder,BoundStatement}.cs`
- Modify: `src/Stagecraft.Lang/Syntax/StageParser.cs` (default hints = `StatementRegistry.Default`)
- Test: `tests/Stagecraft.Lang.Tests/StatementBinderTests.cs`, `tests/Stagecraft.Lang.Tests/RegistryTests.cs`

**Interfaces:**
- Produces:
```csharp
[Flags] public enum Ctx { File = 1, Target = 2, Action = 4, Slide = 8 }   // Action = scene/together/sequence/repeat/define bodies and top level
public enum StatementKind { Header, Structure, TargetSetting, Live, Render, SlideElement, Control }
public enum ValueType
{
    Flag, String, Number, Integer, Duration, Scale, Percent, Size, Point, Color, Word, Bool, Target, Rect,
    Condition, Chord, Easing, Time, Monitor, Icon, StringList, Transition, MatchString, Assignment, LifeSpan,
    Rate, WindowRef, Dimension, Any,
}
public sealed record ArgSpec(string Name, ValueType Type)
{
    public bool Required { get; init; }
    public bool Repeat { get; init; }                     // positional that takes 1..n values (keys chords, env assignments)
    public IReadOnlyList<string> Words { get; init; } = [];  // Word: allowed words; other types: extra accepted words
    public NameSet? Names { get; init; }                  // Word values checked against a registry set
}
public enum BlockRule { None, Optional, Required }
public delegate Estimate EstimateFn(BoundStatement s, EstimateContext ctx);
public sealed record VerbSpec(string Name, StatementKind Kind, Ctx Contexts)
{
    public string? SubVerb { get; init; }                 // e.g. Name "zoom", SubVerb "to"
    public bool DefaultSubVerb { get; init; }             // `zoom <rect>` means `zoom to <rect>`
    public IReadOnlyList<ArgSpec> Positionals { get; init; } = [];
    public IReadOnlyList<ArgSpec> Options { get; init; } = [];
    public BlockRule Block { get; init; }
    public Ctx BlockContext { get; init; } = Ctx.Action;
    public bool AllowRest { get; init; }                  // extra terms kept in BoundStatement.Rest (slide elements, effect params)
    public bool Chords { get; init; }
    public bool Blocks { get; init; } = true;             // occupies its duration in a sequence
    public bool UsesPointer { get; init; }                // for STG0302
    public Func<StatementSyntax, BindContext, BoundValues?>? CustomBind { get; init; }  // let, marker, env, role, part, define, use, set
    public EstimateFn Estimate { get; init; } = Estimates.Zero;
    public string Summary { get; init; } = "";            // one line for docs/help
    public string FullName => SubVerb is null ? Name : $"{Name} {SubVerb}";
}
public sealed class NameSet(string what, IEnumerable<string> names) { public string What { get; } public IReadOnlySet<string> Names { get; } public bool Contains(string n); }
public sealed class StatementRegistry : ISyntaxHints
{
    public static StatementRegistry Default { get; }
    public IReadOnlyList<VerbSpec> Verbs { get; }
    public VerbSpec? Lookup(string verb, string? firstWord, Ctx ctx, out bool consumedSubVerb);
    public IEnumerable<VerbSpec> ByName(string verb);   // any context
    public bool IsChordVerb(string verb);  public bool IsOptionOf(string verb, string option);
}
public sealed class BoundValues   // name → semantic value
{
    public void Set(string name, object value);  public bool Has(string name);
    public T Get<T>(string name);  public T? GetOrDefault<T>(string name);
    public IReadOnlyDictionary<string, object> All { get; }
}
public sealed class BoundStatement
{
    public required StatementSyntax Syntax { get; init; }
    public required VerbSpec Spec { get; init; }
    public required BoundValues Values { get; init; }
    public IReadOnlyList<Term> Rest { get; init; } = [];
    public List<BoundStatement> Children { get; } = [];
    public bool IsAsync { get; init; }
    public TimePoint? Pin { get; init; }
    public SourceSpan Span => Syntax.Span;
    public string Verb => Spec.FullName;
    public string? Label => Values.GetOrDefault<StringLiteral>("as")?.Display;
    public SourceSpan? ExpandedFrom { get; init; }       // `use` site
    public string Path { get; init; } = "";              // file the statement came from (imports)
}
public static class StatementBinder
{
    public static BoundStatement? Bind(StatementSyntax s, Ctx ctx, BindContext bind, StatementRegistry registry);
}
```

Binding algorithm (`StatementBinder.Bind`):
1. `spec = registry.Lookup(verb, firstWordTerm, ctx, out consumed)`. Sub-verb candidates of that name whose
   `SubVerb` equals the first `WordTerm` win; else a `DefaultSubVerb` spec; else the plain spec. None in this context
   but present in another → STG0207 "`launch` is not allowed here (allowed in: target block)"; unknown verb → STG0202
   with suggestions over all verb names (and `FullName`s).
2. Pin/async from syntax. `CustomBind` specs delegate (they still get universal options `as`/`note`).
3. Walk the terms with a `TermCursor` (skipping the sub-verb word): if the current term is a `WordTerm` naming an
   option of this spec (or a universal option: `as` String, `note` String; `timeout` Duration and `in` String for
   `Live`/`Render` kinds), and it is **not** an allowed word of the next unfilled positional, consume it and bind its
   value by `ValueType` (`Flag` takes no value; STG0204 "`ease` needs a value" when missing; STG0205 on repeats).
   Else try the positionals from the current one onward: skip optional ones that do not accept the term, bind the first
   that does (`Repeat` positionals keep consuming while they accept). If nothing accepts: `AllowRest` → append to
   `Rest`; a bare `NumberTerm` while an unfilled `Duration` slot or option exists → STG0101 "Duration needs a unit:
   `0.9` → `0.9s`" with fix `TextEdit(span, text + "s")` and skip; a `WordTerm` → STG0203 "Unknown option `pause-afer`
   for `drag`; did you mean `pause-after`?"; else STG0206 "Unexpected `…`".
4. Missing required positionals/options → STG0204 "`move` needs `to <target>`".
5. Block: `Required` without block → STG0208 "`together` needs a `{ … }` block"; `None` with block → STG0208.
   Children are bound by the caller (`ScriptBinder`, Task 11) in `spec.BlockContext`.

Value binding per `ValueType`: `String` StringTerm → `StringLiteral`; `Number` NumberTerm → double; `Integer`
NumberTerm with integral value; `Duration` → double seconds; `Scale` → double; `Percent` → double (50 for 50%);
`Size` → `(int W, int H)`; `Point` → `WindowPointTarget`; `Color` → hex string or a theme-token word
(`accent ink paper muted danger success`) or `rgb(…)`/`hsl(…)` call (kept as text); `Word` → string (checked against
`Words`/`Names`, STG0201 with suggestions); `Bool` → `on off true false yes no`; `Target`/`Rect`/`Condition` → binders;
`Chord` → `KeyChord`; `Easing` → easing word or `spring(s, d)` (string `"spring(400,30)"`); `Time` → `TimePoint`;
`Monitor` → `MonitorRef`; `Icon` → `IconRef` from `SelectorTerm` with kind `lucide|phosphor|svg`; `StringList` →
`IReadOnlyList<StringLiteral>`; `Transition` → word from transitions + optional duration + optional colour;
`MatchString` → optional `~`/`=` op + string; `Assignment` → `WordTerm`, `=`, `StringTerm`; `LifeSpan` → duration or
word `scene|take`; `Rate` → `RateTerm` or duration (per char); `WindowRef` → string (target name), `window:"…"`
selector, or word `window`; `Dimension` → Number (px) or `px`/`dp` Dimension → `Coord`; `Any` → the raw `Term`.

Catalog (this task: header, structure, target body, control and live). Option lists are exact; `pos` = positional,
`opt` = option, `req` = required. Contexts: `F` file, `T` target body, `A` action.

| Verb | Ctx | Positionals | Options | Notes |
|---|---|---|---|---|
| `title` | F | String req | | Header |
| `output` | F | String req | | |
| `canvas` | F | Size req | `fps` Integer | |
| `speed` | F | Number req | | |
| `theme` | F | String req | | |
| `use preset` | F | String req | | sub-verb |
| `use` | A F | (custom: `name(args)` or `name`) | | Structure |
| `import` | F | String req | | |
| `let` | F A | (custom: `name = <term>`) | | |
| `define` | F A | (custom: `name(p1, p2)` or `name`) | | block Required(A) |
| `marker` | F A | (custom: `@name = <target> [at n]`) | | |
| `target` | F | String req | | block Required(T) |
| `capture window` | F | String req | | |
| `capture monitor` | F | Monitor req | | |
| `capture region` | F | Point req, Size req | `monitor` Monitor req | |
| `scene` | F | String req | `transition` Transition, `background` Color (+words), `chapter` Bool, `hidden` Flag | block Required(A) |
| `together` / `sequence` | A | | | block Required(A) |
| `repeat` | A | Integer req | | block Required(A) |
| `set` | F A | (custom: `<option> <value>`) | | options: `target-timeout` Duration, `keycast` Bool, `sample-rate` Integer, `on-interference` Word(pause, abort), `seed` Integer, `auto-cursor` Bool, `theme.<token>` Color |
| `log` / `checkpoint` / `fail` | A | String req | | Control |
| `launch` | T | String req | `args` String, `cwd` String | TargetSetting |
| `attach` | T | | | |
| `env` | T | Assignment req | | |
| `window` | T | | `title` MatchString, `process` String, `class` String | |
| `place` | T | | `on` Monitor, `at` Point, `size` Size | |
| `ready when` | T | Condition req | `timeout` Duration | |
| `close` | T | Word(on, off) req, Word(finish) | | |
| `role` | T | (custom: `<name> = <selector>`, `{name}` allowed) | | |
| `part` | T | (custom: `<part> of <role> = <selector>`) | | |
| `move` | A | Duration | `to` Target req, `ease` Easing, `path` Word(straight, arc, human) | Live, pointer |
| `click` | A | Target, Duration | `button` Word(left, right, middle), `hold` Duration | pointer |
| `double-click` / `right-click` / `middle-click` | A | Target, Duration | `hold` Duration | pointer |
| `press` | A | Target | `button` Word | pointer |
| `release` | A | | `button` Word | pointer |
| `drag` | A | Duration | `from` Target, `to` Target req, `ease`, `path`, `hold` Duration, `pause-before` Duration, `pause-after` Duration | pointer |
| `hover` | A | Target req, Duration | | pointer |
| `scroll` | A | Target, Word(up, down, left, right) req, Dimension req (notches as Number), Duration | | pointer |
| `keys` | A | Chord req Repeat | `gap` Duration, `show` Flag, `hide` Flag | Chords |
| `type` | A | String req, Rate | `secret` Flag, `jitter` Duration, `show` Flag, `hide` Flag | `secret` is a flag before the string |
| `hold-key` | A | Chord req | `for` Duration req | Chords |
| `focus` / `maximize` / `restore` / `minimize` | A | WindowRef req | | Live |
| `place` | A | WindowRef req | `on` Monitor, `at` Point, `size` Size | |
| `launch` | A | String req | `args` String, `cwd` String, `env` Assignment (repeatable option → list), `as` String (target name) | |
| `close` | A | WindowRef req | `force` Flag | |
| `run` | A F | String req | `shell` Word(pwsh, powershell, cmd), `wait` Flag, `no-wait` Flag, `timeout` Duration | Live (file level allowed: implicit scene) |
| `wait` | A | Duration req | | |
| `wait until` | A | Condition req | `timeout` Duration, `poll` Duration | |

Live statements and render directives are allowed at file level too (`Ctx.File | Ctx.Action`): top-level statements
outside any scene form the implicit scene (spec 01 §3). Only header verbs are file-only.

Estimates (`Estimates.cs`, used by the planner; all return `Estimate(lo, hi)` in seconds **before** `speed`):
`Motion(d?)` = `d` or `[0.35, 0.9]`; `move` = Motion; `click` family = (target ? Motion : 0) + 0.05 + hold
(+0.25 for double-click); `press`/`release` = (target ? Motion : 0) + 0.02; `drag` = (from ? Motion : 0) +
pause-before (0.15) + Motion(d) + pause-after (0.15) + hold; `hover` = Motion + (d or 0.6); `scroll` = d or 0.3;
`keys` = n·0.03 + (n−1)·gap(0.12); `type` = chars × rate (0.04); `hold-key` = for; `focus`/`place`/`maximize`/
`restore`/`minimize`/`close` = `[0.05, 1]`; `launch` = `[0, 20]`; `run` = wait ? `[0, timeout or 60]` : 0;
`wait` = d; `wait until` = `[0, timeout or 10]` **(not scaled by speed — flag `Estimate.Unscaled`)**; everything else 0.

- [ ] **Step 1: Write the failing tests**

```csharp
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Xunit;

public class StatementBinderTests
{
    internal static (BoundStatement? s, DiagnosticBag d) B(string line, Ctx ctx = Ctx.Action)
    {
        var parsed = StageParser.Parse(line, "t.stage");
        Assert.False(parsed.HasErrors, string.Join("\n", parsed.Diagnostics.Select(x => x.Format())));
        var bag = new DiagnosticBag("t.stage");
        var bind = new BindContext(bag) { RoleNames = NameSets.Roles.Names };
        return (StatementBinder.Bind(parsed.Script.Statements[0], ctx, bind, StatementRegistry.Default), bag);
    }

    [Fact]
    public void Drag_binds_options_and_duration()
    {
        var (s, d) = B("drag to tab:\"api\".middle 0.9s pause-after 800ms");
        Assert.Empty(d);
        Assert.Equal("drag", s!.Verb);
        Assert.Equal(0.9, s.Values.Get<double>("duration"), 9);
        Assert.Equal(0.8, s.Values.Get<double>("pause-after"), 9);
        Assert.IsType<AnchoredTarget>(s.Values.Get<TargetExpr>("to"));
    }

    [Fact]
    public void Bare_number_duration_offers_a_fix()
    {
        var (_, d) = B("drag to (1, 2) 0.9");
        var diag = d.Single();
        Assert.Equal(DiagnosticCodes.DurationNeedsUnit, diag.Code);
        Assert.Equal("0.9s", diag.Fixes.Single().NewText);
    }

    [Fact]
    public void Unknown_option_suggests()
    {
        var (_, d) = B("drag to (1, 2) pause-afer 1s");
        Assert.Contains("did you mean `pause-after`", d.First().Message);
    }

    [Fact]
    public void Missing_required_option()
    {
        var (_, d) = B("move 1s");
        Assert.Equal(DiagnosticCodes.MissingArgument, d.Single().Code);
    }

    [Fact]
    public void Unknown_verb_suggests_and_context_errors()
    {
        Assert.Contains("did you mean `drag`", B("darg to (1,2)").d.Single().Message);
        Assert.Equal(DiagnosticCodes.NotAllowedHere, B("attach").d.Single().Code);          // target-body only
        Assert.Equal(DiagnosticCodes.NotAllowedHere, B("canvas 1920x1080", Ctx.Action).d.Single().Code);
    }

    [Fact]
    public void Keys_and_type()
    {
        var (k, d) = B("keys ctrl+shift+p escape gap 200ms show");
        Assert.Empty(d);
        Assert.Equal(["ctrl+shift+p", "escape"], k!.Values.Get<IReadOnlyList<KeyChord>>("chords").Select(c => c.Canonical));
        Assert.True(k.Values.Get<bool>("show"));

        var (t, d2) = B("type secret \"hunter2\" 60ms/char");
        Assert.Empty(d2);
        Assert.True(t!.Values.Get<bool>("secret"));
        Assert.Equal(0.06, t.Values.Get<Rate>("rate").SecondsPerUnit, 9);
    }

    [Fact]
    public void Forbidden_chord()
    {
        Assert.Equal(DiagnosticCodes.ForbiddenChord, B("keys ctrl+alt+delete").d.Single().Code);
    }

    [Fact]
    public void Sub_verbs()
    {
        var (w, d) = B("wait until ui:\"x\" visible timeout 5s");
        Assert.Empty(d);
        Assert.Equal("wait until", w!.Verb);
        Assert.Equal(5, w.Values.Get<double>("timeout"));
        Assert.Equal("wait", B("wait 2s").s!.Verb);
    }

    [Fact]
    public void Target_body_statements()
    {
        Assert.Empty(B("window title ~ \"^clockt\" process \"clockt.exe\"", Ctx.Target).d);
        var (p, d) = B("place on monitor 2 at (480, 213) size 1600x960", Ctx.Target);
        Assert.Empty(d);
        Assert.Equal(2, p!.Values.Get<MonitorRef>("on").Index);
        Assert.Empty(B("ready when ui:\"New Terminal\" visible timeout 20s", Ctx.Target).d);
        Assert.Empty(B("close on finish", Ctx.Target).d);
        Assert.Empty(B("env CLOCKT_HOME = \"{take}/home\"", Ctx.Target).d);
        Assert.Empty(B("launch r\"D:\\x.exe\" cwd r\"D:\\demo\"", Ctx.Target).d);
    }

    [Fact]
    public void Scroll_and_universal_options()
    {
        var (s, d) = B("scroll ui:\"List\" down 3 as \"scroll list\" note \"slow\"");
        Assert.Empty(d);
        Assert.Equal("down", s!.Values.Get<string>("direction"));
        Assert.Equal("scroll list", s.Label);
    }

    [Fact]
    public void Block_rules()
    {
        Assert.Equal(DiagnosticCodes.BlockRule, B("together").d.Single().Code);
        Assert.Equal(DiagnosticCodes.BlockRule, B("wait 1s { wait 1s }").d.Single().Code);
    }
}
```

```csharp
// RegistryTests.cs
using Stagecraft.Lang.Registry;
using Xunit;

public class RegistryTests
{
    [Fact]
    public void Full_names_are_unique_per_context()
    {
        var dupes = StatementRegistry.Default.Verbs
            .SelectMany(v => Enum.GetValues<Ctx>().Where(c => v.Contexts.HasFlag(c)).Select(c => (v.FullName, c)))
            .GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(dupes);
    }

    [Fact]
    public void Hints_know_chords_and_options()
    {
        var r = StatementRegistry.Default;
        Assert.True(r.IsChordVerb("keys"));
        Assert.True(r.IsOptionOf("caption", "style"));
        Assert.False(r.IsOptionOf("caption", "wait"));
    }

    [Fact]
    public void Every_verb_has_a_summary() =>
        Assert.All(StatementRegistry.Default.Verbs, v => Assert.False(string.IsNullOrWhiteSpace(v.Summary), v.FullName));
}
```
(`caption` comes in Task 10; until then `Hints_know_chords_and_options` uses `drag`/`pause-after` — switch the
assertion to `caption` in Task 10.)

- [ ] **Step 2: Run tests to verify they fail** — build FAIL.

- [ ] **Step 3: Implement** the registry (a fluent builder in each `Catalog.*.cs`, e.g.
`Verb("drag", StatementKind.Live, Ctx.File | Ctx.Action).Pos("duration", ValueType.Duration).Opt("from", ValueType.Target).Opt("to", ValueType.Target, required: true)… .Pointer().Est(Estimates.Drag).Summary("Press, move along a path and release")`),
`NameSets` (`Roles`, `Easings`, `Paths`, `Buttons` now; render sets in Task 10), `StatementBinder` per the algorithm,
`BoundValues`, `BoundStatement`, `Estimates` + `Estimate`/`EstimateContext` (put `Estimate` in
`Planning/Plan.cs` already: `public readonly record struct Estimate(double Lo, double Hi) { public bool Unscaled { get; init; } public static Estimate Zero; public static Estimate Exactly(double s); public static Estimate operator +(Estimate a, Estimate b); public Estimate Max(Estimate o); public Estimate Times(double k); }`;
`public sealed record EstimateContext(double Fps);`). Set `StageParser.DefaultHints = StatementRegistry.Default` via
a static constructor in `StageParser` (no cycle: `StatementRegistry` does not call the parser).

- [ ] **Step 4: Run tests to verify they pass** — PASS (re-run all Lang tests).

- [ ] **Step 5: Commit** — `Add statement registry, binder and live/structure catalog`.

---

### Task 10: Render-directive and slide catalog with name sets

**Files:**
- Create: `src/Stagecraft.Lang/Registry/Catalog.Render.cs`, `src/Stagecraft.Lang/Registry/Catalog.Slides.cs`
- Modify: `src/Stagecraft.Lang/Registry/NameSets.cs`, `src/Stagecraft.Lang/Registry/Estimates.cs`
- Test: `tests/Stagecraft.Lang.Tests/RenderCatalogTests.cs`

**Interfaces:**
- Produces: `NameSets.CursorStyles, Transitions, Effects, CaptionStyles, CalloutSides, KeycastStyles,
  KeycastPositions, HighlightStyles, RedactStyles, AnnotateStyles, Layouts, ControlTypes, Anchors, IconSets,
  ThemeTokens` (each a `NameSet`).

Name sets (exact):
- CursorStyles: `arrow-modern arrow-classic arrow-mac hand grab grabbing ibeam crosshair dot ring spotlight custom`
- Transitions: `cut fade dip-to-black dip-to-color slide-left slide-right slide-up slide-down push-left push-right
  push-up push-down zoom-in zoom-out zoom-blur whip-pan iris wipe-left wipe-right wipe-up wipe-down morph`
- Effects: `vignette film-grain motion-blur color-grade background frame auto-zoom progress-bar watermark letterbox`
- CaptionStyles `lower-third bubble tag subtitle`; CalloutSides `auto left right top bottom`; KeycastStyles
  `pill bar minimal`; KeycastPositions `bottom top cursor`; HighlightStyles `ring glow box underline`; RedactStyles
  `blur pixelate bar`; AnnotateStyles `hand-drawn clean`
- Layouts: `hero title feature split steps grid code quote stats timeline end blank`
- ControlTypes: `Button Calendar CheckBox ComboBox Custom DataGrid DataItem Document Edit Group Header HeaderItem
  Hyperlink Image List ListItem Menu MenuBar MenuItem Pane ProgressBar RadioButton ScrollBar SemanticZoom Separator
  Slider Spinner SplitButton StatusBar Tab TabItem Table Text Thumb TitleBar ToolBar ToolTip Tree TreeItem Window AppBar`
- Anchors: `center middle top bottom left right top-left top-right bottom-left bottom-right at header title`
- IconSets `lucide phosphor svg`; ThemeTokens `accent ink paper muted danger success`

Render catalog (`Kind = Render`, `Ctx.File | Ctx.Action` unless noted; durations are positionals named `duration`):

| Verb | Positionals | Options | Blocks | Default est. |
|---|---|---|---|---|
| `cursor` (style) | Word(CursorStyles) req, String (custom file) | `size` Number, `color` Color, `tilt` Bool(+`full`), `trail` Bool, `ripple` Bool, `hide-when-idle` Duration(+`off`), `hotspot` Point, `stretch` Bool, `smooth` Number, `scale-with-zoom` Bool | no | 0 |
| `cursor hide` / `cursor show` | Duration | `fade` Flag | no | 0 |
| `zoom to` (DefaultSubVerb) | Rect req, Scale(+`fit`), Duration | `ease` Easing, `hold` Flag | yes | d or 0.8 |
| `zoom out` | Duration | `ease` | yes | d or 0.6 |
| `zoom by` | Scale req, Duration | `around` Target req, `ease` | yes | d or 0.8 |
| `follow cursor` | Scale | `deadzone` Percent, `lag` Duration | no | 0 |
| `follow off` | | | no | 0 |
| `pan` | Duration | `to` Target req, `ease` | yes | d or 0.8 |
| `shake` | Dimension, Duration | | yes | d or 0.3 |
| `caption` | String req, Duration | `at` Target(+`top`,`bottom`), `style` Word(CaptionStyles), `animate` Word(typewriter, words, fade) | yes | d or 2.5 |
| `callout` | String req, Duration | `pointing` Target req, `side` Word(CalloutSides) | yes | d or 2.5 |
| `keycast` | Bool req | `style` Word(KeycastStyles), `position` Word(KeycastPositions), `show-mouse` Bool, `key-labels` Word(symbols, words) | no | 0 |
| `title-card` | String req, Duration | `subtitle` String | yes | d or 2.5 |
| `highlight` | Rect req, Duration | `style` Word(HighlightStyles), `color` Color | yes | d or 1.0 |
| `spotlight` | Rect req, Duration | `dim` Percent | yes | d or 1.5 |
| `blur` | Rect req, LifeSpan | `until` Time, `radius` Number | no | 0 |
| `redact` | Rect req, LifeSpan | `style` Word(RedactStyles), `sensitive` Flag | no | 0 |
| `magnify` | Target req, Scale, Duration | `radius` Number | yes | d or 1.5 |
| `annotate arrow` | Duration | `from` Target req, `to` Target req, `style` Word(AnnotateStyles) | yes | d or 1.0 |
| `annotate box` / `annotate circle` | Rect req, Duration | `style` | yes | d or 1.0 |
| `confetti` | Duration | `at` Target | yes | d or 1.5 |
| `transition` | Transition req | | no | 0 |
| `effect` | Word(Effects) req | (AllowRest: params) | no | 0 |
| `chapter` / `beat` | String req | | no | 0 |
| `cut` | Duration | | no | 0 |
| `speed-ramp` | Scale req, Duration | | no | 0 |
| `deck` | String req | | no | 0 |
| `slide` | Word(Layouts) req, String, Duration | `over` Flag, `transition` Transition, `position` Word(top, bottom, left, right, center), `height` Percent, `width` Percent | yes unless `over` | d or 3 |

`slide` has `Block = Optional`, `BlockContext = Ctx.Slide`. The planner treats `slide … over` as non-blocking
(Task 12 reads the `over` flag).

Slide-body catalog (`Kind = SlideElement`, `Ctx.Slide`, `AllowRest = true`, no estimates):
`kicker title subtitle body quote author code image video logo qr id label stat` (String req) ·
`bullets` (StringList req) · `icon` (Icon req) · `media chip shape text background divider` (no positionals) ·
`animate` (Word req: the element/slot name) · `group` (block Optional, Slide) · `left right` (block Required, Slide).

- [ ] **Step 1: Write the failing tests**

```csharp
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;
using Xunit;

public class RenderCatalogTests
{
    static DiagnosticBag D(string line, Ctx ctx = Ctx.Action) => StatementBinderTests.B(line, ctx).d;

    [Theory]
    [InlineData("cursor arrow-modern size 1.15 tilt on ripple on")]
    [InlineData("cursor custom \"c.svg\" hotspot (2, 2)")]
    [InlineData("cursor hide 200ms fade")]
    [InlineData("zoom to pane:\"worker\".header 1.5x 0.8s")]
    [InlineData("zoom pane:\"worker\".header 1.4x")]
    [InlineData("zoom to rect(ui:\"x\") padded 24 fit")]
    [InlineData("zoom out 0.7s")]
    [InlineData("zoom by 2x around cursor 1s")]
    [InlineData("follow cursor 1.5x deadzone 20% lag 250ms")]
    [InlineData("follow off")]
    [InlineData("caption \"drop on the middle\" 2.4s style lower-third")]
    [InlineData("caption \"x\" at top")]
    [InlineData("callout \"half lights up\" pointing pane:\"api\".bottom 2s")]
    [InlineData("keycast on show-mouse on")]
    [InlineData("highlight pane:\"worker\" 1.2s style glow")]
    [InlineData("redact rect(ui:\"Sidebar\") style pixelate scene sensitive")]
    [InlineData("blur window 2s radius 12")]
    [InlineData("annotate arrow from @a to @b 1s style hand-drawn")]
    [InlineData("annotate circle ui:\"x\"")]
    [InlineData("transition dip-to-color #000000 0.5s")]
    [InlineData("effect frame rounded 14 shadow soft padding 6%")]
    [InlineData("speed-ramp 4x 3s")]
    [InlineData("slide feature 3s over position bottom height 30%")]
    [InlineData("slide hero \"Merge tabs\" 3s")]
    [InlineData("confetti at ui:\"Done\"")]
    public void Valid_directives_bind_cleanly(string line)
    {
        var d = D(line);
        Assert.True(d.Count == 0, string.Join("\n", d.Select(x => x.Format())));
    }

    [Fact]
    public void Unknown_cursor_style_suggests()
    {
        var diag = D("cursor arrow-modrn").Single();
        Assert.Equal(DiagnosticCodes.UnknownName, diag.Code);
        Assert.Contains("did you mean `arrow-modern`", diag.Message);
    }

    [Fact]
    public void Unknown_layout_and_transition()
    {
        Assert.Contains("did you mean `feature`", D("slide featur 3s").Single().Message);
        Assert.Contains("did you mean `fade`", D("transition fdae").Single().Message);
    }

    [Theory]
    [InlineData("kicker \"clockt 0.5.27\"")]
    [InlineData("background mesh accent ink animate drift")]
    [InlineData("animate title rise 600ms stagger words 60ms")]
    [InlineData("icon lucide:\"git-merge\"")]
    [InlineData("bullets [ \"a\", \"b\" ]")]
    [InlineData("stat \"0\" label \"shells restarted\"")]
    public void Slide_elements_bind_in_slide_context(string line) => Assert.Empty(D(line, Ctx.Slide));

    [Fact]
    public void Unknown_slide_element_suggests() =>
        Assert.Contains("did you mean `bullets`", D("bulets [ \"a\" ]", Ctx.Slide).Single().Message);
}
```

- [ ] **Step 2: Run tests to verify they fail** — FAIL (verbs unknown).
- [ ] **Step 3: Implement** the two catalog files and name sets. Switch `RegistryTests.Hints_know_chords_and_options`
  to assert `caption`/`style`.
- [ ] **Step 4: Run tests to verify they pass** — PASS.
- [ ] **Step 5: Commit** — `Add render directive and slide catalogs`.

---

### Task 11: Checker — imports, expansion, markers, script binding, validation

**Files:**
- Create: `src/Stagecraft.Lang/Checking/{Expander,BoundScript,ScriptBinder,Validator,StageChecker}.cs`
- Test: `tests/Stagecraft.Lang.Tests/ExpanderTests.cs`, `tests/Stagecraft.Lang.Tests/CheckerTests.cs`

**Interfaces:**
- Consumes: parser, registry, binders, `IFileSystem`.
- Produces:
```csharp
public sealed record HeaderInfo
{
    public string? Title { get; init; }  public StringLiteral? Output { get; init; }
    public int CanvasWidth { get; init; }  public int CanvasHeight { get; init; }   // 0 = target size
    public double Fps { get; init; } = 60;  public double Speed { get; init; } = 1;
    public string? Theme { get; init; }  public string? Preset { get; init; }
    public BoundStatement? DefaultCursor { get; init; }
}
public sealed record WindowMatch(MatchString? Title, string? Process, string? ClassName);
public sealed record PlaceSpec(MonitorRef? Monitor, WindowPointTarget? At, (int W, int H)? Size);
public sealed record PartDecl(string Part, string Role, Selector Selector);
public sealed record TargetDecl(string Name, SourceSpan Span)
{
    public StringLiteral? Launch { get; init; }  public StringLiteral? Args { get; init; }  public StringLiteral? Cwd { get; init; }
    public bool Attach { get; init; }
    public IReadOnlyList<Assignment> Env { get; init; } = [];
    public WindowMatch? Window { get; init; }  public PlaceSpec? Place { get; init; }
    public Condition? Ready { get; init; }  public double ReadyTimeout { get; init; } = 20;
    public bool CloseOnFinish { get; init; } = true;
    public IReadOnlyDictionary<string, Selector> Roles { get; init; }      // role name → template (may contain ParameterName)
    public IReadOnlyList<PartDecl> Parts { get; init; } = [];
}
public enum CaptureKind { Window, Monitor, Region }
public sealed record CaptureDecl(CaptureKind Kind, string? TargetName, MonitorRef? Monitor, WindowPointTarget? RegionOrigin, (int W, int H)? RegionSize, SourceSpan Span);
public sealed record MarkerDecl(string Name, TargetExpr Target, string Path, SourceSpan Span);
public sealed class BoundScript
{
    public required string Path { get; init; }
    public required HeaderInfo Header { get; init; }
    public required IReadOnlyList<TargetDecl> Targets { get; init; }
    public CaptureDecl? Capture { get; init; }                 // explicit or defaulted to the first target's window
    public required IReadOnlyDictionary<string, MarkerDecl> Markers { get; init; }
    public required IReadOnlyList<BoundStatement> Scenes { get; init; }   // each a `scene` statement; the implicit scene is synthesized
    public IReadOnlyDictionary<string, object> Settings { get; init; }   // file-level `set`
}
public sealed record CheckResult(ParseResult Parsed, BoundScript Script, IReadOnlyList<Diagnostic> Diagnostics)
{ public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error); }
public static class StageChecker
{
    public static CheckResult Check(ParseResult parsed, IFileSystem fs, StatementRegistry? registry = null);
    public static CheckResult CheckFile(string path, IFileSystem fs);   // reads, parses, checks
}
```

Pipeline in `StageChecker.Check`:
1. **Imports** (`Expander.LoadImports`): every file-level `import "x.stage"` (path relative to the importing file's
   folder) is parsed; its file-level `define`, `let`, `marker` statements are taken (scenes and others ignored);
   recursively; a missing file or a cycle → STG0406 at the import statement. Diagnostics of imported files keep their
   path.
2. **Sidecar markers**: if `fs.FileExists(path + ".markers.stage")`, parse it and take its `marker` statements; a
   name also defined in the script → STG0407 warning (script wins).
3. **Expansion** (`Expander.Expand`), on the syntax tree, producing a new syntax tree:
   - defines are collected per block scope **before** walking it (hoisting); duplicates in the same scope → STG0408;
   - `let` adds to the current scope (lexical: file → scene → block; a define body sees only its params, file-level
     lets and its own lets — hygiene);
   - every `VarTerm` whose name is in scope is replaced by the bound term (deep, inside anchors/offsets/chains/calls/
     lists/points/selector values/attribute values); unknown → STG0402, except `{name}` inside a `role` statement;
   - every `StringTerm` gets `Substitute`: a let/param whose term is a `StringTerm` splices its parts; number/unit/
     word terms splice their text; runtime names `take`, `run-id`, `script-dir` stay; any other unknown name → STG0402;
   - `use name(args)` → look up the define (STG0403), arity (STG0404 "`merge` takes 2 arguments, got 1"), expand its
     body with params bound to the argument terms, recursively, with a stack of active defines (re-entry → STG0405
     "`a` uses itself through `b`", the use is dropped); the result replaces the `use` as a synthetic
     `sequence { … }` statement whose children record `ExpandedFrom = use span`;
   - `let`, `define`, `import` statements are removed from the output; `marker` statements are kept for step 4.
4. **Script binding** (`ScriptBinder`): first pass reads `canvas … fps` so frame durations bind with the right fps;
   then binds every statement with `StatementBinder` in its context (file statements: header verbs, `target`,
   `capture`, `scene`, markers, and live/render statements which go into the implicit scene; target bodies in
   `Ctx.Target`; scene/group bodies in `Ctx.Action`; slide bodies in `Ctx.Slide`). `RoleNames` = builtin roles ∪
   every `role` name declared in any target. Builds `HeaderInfo`, `TargetDecl`s (duplicate names STG0408), markers
   (duplicate STG0408), `CaptureDecl` (explicit, else window of the first target), `Scenes`. File-level live/render
   statements, in order, form an implicit scene named after the file name without extension, placed **before** the
   first explicit scene if any of them precede it, else after the last one (they are kept in source order relative
   to each other).
5. **Validation** (`Validator`):
   - every `MarkerTarget` names a marker (STG0401 with suggestions);
   - every anchor name is in `NameSets.Anchors` or a declared `part` name (STG0201);
   - `capture window "x"` and `in "x"` / `WindowRef` strings name a declared target (STG0409);
   - `capture monitor|region` → STG0501 warning "Capture is `monitor 2`: the privacy preflight will ask for confirmation";
   - live statements (`Kind == Live`) exist but no `target` declared → STG0503 warning;
   - in each `together`, if two or more children contain (directly or nested) a `UsesPointer` statement → STG0302 on
     the second one, related span = the first.

- [ ] **Step 1: Write the failing tests**

```csharp
// ExpanderTests.cs
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Xunit;

public class ExpanderTests
{
    internal static CheckResult C(string text, Dictionary<string, string>? files = null)
    {
        var fs = new InMemoryFileSystem(files ?? []);
        return StageChecker.Check(StageParser.Parse(text, Path.GetFullPath("demo.stage")), fs);
    }

    static IEnumerable<BoundStatement> All(CheckResult r) =>
        r.Script.Scenes.SelectMany(Flatten);
    static IEnumerable<BoundStatement> Flatten(BoundStatement s) => s.Children.SelectMany(Flatten).Prepend(s);

    [Fact]
    public void Lets_and_defines_expand_with_hoisting()
    {
        var r = C("""
            let pace = 0.8s
            let api = tab:"api"
            scene "a" {
              use merge(tab:"web", {api})
            }
            define merge(src, dst) {
              move to {src}
              drag to {dst}.middle {pace}
            }
            """);
        Assert.False(r.HasErrors, string.Join("\n", r.Diagnostics.Select(d => d.Format())));
        var drag = All(r).Single(s => s.Verb == "drag");
        Assert.Equal(0.8, drag.Values.Get<double>("duration"), 9);
        Assert.NotNull(drag.ExpandedFrom);
    }

    [Fact]
    public void String_interpolation_of_params_and_runtime_names()
    {
        var r = C("""
            define out(session, line) {
              run "clockt send {session} \"{line}\" {take}" wait
            }
            scene "a" { use out("api", "GET /health") }
            """);
        Assert.False(r.HasErrors);
        var run = All(r).Single(s => s.Verb == "run");
        Assert.Equal("clockt send api \"GET /health\" {take}", run.Values.Get<StringLiteral>("command").Display);
    }

    [Fact]
    public void Unknown_variable()
    {
        Assert.Contains(C("scene \"a\" { move to {nope} }").Diagnostics, d => d.Code == DiagnosticCodes.UnknownVariable);
        Assert.Equal(DiagnosticCodes.UnknownVariable, C("scene \"a\" { log \"{nope}\" }").Diagnostics.Single().Code);
    }

    [Fact]
    public void Define_hygiene_hides_caller_lets()
    {
        var r = C("""
            define d() { log "{inner}" }
            scene "a" {
              let inner = "x"
              use d()
            }
            """);
        Assert.Equal(DiagnosticCodes.UnknownVariable, r.Diagnostics.Single().Code);
    }

    [Fact]
    public void Arity_unknown_and_recursion()
    {
        Assert.Equal(DiagnosticCodes.WrongArgumentCount, C("define d(a) { wait 1s }\nscene \"s\" { use d() }").Diagnostics.Single().Code);
        Assert.Equal(DiagnosticCodes.UnknownDefine, C("scene \"s\" { use nope() }").Diagnostics.Single().Code);
        var rec = C("define a() { use b() }\ndefine b() { use a() }\nscene \"s\" { use a() }");
        Assert.Equal(DiagnosticCodes.RecursiveDefine, rec.Diagnostics.Single().Code);
    }

    [Fact]
    public void Imports_bring_defines_lets_markers_not_scenes_and_detect_cycles()
    {
        var common = Path.GetFullPath("common.stage");
        var r = C("import \"common.stage\"\nscene \"s\" { use hi()\n move to @m }", new()
        {
            [common] = "define hi() { log \"hi\" }\nmarker @m = (1, 2)\nscene \"ignored\" { wait 1s }",
        });
        Assert.False(r.HasErrors, string.Join("\n", r.Diagnostics.Select(d => d.Format())));
        Assert.Single(r.Script.Scenes);

        var a = Path.GetFullPath("a.stage"); var b = Path.GetFullPath("b.stage");
        var cyc = C("import \"a.stage\"", new() { [a] = "import \"b.stage\"", [b] = "import \"a.stage\"" });
        Assert.Contains(cyc.Diagnostics, d => d.Code == DiagnosticCodes.ImportProblem);
        Assert.Contains(C("import \"missing.stage\"").Diagnostics, d => d.Code == DiagnosticCodes.ImportProblem);
    }

    [Fact]
    public void Sidecar_markers_merge_with_script_winning()
    {
        var sidecar = Path.GetFullPath("demo.stage.markers.stage");
        var r = C("target \"t\" { attach }\nmarker @a = (1, 1)\nscene \"s\" { move to @a\n move to @b }", new()
        {
            [sidecar] = "marker @a = (9, 9)\nmarker @b = (2, 2)",
        });
        Assert.Equal(DiagnosticCodes.MarkerConflict, r.Diagnostics.Single().Code);
        Assert.Equal(new WindowPointTarget(new Coord(1, CoordUnit.Px), new Coord(1, CoordUnit.Px)), r.Script.Markers["a"].Target);
    }
}
```

```csharp
// CheckerTests.cs
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;
using Xunit;

public class CheckerTests
{
    static IReadOnlyList<Diagnostic> D(string text) => ExpanderTests.C(text).Diagnostics;

    [Fact]
    public void Example_script_checks_clean()
    {
        var path = RepoPaths.Example("clockt-merge-and-drag.stage");
        var r = StageChecker.CheckFile(path, new PhysicalFileSystem());
        Assert.True(r.Diagnostics.Count == 0, string.Join("\n", r.Diagnostics.Select(d => d.Format())));
        Assert.Equal(["clockt-merge-and-drag", "setup", "Intro", "Merge tabs by dragging", "Drag panes into place",
                      "Back to its own tab", "Or use the menu", "End"],
                     r.Script.Scenes.Select(s => s.Values.Get<Stagecraft.Lang.Syntax.StringLiteral>("name").Display));
        var t = r.Script.Targets.Single();
        Assert.Equal("clockt", t.Name);
        Assert.Equal(["pane", "tab"], t.Roles.Keys.Order());
        Assert.Equal(Stagecraft.Lang.Checking.CaptureKind.Window, r.Script.Capture!.Kind);
        Assert.Equal(60, r.Script.Header.Fps);
    }

    [Fact]
    public void Undefined_marker_suggests() =>
        Assert.Contains("did you mean `@dropZone`", D("target \"a\" { attach }\nmarker @dropZone = (1, 1)\nmove to @dropZon").Single().Message);

    [Fact]
    public void Monitor_capture_warns() =>
        Assert.Equal(DiagnosticCodes.PrivacyPreflight, D("target \"a\" { attach }\ncapture monitor 2").Single().Code);

    [Fact]
    public void Live_actions_without_target_warn() =>
        Assert.Equal(DiagnosticCodes.NoTarget, D("move to (1, 1)").Single().Code);

    [Fact]
    public void Two_pointer_actions_in_together()
    {
        var d = D("target \"a\" { attach }\ntogether {\n  move to (1, 1)\n  sequence { wait 1s\n click (2, 2) }\n}").Single();
        Assert.Equal(DiagnosticCodes.ConcurrentPointer, d.Code);
        Assert.Single(d.Related);
    }

    [Fact]
    public void Keyboard_and_pointer_together_is_fine() =>
        Assert.Empty(D("target \"a\" { attach }\ntogether {\n  hold-key shift for 1s\n  drag to (5, 5)\n}"));

    [Fact]
    public void Unknown_capture_target_and_part_anchor()
    {
        Assert.Equal(DiagnosticCodes.UnknownTarget, D("target \"a\" { attach }\ncapture window \"b\"").Single().Code);
        Assert.Equal(DiagnosticCodes.UnknownName, D("target \"a\" { attach }\nmove to ui:\"x\".footer").Single().Code);
        Assert.Empty(D("target \"a\" {\n attach\n part footer of pane = ui[id=\"f\"]\n}\nmove to pane:\"x\".footer"));
    }

    [Fact]
    public void Frames_use_canvas_fps() =>
        Assert.Equal(0.5, ExpanderTests.C("canvas 1920x1080 fps 30\ntarget \"a\" { attach }\nwait 15f")
            .Script.Scenes.Single().Children.Single().Values.Get<double>("duration"), 9);

    [Fact]
    public void Header_in_scene_is_not_allowed() =>
        Assert.Equal(DiagnosticCodes.NotAllowedHere, D("scene \"s\" { canvas 1920x1080 }").Single().Code);
}
```
(`DiagnosticCodes` names: `UnknownVariable` STG0402, `WrongArgumentCount` STG0404, `UnknownDefine` STG0403,
`RecursiveDefine` STG0405, `ImportProblem` STG0406, `MarkerConflict` STG0407, `PrivacyPreflight` STG0501,
`NoTarget` STG0503, `ConcurrentPointer` STG0302, `UnknownTarget` STG0409, `UnknownName` STG0201,
`NotAllowedHere` STG0207, `MarkerUndefined` STG0401.) Scene statements bind their name positional as `name`;
`run`'s positional is `command`.

- [ ] **Step 2: Run tests to verify they fail** — build FAIL.
- [ ] **Step 3: Implement** the pipeline. Term substitution is a recursive `Term Rewrite(Term t, Func<VarTerm, Term?>)`
  over every term kind; statement rewriting rebuilds `StatementSyntax` with new terms and blocks.
- [ ] **Step 4: Run tests to verify they pass** — PASS. If the example fails, fix the catalog/binder, never the example
  (the example is the acceptance test; only change it if it contradicts spec 01, and say so in the commit).
- [ ] **Step 5: Commit** — `Add checker: imports, expansion, markers and validation`.

---

### Task 12: Planner — timed plan with estimates, speed and pins

**Files:**
- Create: `src/Stagecraft.Lang/Planning/Planner.cs`; complete `src/Stagecraft.Lang/Planning/Plan.cs`
- Test: `tests/Stagecraft.Lang.Tests/PlannerTests.cs`

**Interfaces:**
- Consumes: `CheckResult`, `BoundStatement`, `VerbSpec.Estimate`, `VerbSpec.Blocks`.
- Produces:
```csharp
public enum PlanNodeKind { Root, Scene, Sequence, Together, Repeat, Action }
public sealed class PlanNode
{
    public required string Id { get; init; }                // "root", then "s1", "s2", … depth-first in source order
    public required PlanNodeKind Kind { get; init; }
    public BoundStatement? Statement { get; init; }
    public required Estimate Start { get; init; }  public required Estimate End { get; init; }
    public Estimate Own { get; init; }                       // the statement's own duration (also for non-blocking)
    public bool Async { get; init; }                         // explicit async, slide over, or non-blocking directive
    public int Repeat { get; init; } = 1;
    public bool Hidden { get; init; }                        // scene "…" hidden
    public IReadOnlyList<PlanNode> Children { get; init; } = [];
}
public sealed class Plan
{
    public required BoundScript Script { get; init; }  public required PlanNode Root { get; init; }
    public required IReadOnlyList<Diagnostic> Diagnostics { get; init; }
    public Estimate Duration => Root.End;
    public IEnumerable<PlanNode> Walk();   // depth-first pre-order
}
public static class Planner { public static Plan Build(CheckResult checkedScript); }
```

Rules:
- Root = scenes in sequence. Scene / sequence / define-expansion (`sequence`) children run in sequence; `together`
  children start together and the block ends at the max of child ends (component-wise lo/hi); `repeat n` = body as a
  sequence, `End = Start + n × body`.
- Leaf: `Own = spec.Estimate(...)`, multiplied by `Header.Speed` reciprocal (`speed 2.0` halves durations:
  `Own.Times(1 / speed)`) unless `Own.Unscaled`.
- `Async` when the statement is `async`, a `slide` with `over`, or `spec.Blocks == false`: the node starts at the
  cursor and does not advance it.
- Pins: `at 4s` → pin = scene start (lo/hi) + 4; `at take 12s` → pin = 12. `Start = (max(cursor.Lo, pinLo), max(cursor.Hi, pinHi))`.
  If `cursor.Lo > pin` (definitely late) → STG0301 warning
  "`at 4s` starts before the previous statement is estimated to end (~4.6 s)" (value = cursor.Lo, one decimal).
  Pins are not scaled by speed.
- Ids are assigned in source order before timing; they are stable for an unchanged script.

- [ ] **Step 1: Write the failing tests**

```csharp
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Planning;
using Xunit;

public class PlannerTests
{
    static Plan Pl(string body, string header = "") =>
        Planner.Build(ExpanderTests.C(header + "target \"a\" { attach }\n" + body));

    static PlanNode Leaf(Plan p, string verb) => p.Walk().First(n => n.Statement?.Verb == verb && n.Kind == PlanNodeKind.Action);

    [Fact]
    public void Sequence_adds_and_together_takes_the_max()
    {
        var p = Pl("scene \"s\" {\n wait 1s\n together {\n  wait 2s\n  wait 500ms\n }\n wait 1s\n}");
        Assert.Equal(new Estimate(4, 4), p.Duration);
    }

    [Fact]
    public void Auto_motion_has_a_range_and_wait_until_is_unscaled()
    {
        var p = Pl("scene \"s\" {\n move to (1, 1)\n wait until ui:\"x\" visible timeout 4s\n}", "speed 2.0\n");
        Assert.Equal(0.175, Leaf(p, "move").Own.Lo, 9);
        Assert.Equal(0.45, Leaf(p, "move").Own.Hi, 9);
        Assert.Equal(new Estimate(0, 4) { Unscaled = true }, Leaf(p, "wait until").Own);
    }

    [Fact]
    public void Async_and_non_blocking_directives_do_not_advance()
    {
        var p = Pl("scene \"s\" {\n caption \"x\" 2s async\n redact window scene\n slide feature 3s over\n wait 1s\n}");
        Assert.Equal(new Estimate(1, 1), p.Duration);
        Assert.Equal(new Estimate(2, 2), Leaf(p, "caption").Own);
    }

    [Fact]
    public void Blocking_caption_occupies_its_duration() =>
        Assert.Equal(new Estimate(3.5, 3.5), Pl("scene \"s\" {\n caption \"x\"\n wait 1s\n}").Duration);

    [Fact]
    public void Pins_wait_and_warn_when_late()
    {
        var p = Pl("scene \"s\" {\n wait 1s\n at 4s wait 1s\n}");
        Assert.Equal(new Estimate(5, 5), p.Duration);
        Assert.Empty(p.Diagnostics);

        var late = Pl("scene \"s\" {\n wait 4.6s\n at 4s wait 1s\n}");
        var d = late.Diagnostics.Single();
        Assert.Equal(DiagnosticCodes.LatePin, d.Code);
        Assert.Contains("~4.6 s", d.Message);
    }

    [Fact]
    public void Repeat_multiplies_and_ids_are_stable()
    {
        var p = Pl("scene \"s\" {\n repeat 3 {\n  wait 1s\n }\n}");
        Assert.Equal(new Estimate(3, 3), p.Duration);
        Assert.Equal(["root", "s1", "s2", "s3"], p.Walk().Select(n => n.Id));
    }

    [Fact]
    public void Example_plan_is_reasonable()
    {
        var r = Stagecraft.Lang.Checking.StageChecker.CheckFile(RepoPaths.Example("clockt-merge-and-drag.stage"), new Stagecraft.Lang.Text.PhysicalFileSystem());
        var p = Planner.Build(r);
        Assert.Empty(p.Diagnostics);
        Assert.InRange(p.Duration.Lo, 20, 60);
        Assert.True(p.Walk().Single(n => n.Kind == PlanNodeKind.Scene && n.Hidden).Statement is not null);
    }
}
```
(`DiagnosticCodes.LatePin` = STG0301.)

- [ ] **Step 2: Run tests to verify they fail** — build FAIL.
- [ ] **Step 3: Implement** `Planner` as a recursive `Layout(BoundStatement s, Estimate cursor, Estimate sceneStart) → PlanNode`.
- [ ] **Step 4: Run tests to verify they pass** — PASS.
- [ ] **Step 5: Commit** — `Add planner with duration estimates, speed and pins`.

---

### Task 13: CLI — `check`, `fmt`, `plan`

**Files:**
- Create: `src/Stagecraft.Cli/Commands/{CheckCommand,FmtCommand,PlanCommand}.cs`, `src/Stagecraft.Cli/Output/DiagnosticPrinter.cs`
- Modify: `src/Stagecraft.Cli/CliApp.cs` (signature gains `IFileSystem fs` and a `IFileWriter` for `fmt`),
  `src/Stagecraft.Cli/HelpText.cs`, `src/Stagecraft.Cli/Program.cs`, `tests/Stagecraft.Cli.Tests/CliAppTests.cs`
- Test: `tests/Stagecraft.Cli.Tests/CheckCommandTests.cs`, `FmtCommandTests.cs`, `PlanCommandTests.cs`

**Interfaces:**
- Consumes: `StageParser`, `StageChecker`, `StageFormatter`, `Planner`, `SourceText`.
- Produces: `CliApp.Run(string[] args, TextWriter stdout, TextWriter stderr, IScriptFiles files) → int` where
```csharp
public interface IScriptFiles : IFileSystem { void WriteAllText(string path, string text, bool bom); }
public sealed class PhysicalScriptFiles : IScriptFiles { … }      // UTF-8, BOM when asked
public sealed class MemoryScriptFiles : IScriptFiles { public Dictionary<string, string> Files { get; } … }  // tests
```

Behaviour:
- `stagecraft check <script> [--json]`: parse + check; human output = one `Diagnostic.Format()` line per diagnostic,
  plus `  fix: replace `0.9` with `0.9s`` lines for fixes, then a summary `2 errors, 1 warning` (or
  `ok — no problems found`). `--json` writes
  `{"file":…,"diagnostics":[{"code","severity","message","line","column","endLine","endColumn","fixes":[{"line","column","endLine","endColumn","text"}]}],"errors":n,"warnings":n}`.
  Exit 1 if any error, else 0. Missing file → stderr `stagecraft: file not found: x.stage`, exit 1.
- `stagecraft fmt <script> [--check]`: parse; with syntax errors print them and exit 1 without writing. Else format;
  unchanged → `already formatted`, exit 0; `--check` and changed → `would reformat x.stage`, exit 1; otherwise write
  (keeping the BOM if the file had one) and print `formatted x.stage`.
- `stagecraft plan <script> [--json]`: check; errors → print diagnostics, exit 1. Else print
  `title` line, then one line per node with indentation by depth:
  `  0.00–0.60s  s3  move to tab:"web"` — the time column shows `Start.Lo` and `End.Hi` with two decimals, ranges
  with `~` when lo ≠ hi (`~1.20–2.10s`); scenes print as `scene "Intro"` (and `(hidden)`); the statement text is the
  formatted single-line form of its syntax (`TermPrinter`, without the block). Ends with `total: 31.4–58.0 s`.
  `--json` prints `{"title","duration":{"lo","hi"},"nodes":[{"id","kind","verb","label","line","start":{"lo","hi"},"end":{…},"async","hidden","depth"}]}`.
- `<cmd> --help`/`-h` print command help; help text lists exactly `check`, `fmt`, `plan` (the implemented commands).

- [ ] **Step 1: Write the failing tests**

```csharp
// CheckCommandTests.cs
using Stagecraft.Cli;
using Xunit;

public class CheckCommandTests
{
    internal static (int code, string stdout, string stderr) Run(MemoryScriptFiles fs, params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        return (CliApp.Run(args, o, e, fs), o.ToString(), e.ToString());
    }

    static MemoryScriptFiles Files(string text) => new() { Files = { [Path.GetFullPath("demo.stage")] = text } };

    [Fact]
    public void Clean_script_exits_zero()
    {
        var (code, stdout, _) = Run(Files("target \"a\" { attach }\nwait 1s\n"), "check", "demo.stage");
        Assert.Equal(0, code);
        Assert.Contains("ok", stdout);
    }

    [Fact]
    public void Errors_exit_one_with_position_code_and_fix()
    {
        var (code, stdout, _) = Run(Files("target \"a\" { attach }\ndrag to (1, 2) 0.9\n"), "check", "demo.stage");
        Assert.Equal(1, code);
        Assert.Contains("demo.stage:2:16  error STG0101", stdout);
        Assert.Contains("fix: replace `0.9` with `0.9s`", stdout);
        Assert.Contains("1 error", stdout);
    }

    [Fact]
    public void Json_output()
    {
        var (code, stdout, _) = Run(Files("cursor arrow-modrn\n"), "check", "demo.stage", "--json");
        Assert.Equal(1, code);
        using var doc = System.Text.Json.JsonDocument.Parse(stdout);
        Assert.Equal("STG0201", doc.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString());
    }

    [Fact]
    public void Missing_file()
    {
        var (code, _, stderr) = Run(new MemoryScriptFiles(), "check", "nope.stage");
        Assert.Equal(1, code);
        Assert.Contains("file not found", stderr);
    }
}
```

```csharp
// FmtCommandTests.cs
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
        var fs = new MemoryScriptFiles { Files = { [P] = "\uFEFFwait  1s" } };
        CheckCommandTests.Run(fs, "fmt", "demo.stage");
        Assert.Equal("\uFEFFwait 1s\n", fs.Files[P]);
    }
}
```
(`MemoryScriptFiles.WriteAllText` stores `"\uFEFF" + text` when `bom` is true; `ReadAllText` returns the stored
string as-is; `SourceText` strips the BOM.)

```csharp
// PlanCommandTests.cs
using Stagecraft.Cli;
using Xunit;

public class PlanCommandTests
{
    [Fact]
    public void Prints_a_timed_tree()
    {
        var fs = new MemoryScriptFiles { Files = { [Path.GetFullPath("demo.stage")] =
            "title \"Demo\"\ntarget \"a\" { attach }\nscene \"Intro\" {\n  wait 1s\n  move to (1, 1) 0.5s\n}\n" } };
        var (code, stdout, _) = CheckCommandTests.Run(fs, "plan", "demo.stage");
        Assert.Equal(0, code);
        Assert.Contains("scene \"Intro\"", stdout);
        Assert.Contains("1.00–1.50s  s3  move to (1, 1) 0.5s", stdout);
        Assert.Contains("total: 1.5 s", stdout);
    }

    [Fact]
    public void Example_plans_via_json()
    {
        var path = RepoPathsCli.Example("clockt-merge-and-drag.stage");
        var o = new StringWriter();
        var code = CliApp.Run(["plan", path, "--json"], o, new StringWriter(), new PhysicalScriptFiles());
        Assert.Equal(0, code);
        using var doc = System.Text.Json.JsonDocument.Parse(o.ToString());
        Assert.True(doc.RootElement.GetProperty("nodes").GetArrayLength() > 40);
    }
}
```
(`RepoPathsCli` = the same repo-root walker as `RepoPaths`, in the Cli test project. Update `CliAppTests` to the
new `Run` signature with `new MemoryScriptFiles()` and assert the help lists `check`, `fmt`, `plan`.)

- [ ] **Step 2: Run tests to verify they fail** — build FAIL.
- [ ] **Step 3: Implement** the three commands and the printer; JSON with `Utf8JsonWriter` (indented).
- [ ] **Step 4: Run tests to verify they pass** — `dotnet test --nologo` → PASS. Then run the real exe:
  `dotnet run --project src/Stagecraft.Cli -- check docs/examples/clockt-merge-and-drag.stage` → `ok — no problems found`;
  `… plan docs/examples/clockt-merge-and-drag.stage` → inspect the tree by eye (scenes in order, plausible times).
- [ ] **Step 5: Commit** — `Add check, fmt and plan commands`.

---

### Task 14: Language reference and TextMate grammar

**Files:**
- Create: `src/Stagecraft.Lang/Docs/LanguageReferenceWriter.cs`, `docs/language-reference.md` (generated),
  `syntaxes/stage.tmLanguage.json`
- Test: `tests/Stagecraft.Lang.Tests/DocsTests.cs`
- Modify: `README.md` (link the reference), `CLAUDE.md` ("Where the project stands")

**Interfaces:**
- Produces: `public static class LanguageReferenceWriter { public static string Write(StatementRegistry registry); }`

The generated reference contains: a header saying it is generated (do not edit by hand; regenerate with
`$env:STAGECRAFT_UPDATE_DOCS=1; dotnet test --filter DocsTests`), the lexical decisions of this plan (comments vs
`#`, `{name}`, string forms), one section per context (File/header, Target body, Actions — live, Actions — render,
Slides), a table per section: `Statement | Arguments | Options | Summary` (arguments like `<target>`, `[<duration>]`,
`up|down|left|right`; options like `ease <easing>`, `hidden`), the name sets, the key names, and the diagnostics table
from `DiagnosticCodes.All`.

The TextMate grammar (`scopeName: source.stage`, `fileTypes: ["stage"]`) has patterns for: comments (`#` + space,
`//`, `/* */`), triple/raw/normal strings with `{name}` interpolation and escapes, durations/scales/percent/
dimensions/sizes/numbers, colours `#hex`, markers `@name`, selectors `kind:` and `ui[`, block keywords (`scene
together sequence repeat define use import let at async`), and a `keyword.other.verb.stage` match listing every verb
name from the registry.

- [ ] **Step 1: Write the failing tests**

```csharp
using System.Text.Json;
using Stagecraft.Lang.Docs;
using Stagecraft.Lang.Registry;
using Xunit;

public class DocsTests
{
    [Fact]
    public void Language_reference_is_up_to_date()
    {
        var path = Path.Combine(RepoPaths.Root, "docs", "language-reference.md");
        var expected = LanguageReferenceWriter.Write(StatementRegistry.Default).ReplaceLineEndings("\n");
        if (Environment.GetEnvironmentVariable("STAGECRAFT_UPDATE_DOCS") == "1") File.WriteAllText(path, expected);
        Assert.Equal(expected, File.ReadAllText(path).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Reference_documents_every_verb_and_code()
    {
        var text = LanguageReferenceWriter.Write(StatementRegistry.Default);
        Assert.All(StatementRegistry.Default.Verbs, v => Assert.Contains($"`{v.FullName}`", text));
        Assert.All(Stagecraft.Lang.Diagnostics.DiagnosticCodes.All, c => Assert.Contains(c.Code, text));
    }

    [Fact]
    public void Grammar_is_valid_json_and_lists_every_verb()
    {
        var path = Path.Combine(RepoPaths.Root, "syntaxes", "stage.tmLanguage.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal("source.stage", doc.RootElement.GetProperty("scopeName").GetString());
        var raw = File.ReadAllText(path);
        foreach (var name in StatementRegistry.Default.Verbs.Select(v => v.Name).Distinct())
            Assert.Contains(System.Text.RegularExpressions.Regex.Escape(name).Replace("\\", "\\\\"), raw);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail** — FAIL (writer and files missing).
- [ ] **Step 3: Implement** the writer; generate the file with `STAGECRAFT_UPDATE_DOCS=1`; hand-write the grammar.
- [ ] **Step 4: Run tests to verify they pass** — `dotnet test --nologo` → all PASS. Run `./build.ps1` → green,
  `dist/win-x64` contains `stagecraft.exe`, `language-reference.md`, `syntaxes/stage.tmLanguage.json`.
- [ ] **Step 5: Commit** — `Add generated language reference and TextMate grammar`; then update `CLAUDE.md` "Where the
  project stands" (plan 1a done, next: write plan 1b) and README, commit `Update project status after plan 1a`.

---

## Self-review notes

- Spec 01 coverage: lexical §2 → Tasks 3–4; file structure/imports/let/define/markers §3 → Tasks 5, 11; time model
  §4 → Task 12; targets §5 → Task 8 (+ resolution timing/failure is runtime: plan 1c); statements §6–8 → Tasks 9–10;
  option conventions §9 → Task 9 (universal `as`/`note`, booleans); diagnostics §10 → Tasks 2, 9, 11; formatting and
  TextMate §11 → Tasks 7, 14; EBNF §12 → Tasks 5–6; API §13 → Tasks 5, 7, 11, 12.
- Spec 02 coverage in this plan: §2 CLI exit codes, `check`/`fmt`/`plan`, `--json`, `--version`/`--help` (Tasks 1,
  13); §11 slice 1 release tooling (Task 1). All other spec 02 sections are plans 1b–1e.
- Deliberately deferred: `{take}`/`{run-id}`/`{script-dir}` values (runner), selector resolution and suggestions from
  the live UIA tree (plan 1c), runtime `STG2xxx` codes (plans 1b–1d).
