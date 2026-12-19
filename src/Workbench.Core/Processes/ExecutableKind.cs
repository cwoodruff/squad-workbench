namespace Workbench.Core.Processes;

/// <summary>What kind of file the located <c>squad</c> command is (WB-049).</summary>
internal enum ExecutableKind
{
    /// <summary>A native executable: ELF, Mach-O, or a Windows PE (<c>.exe</c>).</summary>
    Native,

    /// <summary>A script whose first line is <c>#!</c> and an absolute interpreter path (npm's <c>#!/usr/bin/env node</c>).</summary>
    ScriptWithShebang,

    /// <summary>A Windows shim (<c>.cmd</c>, <c>.bat</c>, <c>.ps1</c>, or an extensionless script): never executed in M3 (SEC-05).</summary>
    WindowsShim,

    /// <summary>Anything else. Never executed.</summary>
    Other,
}
