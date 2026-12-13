#!/bin/sh
# Checks the developer prerequisites for Squad Workbench on macOS and Linux.
# See docs/dev/setup.md. Windows: use scripts/check-prerequisites.ps1.
#
# Prints one line per check and exits 1 if anything is missing, naming each
# missing item at the end. It never prints tokens, account details or the
# environment (NFR-10): it reads exit codes, version strings and whether
# variables are set, nothing else. The one exception: when no SDK matches
# global.json it prints the path of the dotnet it ran and DOTNET_ROOT, so
# you can see which .NET install was asked.
#
# Usage: sh scripts/check-prerequisites.sh

set -u

REPO_ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)

MISSING=""
WARNINGS=0

ok()   { printf '  [ok]      %s\n' "$1"; }
warn() { printf '  [warn]    %s\n' "$1"; WARNINGS=$((WARNINGS + 1)); }
fail() { printf '  [missing] %s\n' "$1"; MISSING="${MISSING}
  - $2"; }

has() { command -v "$1" >/dev/null 2>&1; }

# First x.y.z found in the input.
semver() { grep -Eo '[0-9]+\.[0-9]+\.[0-9]+' | head -n 1; }

# version_ge 22.12.0 22.5.0 -> true
version_ge() {
    awk -v a="$1" -v b="$2" 'BEGIN {
        split(a, x, "."); split(b, y, ".");
        for (i = 1; i <= 3; i++) {
            if ((x[i] + 0) > (y[i] + 0)) exit 0;
            if ((x[i] + 0) < (y[i] + 0)) exit 1;
        }
        exit 0
    }'
}

echo "Squad Workbench prerequisite check"
echo

echo "Tools"

# Git
if has git; then
    ok "git $(git --version 2>/dev/null | semver)"
else
    fail "git: not found on PATH" "Git"
fi

# .NET SDK. Run from the repo root so global.json selects the SDK; dotnet
# exits non-zero when no installed SDK satisfies it.
if has dotnet; then
    PINNED=$(grep -Eo '"version"[^"]*"[^"]+"' "$REPO_ROOT/global.json" 2>/dev/null | semver)
    if SDK=$(cd "$REPO_ROOT" && dotnet --version 2>/dev/null) && [ -n "$SDK" ]; then
        case "$SDK" in
            10.0.*) ok ".NET SDK $SDK (global.json pins ${PINNED:-10.0.x})" ;;
            *) fail ".NET SDK $SDK selected, but the repo needs 10.0 (global.json: ${PINNED:-unknown})" ".NET 10 SDK ${PINNED:-}" ;;
        esac
    else
        fail ".NET SDK: dotnet is installed but no SDK matches global.json (${PINNED:-unknown}); run 'dotnet --list-sdks'" ".NET 10 SDK ${PINNED:-}"
        # Say which install was asked: dotnet sees only the SDKs in its own
        # folder. DOTNET_ROOT does not change that; it sets the runtime the
        # test host uses, so it should name the same folder.
        printf '            dotnet used: %s\n' "$(command -v dotnet)"
        if [ -n "${DOTNET_ROOT:-}" ]; then
            printf '            DOTNET_ROOT: %s\n' "$DOTNET_ROOT"
        else
            printf '            DOTNET_ROOT: not set\n'
        fi
        printf '            See "If you have more than one .NET install" in docs/dev/setup.md.\n'
    fi
else
    fail ".NET SDK: dotnet not found on PATH" ".NET 10 SDK"
fi

# Node.js 22.5+
if has node; then
    NODE_VER=$(node --version 2>/dev/null | semver)
    if [ -n "$NODE_VER" ] && version_ge "$NODE_VER" 22.5.0; then
        ok "Node.js $NODE_VER"
    else
        fail "Node.js ${NODE_VER:-unknown} is older than 22.5.0" "Node.js 22.5 or later"
    fi
else
    fail "Node.js: node not found on PATH" "Node.js 22.5 or later"
fi

