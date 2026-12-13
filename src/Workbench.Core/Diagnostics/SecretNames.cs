namespace Workbench.Core.Diagnostics;

/// <summary>
/// Decides whether a variable, argument, option or property name looks like it holds a token,
/// secret, password or key (NFR-10). WB-021 masks the values of such names in the log; SEC-12
/// (WB-049) reuses the same matcher to strip such variables from the health probe's environment.
/// </summary>
/// <remarks>
/// The name is split into segments at non-alphanumeric characters and at lower-to-upper case
/// changes, so <c>GITHUB_TOKEN</c>, <c>githubToken</c>, <c>--api-key</c> and <c>x.ApiKey</c> all
/// match. The rule errs towards masking: a false positive costs a masked value in a log line, a
/// false negative leaks a secret.
/// </remarks>
internal static class SecretNames
{
    /// <summary>Segments that mark a secret when they appear anywhere inside one segment.</summary>
    private static readonly string[] Fragments =
    [
        "token", "secret", "passw", "passphrase", "credential", "apikey", "privatekey",
        "accesskey", "secretkey", "signingkey", "clientkey", "connectionstring", "sessionkey",
    ];

    /// <summary>Segments that mark a secret only as a whole segment (they are too short to search for).</summary>
    private static readonly HashSet<string> WholeSegments = new(StringComparer.Ordinal)
    {
        "key", "keys", "pwd", "pat", "pass", "auth", "authorization", "cookie", "cookies", "bearer", "jwt", "otp", "pin",
    };

    /// <summary>True when <paramref name="name"/> looks like the name of a token, secret, password or key.</summary>
    public static bool IsSecretName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        foreach (var segment in Segments(name))
        {
            if (WholeSegments.Contains(segment))
            {
                return true;
            }

            foreach (var fragment in Fragments)
            {
                if (segment.Contains(fragment, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        // Joined forms such as "githubtoken" or "API_KEY" split differently; also test the whole name.
        var joined = new string([.. name.Where(char.IsLetterOrDigit)]).ToLowerInvariant();
        foreach (var fragment in Fragments)
        {
            if (joined.Contains(fragment, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Lower-case segments of <paramref name="name"/>, split at separators and case changes.</summary>
    internal static IEnumerable<string> Segments(string name)
    {
        var start = -1;
        for (var i = 0; i <= name.Length; i++)
        {
            var atEnd = i == name.Length;
            var c = atEnd ? '\0' : name[i];
            var isPart = !atEnd && char.IsLetterOrDigit(c);
            var caseBreak = isPart && start >= 0 && char.IsUpper(c) && char.IsLower(name[i - 1]);

            if (start >= 0 && (!isPart || caseBreak))
            {
                yield return name[start..i].ToLowerInvariant();
                start = -1;
            }

            if (isPart && start < 0)
            {
                start = i;
            }
        }
    }
}
