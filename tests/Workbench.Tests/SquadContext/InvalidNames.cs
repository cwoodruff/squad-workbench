using System.Text.Json;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// Agent and model names that fail SEC-11 (<c>^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$</c>): spaces, a
/// leading <c>-</c>, flags (T-R6), control characters, path separators, non-ASCII letters, markup
/// and 65 characters (security checklist, SEC-11).
/// </summary>
internal static class InvalidNames
{
    public static readonly string[] Names =
    [
        "",
        " ",
        "has space",
        "-leading-dash",
        "--allow-all",
        "x --yolo",
        ".hidden",
        "_underscore-first",
        "tab\tname",
        "line\nfeed",
        "trailing-newline\n",
        "carriage\rreturn",
        "nul\0byte",
        "escape\u001b[31mred",
        "bell\u0007",
        "a/b",
        "a\\b",
        "../up",
        "C:agent",
        "accent-é",
        "ｆｕｌｌ",
        "<b>markup</b>",
        "semi;colon",
        "dollar$HOME",
        new string('a', 65),
    ];

    /// <summary>The names as CLR strings.</summary>
    public static TheoryData<string> Clr => [.. Names];

    /// <summary>
    /// The names as JSON values for <c>.squad-workbench.json</c>, plus values that are not
    /// strings at all.
    /// </summary>
    public static TheoryData<string> Json =>
    [
        .. Names.Select(name => JsonSerializer.Serialize(name)),
        "42",
        "true",
        """["squad"]""",
        """{ "name": "squad" }""",
    ];
}
