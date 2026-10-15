namespace Stagecraft.Lang.Diagnostics;

/// <summary>Every stable diagnostic code of the language (documented in docs/language-reference.md).</summary>
public static class DiagnosticCodes
{
    public const string UnexpectedToken = "STG0001";
    public const string UnterminatedString = "STG0002";
    public const string UnterminatedComment = "STG0003";
    public const string UnexpectedCharacter = "STG0004";
    public const string MissingClose = "STG0005";
    public const string InvalidEscape = "STG0006";
    public const string DurationNeedsUnit = "STG0101";
    public const string UnknownUnit = "STG0102";
    public const string WrongType = "STG0103";
    public const string OutOfRange = "STG0104";
    public const string UnknownName = "STG0201";
    public const string UnknownStatement = "STG0202";
    public const string UnknownOption = "STG0203";
    public const string MissingArgument = "STG0204";
    public const string DuplicateOption = "STG0205";
    public const string UnexpectedArgument = "STG0206";
    public const string NotAllowedHere = "STG0207";
    public const string BlockRule = "STG0208";
    public const string LatePin = "STG0301";
    public const string ConcurrentPointer = "STG0302";
    public const string MarkerUndefined = "STG0401";
    public const string UnknownVariable = "STG0402";
    public const string UnknownDefine = "STG0403";
    public const string WrongArgumentCount = "STG0404";
    public const string RecursiveDefine = "STG0405";
    public const string ImportProblem = "STG0406";
    public const string MarkerConflict = "STG0407";
    public const string DuplicateDefinition = "STG0408";
    public const string UnknownTarget = "STG0409";
    public const string PrivacyPreflight = "STG0501";
    public const string ScreenCoordinates = "STG0502";
    public const string NoTarget = "STG0503";
    public const string ForbiddenChord = "STG0601";
    public const string UnknownKey = "STG0602";
    public const string InvalidRegex = "STG0701";
    public const string WindowResized = "STG0702";

    public static IReadOnlyList<(string Code, Severity Severity, string Title)> All { get; } =
    [
        (UnexpectedToken, Severity.Error, "Unexpected token; expected something else"),
        (UnterminatedString, Severity.Error, "Unterminated string"),
        (UnterminatedComment, Severity.Error, "Unterminated block comment"),
        (UnexpectedCharacter, Severity.Error, "Unexpected character"),
        (MissingClose, Severity.Error, "Missing closing `}`, `)` or `]`"),
        (InvalidEscape, Severity.Error, "Invalid escape sequence"),
        (DurationNeedsUnit, Severity.Error, "Duration needs a unit"),
        (UnknownUnit, Severity.Error, "Unknown unit suffix"),
        (WrongType, Severity.Error, "Value has the wrong type"),
        (OutOfRange, Severity.Error, "Value out of range"),
        (UnknownName, Severity.Error, "Unknown name (cursor, easing, transition, layout, role, …)"),
        (UnknownStatement, Severity.Error, "Unknown statement"),
        (UnknownOption, Severity.Error, "Unknown option"),
        (MissingArgument, Severity.Error, "Missing required argument"),
        (DuplicateOption, Severity.Error, "Option given twice"),
        (UnexpectedArgument, Severity.Error, "Unexpected argument"),
        (NotAllowedHere, Severity.Error, "Statement not allowed here"),
        (BlockRule, Severity.Error, "Block required or not allowed"),
        (LatePin, Severity.Warning, "Pinned statement starts before the previous one ends"),
        (ConcurrentPointer, Severity.Error, "Two pointer actions run at the same time"),
        (MarkerUndefined, Severity.Error, "Marker is not defined"),
        (UnknownVariable, Severity.Error, "Unknown variable"),
        (UnknownDefine, Severity.Error, "Unknown define"),
        (WrongArgumentCount, Severity.Error, "Wrong number of arguments"),
        (RecursiveDefine, Severity.Error, "Recursive define"),
        (ImportProblem, Severity.Error, "Import not found or cyclic"),
        (MarkerConflict, Severity.Warning, "Marker defined in both script and sidecar"),
        (DuplicateDefinition, Severity.Error, "Duplicate definition"),
        (UnknownTarget, Severity.Error, "Unknown target"),
        (PrivacyPreflight, Severity.Warning, "Monitor/region capture needs privacy confirmation"),
        (ScreenCoordinates, Severity.Warning, "Absolute screen coordinates are fragile"),
        (NoTarget, Severity.Warning, "Live actions but no target declared"),
        (ForbiddenChord, Severity.Error, "Key chord cannot be injected"),
        (UnknownKey, Severity.Error, "Unknown key name"),
        (InvalidRegex, Severity.Error, "Invalid regular expression"),
        (WindowResized, Severity.Warning, "Window resized during a take (runtime)"),
    ];
}
