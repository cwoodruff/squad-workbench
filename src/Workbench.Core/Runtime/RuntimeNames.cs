namespace Workbench.Core.Runtime;

/// <summary>
/// The SEC-11 rule for agent and model names: <c>^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$</c>, applied
/// before a name is used as an argument or shown (spec 2.7). WB-023 validates names from the user
/// and from a repository with it, and <see cref="SessionStartRequest"/> refuses any other name, so
/// a name that fails it never reaches a runtime adapter.
/// </summary>
/// <remarks>
/// Checked character by character rather than with a regular expression: in .NET <c>$</c> also
/// matches before a final line feed, and <c>[A-Za-z0-9]</c> must stay ASCII.
/// </remarks>
internal static class RuntimeNames
{
    /// <summary>The longest valid name, in characters.</summary>
    public const int MaxLength = 64;

    /// <summary>The pattern, as the specification states it. For messages and documentation only.</summary>
    public const string Pattern = "^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$";

    /// <summary>Whether <paramref name="name"/> matches the SEC-11 pattern exactly.</summary>
    public static bool IsValid(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxLength || !IsAsciiLetterOrDigit(name[0]))
        {
            return false;
        }

        foreach (var c in name.AsSpan(1))
        {
            if (!IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns <paramref name="name"/> when it is null or valid, and throws otherwise. The
    /// exception message never contains the name, which may hold control characters.
    /// </summary>
    /// <exception cref="ArgumentException">The name is not null and fails the SEC-11 pattern.</exception>
    public static string? EnsureValidOrNull(string? name, string parameterName) =>
        name is null || IsValid(name)
            ? name
            : throw new ArgumentException($"The name does not match {Pattern} (SEC-11).", parameterName);

    private static bool IsAsciiLetterOrDigit(char c) => char.IsAsciiLetterOrDigit(c);
}