# Squad CLI 2.0+
if has squad; then
    SQUAD_VER=$(squad --version 2>/dev/null | semver)
    if [ -n "$SQUAD_VER" ] && version_ge "$SQUAD_VER" 2.0.0; then
        ok "Squad CLI $SQUAD_VER"
    else
        fail "Squad CLI ${SQUAD_VER:-unknown} is older than 2.0.0" "Squad CLI 2.0 or later"
    fi
else
    fail "Squad CLI: squad not found on PATH" "Squad CLI 2.0 or later"
fi

# GitHub CLI, signed in
GH_SIGNED_IN=0
if has gh; then
    GH_VER=$(gh --version 2>/dev/null | semver)
    if gh auth status --active >/dev/null 2>&1; then
        GH_SIGNED_IN=1
        ok "GitHub CLI $GH_VER, signed in"
    else
        fail "GitHub CLI $GH_VER is not signed in; run 'gh auth login'" "GitHub CLI sign-in"
    fi
else
    fail "GitHub CLI: gh not found on PATH" "GitHub CLI"
fi

# Claude Code, signed in
if has claude; then
    CLAUDE_VER=$(claude --version 2>/dev/null | semver)
    if claude auth status --json 2>/dev/null | grep -Eq '"loggedIn"[[:space:]]*:[[:space:]]*true'; then
        ok "Claude Code $CLAUDE_VER, signed in"
    else
        fail "Claude Code $CLAUDE_VER is not signed in; run 'claude auth login'" "Claude Code sign-in"
    fi
else
    fail "Claude Code: claude not found on PATH" "Claude Code"
fi

# GitHub Copilot CLI and its sign-in.
# The Copilot CLI has no command that reports sign-in state. Per its own help
# ('copilot login --help', 'copilot help commands'), it uses, in order, a token
# in COPILOT_GITHUB_TOKEN, GH_TOKEN or GITHUB_TOKEN, an account added with
# 'copilot login' (kept in the system credential store), or the GitHub CLI
# login. This script checks the first and last; it does not read the
# credential store.
if has copilot; then
    COPILOT_VER=$(copilot --version 2>/dev/null | semver)
    ok "GitHub Copilot CLI ${COPILOT_VER:-unknown version}"
    TOKEN_VAR=""
    for v in COPILOT_GITHUB_TOKEN GH_TOKEN GITHUB_TOKEN; do
        eval "val=\${$v:-}"
        if [ -n "$val" ]; then TOKEN_VAR=$v; break; fi
    done
    unset val
    if [ -n "$TOKEN_VAR" ]; then
        ok "Copilot sign-in: token found in $TOKEN_VAR, value not shown (Copilot entitlement not checked)"
    elif [ "$GH_SIGNED_IN" -eq 1 ]; then
        ok "Copilot sign-in: will use your GitHub CLI login (Copilot entitlement not checked)"
    else
        warn "Copilot sign-in: not confirmed. If you used 'copilot login', run 'copilot' and type /user to check"
    fi
else
    fail "GitHub Copilot CLI: copilot not found on PATH" "GitHub Copilot CLI"
fi

echo
echo "Telemetry opt-out (team decision; see docs/dev/setup.md)"
for v in AVALONIA_TELEMETRY_OPTOUT DOTNET_CLI_TELEMETRY_OPTOUT TESTINGPLATFORM_TELEMETRY_OPTOUT; do
    eval "val=\${$v:-}"
    case "$val" in
        1|true|TRUE|True) ok "$v is set" ;;
        "") fail "$v is not set; set it to 1" "$v=1" ;;
        *) fail "$v is set but not to 1 or true" "$v=1" ;;
    esac
done
unset val

echo
if [ -n "$MISSING" ]; then
    echo "Missing prerequisites:$MISSING"
    echo
    echo "See docs/dev/setup.md for how to install or set each one."
    exit 1
fi

if [ "$WARNINGS" -gt 0 ]; then
    echo "All required prerequisites found ($WARNINGS warning(s) above)."
else
    echo "All prerequisites found."
fi
exit 0
