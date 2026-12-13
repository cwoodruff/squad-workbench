# Checks the developer prerequisites for Squad Workbench.
# Runs on Windows PowerShell 5.1 and on PowerShell 7 (Windows, macOS, Linux).
# See docs/dev/setup.md. On macOS and Linux you can also use
# scripts/check-prerequisites.sh.
#
# Prints one line per check and exits 1 if anything is missing, naming each
# missing item at the end. It never prints tokens, account details or the
# environment (NFR-10): it reads exit codes, version strings and whether
# variables are set, nothing else. The one exception: when no SDK matches
# global.json it prints the path of the dotnet it ran and DOTNET_ROOT, so
# you can see which .NET install was asked.
#
# Usage: pwsh -File scripts/check-prerequisites.ps1
#    or: powershell -ExecutionPolicy Bypass -File scripts\check-prerequisites.ps1

$ErrorActionPreference = 'Continue'
Set-StrictMode -Version 2.0

$RepoRoot = Split-Path -Parent $PSScriptRoot
$script:Missing = New-Object System.Collections.Generic.List[string]
$script:Warnings = 0

function Write-Ok([string]$Text) { Write-Output ("  [ok]      " + $Text) }
function Write-Warn([string]$Text) { Write-Output ("  [warn]    " + $Text); $script:Warnings++ }
function Write-Missing([string]$Text, [string]$Name) { Write-Output ("  [missing] " + $Text); $script:Missing.Add($Name) }

function Test-Tool([string]$Name) { return [bool](Get-Command $Name -ErrorAction SilentlyContinue) }

# First x.y.z in the text, or $null.
function Get-SemVer([string]$Text) {
    if ($Text -match '(\d+)\.(\d+)\.(\d+)') { return $Matches[0] }
    return $null
}

function Test-VersionAtLeast([string]$Actual, [string]$Minimum) {
    if (-not $Actual) { return $false }
    return ([version]$Actual) -ge ([version]$Minimum)
}

# Runs a tool and returns its combined output as one string; never throws.
function Invoke-Quiet([string]$Name, [string[]]$Arguments) {
    try { return ((& $Name @Arguments 2>&1) | Out-String) } catch { return '' }
}

Write-Output 'Squad Workbench prerequisite check'
Write-Output ''
Write-Output 'Tools'

# Git
if (Test-Tool 'git') {
    Write-Ok ("git " + (Get-SemVer (Invoke-Quiet 'git' @('--version'))))
} else {
    Write-Missing 'git: not found on PATH' 'Git'
}

# .NET SDK. Run from the repo root so global.json selects the SDK; dotnet
# exits non-zero when no installed SDK satisfies it.
$Pinned = $null
try { $Pinned = (Get-Content -Raw (Join-Path $RepoRoot 'global.json') | ConvertFrom-Json).sdk.version } catch { }
if (Test-Tool 'dotnet') {
    Push-Location $RepoRoot
    try {
        $sdk = (& dotnet --version 2>$null | Out-String).Trim()
        $rc = $LASTEXITCODE
    } finally { Pop-Location }
    if ($rc -eq 0 -and $sdk) {
        if ($sdk -like '10.0.*') {
            Write-Ok ".NET SDK $sdk (global.json pins $Pinned)"
        } else {
            Write-Missing ".NET SDK $sdk selected, but the repo needs 10.0 (global.json: $Pinned)" ".NET 10 SDK $Pinned"
        }
    } else {
        Write-Missing ".NET SDK: dotnet is installed but no SDK matches global.json ($Pinned); run 'dotnet --list-sdks'" ".NET 10 SDK $Pinned"
        # Say which install was asked: dotnet sees only the SDKs in its own
        # folder. DOTNET_ROOT does not change that; it sets the runtime the
        # test host uses, so it should name the same folder.
        $dotnetCmd = Get-Command 'dotnet' -ErrorAction SilentlyContinue | Select-Object -First 1
        $dotnetPath = if ($dotnetCmd) { $dotnetCmd.Source } else { 'unknown' }
        Write-Output ("            dotnet used: " + $dotnetPath)
        if ($env:DOTNET_ROOT) {
            Write-Output ("            DOTNET_ROOT: " + $env:DOTNET_ROOT)
        } else {
            Write-Output '            DOTNET_ROOT: not set'
        }
        Write-Output '            See "If you have more than one .NET install" in docs/dev/setup.md.'
    }
} else {
    Write-Missing '.NET SDK: dotnet not found on PATH' '.NET 10 SDK'
}

# Node.js 22.5+
if (Test-Tool 'node') {
    $nodeVer = Get-SemVer (Invoke-Quiet 'node' @('--version'))
    if (Test-VersionAtLeast $nodeVer '22.5.0') {
        Write-Ok "Node.js $nodeVer"
    } else {
        Write-Missing "Node.js $nodeVer is older than 22.5.0" 'Node.js 22.5 or later'
    }
} else {
    Write-Missing 'Node.js: node not found on PATH' 'Node.js 22.5 or later'
}

# Squad CLI 2.0+
if (Test-Tool 'squad') {
    $squadVer = Get-SemVer (Invoke-Quiet 'squad' @('--version'))
    if (Test-VersionAtLeast $squadVer '2.0.0') {
        Write-Ok "Squad CLI $squadVer"
    } else {
        Write-Missing "Squad CLI $squadVer is older than 2.0.0" 'Squad CLI 2.0 or later'
    }
} else {
    Write-Missing 'Squad CLI: squad not found on PATH' 'Squad CLI 2.0 or later'
}

# GitHub CLI, signed in
$ghSignedIn = $false
if (Test-Tool 'gh') {
    $ghVer = Get-SemVer (Invoke-Quiet 'gh' @('--version'))
    & gh auth status --active *> $null
    if ($LASTEXITCODE -eq 0) {
        $ghSignedIn = $true
        Write-Ok "GitHub CLI $ghVer, signed in"
    } else {
        Write-Missing "GitHub CLI $ghVer is not signed in; run 'gh auth login'" 'GitHub CLI sign-in'
    }
} else {
    Write-Missing 'GitHub CLI: gh not found on PATH' 'GitHub CLI'
}

# Claude Code, signed in
if (Test-Tool 'claude') {
    $claudeVer = Get-SemVer (Invoke-Quiet 'claude' @('--version'))
    $loggedIn = $false
    try {
        $json = (& claude auth status --json 2>$null | Out-String)
        $loggedIn = [bool](($json | ConvertFrom-Json).loggedIn)
    } catch { $loggedIn = $false }
    if ($loggedIn) {
        Write-Ok "Claude Code $claudeVer, signed in"
    } else {
        Write-Missing "Claude Code $claudeVer is not signed in; run 'claude auth login'" 'Claude Code sign-in'
    }
} else {
    Write-Missing 'Claude Code: claude not found on PATH' 'Claude Code'
}

# GitHub Copilot CLI and its sign-in.
# The Copilot CLI has no command that reports sign-in state. Per its own help
# ('copilot login --help', 'copilot help commands'), it uses, in order, a token
# in COPILOT_GITHUB_TOKEN, GH_TOKEN or GITHUB_TOKEN, an account added with
# 'copilot login' (kept in the system credential store), or the GitHub CLI
# login. This script checks the first and last; it does not read the
# credential store.
if (Test-Tool 'copilot') {
    $copilotVer = Get-SemVer (Invoke-Quiet 'copilot' @('--version'))
    if (-not $copilotVer) { $copilotVer = 'unknown version' }
    Write-Ok "GitHub Copilot CLI $copilotVer"
    $tokenVar = $null
    foreach ($v in @('COPILOT_GITHUB_TOKEN', 'GH_TOKEN', 'GITHUB_TOKEN')) {
        if ([Environment]::GetEnvironmentVariable($v)) { $tokenVar = $v; break }
    }
    if ($tokenVar) {
        Write-Ok "Copilot sign-in: token found in $tokenVar, value not shown (Copilot entitlement not checked)"
    } elseif ($ghSignedIn) {
        Write-Ok 'Copilot sign-in: will use your GitHub CLI login (Copilot entitlement not checked)'
    } else {
        Write-Warn "Copilot sign-in: not confirmed. If you used 'copilot login', run 'copilot' and type /user to check"
    }
} else {
    Write-Missing 'GitHub Copilot CLI: copilot not found on PATH' 'GitHub Copilot CLI'
}

Write-Output ''
Write-Output 'Telemetry opt-out (team decision; see docs/dev/setup.md)'
foreach ($v in @('AVALONIA_TELEMETRY_OPTOUT', 'DOTNET_CLI_TELEMETRY_OPTOUT', 'TESTINGPLATFORM_TELEMETRY_OPTOUT')) {
    $val = [Environment]::GetEnvironmentVariable($v)
    if (-not $val) {
        Write-Missing "$v is not set; set it to 1" "$v=1"
    } elseif ($val -eq '1' -or $val -eq 'true') {
        Write-Ok "$v is set"
    } else {
        Write-Missing "$v is set but not to 1 or true" "$v=1"
    }
}

Write-Output ''
if ($script:Missing.Count -gt 0) {
    Write-Output 'Missing prerequisites:'
    foreach ($m in $script:Missing) { Write-Output ("  - " + $m) }
    Write-Output ''
    Write-Output 'See docs/dev/setup.md for how to install or set each one.'
    exit 1
}

if ($script:Warnings -gt 0) {
    Write-Output "All required prerequisites found ($($script:Warnings) warning(s) above)."
} else {
    Write-Output 'All prerequisites found.'
}
exit 0
