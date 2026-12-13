# Developer setup

This guide takes you from a fresh clone to a running (empty) Squad Workbench window on macOS, Windows or Linux. It covers the tools listed in [specification section 0.1](../spec/squad-workbench-spec.md#01-what-you-need-installed), how to check them with one command, and how to run the app, the command-line harness and the tests.

If this guide and the specification disagree, the specification wins. Please open an issue or a pull request that fixes the guide.

## What you need

From [specification section 0.1](../spec/squad-workbench-spec.md#01-what-you-need-installed):

| Tool | Version | Signed in? | Needed for |
|---|---|---|---|
| Git | any recent | n/a | everything |
| GitHub CLI (`gh`) | any recent | yes, with `gh auth login` | everything |
| Node.js | 22.5 or later | n/a | the Squad CLI |
| Squad CLI (`@bradygaster/squad-cli`) | 2.0 or later | n/a | working with the team |
| Claude Code | any recent | yes | working with the team |
| .NET SDK | 10.0, as pinned in [`global.json`](../../global.json) (10.0.402 or a later 10.0 feature band) | n/a | building and testing, from milestone M0 onward |
| GitHub Copilot CLI | any recent | yes, with a Copilot entitlement | the spikes and all live tests |

You can build the app, run it and run the CI test suite with only Git and the .NET SDK. The other tools are needed to work with the Squad team, and Copilot is needed for the spikes and for the local-only tests described in [Local-only tests](#local-only-tests).

`global.json` pins SDK 10.0.402 with `rollForward: latestFeature` and `allowPrerelease: false`. Any installed 10.0 SDK at feature band 10.0.4xx or later (10.0.402 or newer) works. A .NET 11 SDK or a preview SDK is ignored, so having one installed is fine, but it does not satisfy the pin on its own.

## 1. Install the tools

Install everything for your operating system, then open a new terminal so `PATH` changes take effect.

A few commands below download an install script and run it straight away. Read [About the install scripts](#about-the-install-scripts) before you use one of them.

### macOS

The commands below use [Homebrew](https://brew.sh).

```sh
# Git (or use the one from the Xcode Command Line Tools: xcode-select --install)
brew install git

# GitHub CLI
brew install gh

# Node.js 22.5 or later. Any current LTS release from https://nodejs.org also works.
brew install node

# .NET 10 SDK: download the macOS installer (.pkg) for the latest 10.0 SDK
# from https://dotnet.microsoft.com/download/dotnet/10.0 and run it.
# Do not use `brew install --cask dotnet-sdk`: that cask follows the newest
# .NET major version, which does not satisfy global.json.

# Squad CLI
npm install -g @bradygaster/squad-cli

# GitHub Copilot CLI (npm needs Node.js 22 or later)
npm install -g @github/copilot

# Claude Code (the curl line runs a remote script; see "About the install scripts")
curl -fsSL https://claude.ai/install.sh | bash
# or: brew install --cask claude-code
```

### Windows

Run these in PowerShell. They use [WinGet](https://learn.microsoft.com/windows/package-manager/winget/), which ships with current Windows 10 and 11.

```powershell
# Git
winget install --id Git.Git

# GitHub CLI
winget install --id GitHub.cli

# Node.js 22.5 or later (LTS)
winget install OpenJS.NodeJS.LTS

# .NET 10 SDK
winget install Microsoft.DotNet.SDK.10
# or download the installer from https://dotnet.microsoft.com/download/dotnet/10.0

# Open a new PowerShell window so node and npm are on PATH, then:

# Squad CLI
npm install -g @bradygaster/squad-cli

# GitHub Copilot CLI
npm install -g @github/copilot
# or: winget install GitHub.Copilot

# Claude Code (the irm line runs a remote script; see "About the install scripts")
irm https://claude.ai/install.ps1 | iex
# or: winget install Anthropic.ClaudeCode
```

Claude Code recommends Git for Windows (installed above) so it can use Git Bash.

### Linux

Package names and repositories differ by distribution, so this section points at each tool's official instructions where needed.

```sh
# Git: from your distribution, for example
sudo apt install git          # Debian, Ubuntu
sudo dnf install git          # Fedora, RHEL

# GitHub CLI: add GitHub's package repository, then install `gh`, following
# https://github.com/cli/cli/blob/trunk/docs/install_linux.md

# Node.js 22.5 or later: from https://nodejs.org/en/download (a version
# manager such as nvm works well). Many distributions ship an older Node.js.

# .NET 10 SDK: see https://learn.microsoft.com/dotnet/core/install/linux.
# Distribution-built packages often ship only the 10.0.1xx feature band, which
# does not satisfy global.json. See "Check the .NET SDK version" below.

# Squad CLI
npm install -g @bradygaster/squad-cli

# GitHub Copilot CLI
npm install -g @github/copilot
# or: curl -fsSL https://gh.io/copilot-install | bash   (runs a remote script; see "About the install scripts")

# Claude Code (the curl line runs a remote script; see "About the install scripts")
curl -fsSL https://claude.ai/install.sh | bash
# or the apt, dnf or apk repositories: https://code.claude.com/docs/en/setup
```

To run the app itself on Linux you need a graphical desktop session. Building and running the tests do not.

### Check the .NET SDK version (all systems)

Run `dotnet --list-sdks`. You need a 10.0 SDK at 10.0.402 or later (feature band 4xx or higher). An installer or package can give you an older 10.0 feature band, such as 10.0.1xx. If so, install the version that `global.json` asks for with Microsoft's install script, run from the repository root after you clone it (step 4). See [About the install scripts](#about-the-install-scripts) first.

```sh
# macOS, Linux: installs to ~/.dotnet
curl -fsSL https://dot.net/v1/dotnet-install.sh -o dotnet-install.sh
bash dotnet-install.sh --jsonfile global.json
rm dotnet-install.sh
```

```powershell
# Windows: installs to %LocalAppData%\Microsoft\dotnet
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
powershell -ExecutionPolicy Bypass -File .\dotnet-install.ps1 -JSonFile global.json
Remove-Item dotnet-install.ps1
```

The script does not change your permanent `PATH`. Add the install folder to `PATH` and set `DOTNET_ROOT` to it in your shell profile or user environment variables, as described in [the script's documentation](https://learn.microsoft.com/dotnet/core/tools/dotnet-install-script#set-environment-variables). The prerequisite check in step 4 tells you whether the SDK it finds satisfies `global.json`.

### About the install scripts

Some commands in this step download a script from the vendor and run it as-is, with your user's permissions, without a chance to read it first:

- `curl -fsSL https://claude.ai/install.sh | bash` and `irm https://claude.ai/install.ps1 | iex` (Claude Code)
- `curl -fsSL https://gh.io/copilot-install | bash` (GitHub Copilot CLI)
- `dotnet-install.sh` and `dotnet-install.ps1` (.NET SDK fallback above)

These are the vendors' documented install commands, and the URLs are the vendors' own. If you prefer not to run a remote script, use the package-manager route listed next to each one: Homebrew, WinGet, npm, or the apt and dnf repositories. Those install signed or checksummed packages through a tool you already trust. If you do use a script, you can download it, read it, and then run the local copy, as the .NET fallback does.

`curl -fsSL` makes `curl` fail on an HTTP error instead of passing an error page to the shell (`-f`), print nothing but errors (`-sS`), and follow redirects (`-L`).

`powershell -ExecutionPolicy Bypass -File .\dotnet-install.ps1` turns off PowerShell's script execution policy check for that one run only; it does not change your policy setting. It is used there because the default policy on Windows client (`Restricted`) runs no scripts at all, and `RemoteSigned` blocks an unsigned script marked as downloaded from the internet. The same applies to the prerequisite check in step 4 when you run it with Windows PowerShell 5.1.

## 2. Sign in

Run each command and follow its prompts. None of them needs to run inside this repository.

```sh
gh auth login        # GitHub CLI
claude auth login    # Claude Code (or start `claude` and follow the browser prompts)
copilot login        # GitHub Copilot CLI
```

The Copilot CLI can also use a token in `COPILOT_GITHUB_TOKEN`, `GH_TOKEN` or `GITHUB_TOKEN`, or your GitHub CLI login (see `copilot login --help`). Your GitHub account needs a Copilot entitlement for the spikes and live tests.

## 3. Opt out of build and test telemetry

Team decision (Product Owner, 2026-12-12): every developer sets these three variables. The Avalonia build task, the .NET SDK and Microsoft.Testing.Platform each send usage telemetry during builds and test runs. None of this ships in the app, but the team opts out.

| Variable | Turns off |
|---|---|
| `AVALONIA_TELEMETRY_OPTOUT=1` | The Avalonia.BuildServices MSBuild task that runs on every build |
| `DOTNET_CLI_TELEMETRY_OPTOUT=1` | .NET SDK (`dotnet`) usage telemetry |
| `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` | Microsoft.Testing.Platform telemetry from the test host |

Set them permanently, then open a new terminal.

macOS (zsh) or Linux (bash: use `~/.bashrc` instead of `~/.zshrc`):

```sh
cat >> ~/.zshrc <<'EOF'
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export TESTINGPLATFORM_TELEMETRY_OPTOUT=1
EOF
```

Windows (PowerShell; sets them for your user account):

```powershell
foreach ($v in 'AVALONIA_TELEMETRY_OPTOUT','DOTNET_CLI_TELEMETRY_OPTOUT','TESTINGPLATFORM_TELEMETRY_OPTOUT') {
    [Environment]::SetEnvironmentVariable($v, '1', 'User')
}
```

## 4. Clone and check your setup

```sh
gh repo clone cwoodruff/squad-workbench
cd squad-workbench
```

Run the prerequisite check from the repository root:

```sh
# macOS, Linux
sh scripts/check-prerequisites.sh
```

```powershell
# Windows (PowerShell 7 or Windows PowerShell 5.1); also works with pwsh on macOS and Linux
pwsh -File scripts/check-prerequisites.ps1
# or, in Windows PowerShell 5.1:
powershell -ExecutionPolicy Bypass -File scripts\check-prerequisites.ps1
```

The script prints the version of each tool, whether `gh` and Claude Code are signed in, whether Copilot can find a credential, and whether the three telemetry variables are set. It exits with code 1 and lists each missing item when anything is missing, and with code 0 when everything is in place. Fix what it lists and run it again.

What it checks and how:

| Check | Command it runs | Fails when |
|---|---|---|
| Git | `git --version` | not on `PATH` |
| .NET SDK | `dotnet --version`, run in the repository root so `global.json` applies | not on `PATH`, or no installed SDK satisfies `global.json` |
| Node.js | `node --version` | not on `PATH`, or older than 22.5.0 |
| Squad CLI | `squad --version` | not on `PATH`, or older than 2.0.0 |
| GitHub CLI | `gh --version`, `gh auth status --active` | not on `PATH`, or not signed in |
| Claude Code | `claude --version`, `claude auth status --json` (reads only `loggedIn`) | not on `PATH`, or not signed in |
| Copilot CLI | `copilot --version` | not on `PATH` |
| Copilot sign-in | see below | never fails; prints a warning |
| Telemetry opt-out | reads the three variables | a variable is unset or not `1` or `true` |

The Copilot CLI has no command that reports whether you are signed in. The script reports a credential as found when one of `COPILOT_GITHUB_TOKEN`, `GH_TOKEN` or `GITHUB_TOKEN` is set (it prints the variable's name, never its value) or when `gh` is signed in, because the Copilot CLI uses both. It does not read the system credential store where `copilot login` keeps its token, and it does not check your Copilot entitlement, so it warns rather than fails when it finds no credential. To confirm, start `copilot` and type `/user`.

The script never prints tokens, account names, email addresses or your environment (NFR-10).

## 5. Build and run the app

From the repository root:

```sh
dotnet build Workbench.sln
dotnet run --project src/Workbench.App
```

The first build restores NuGet packages. A window titled "Squad Workbench" opens. It is empty: milestone M0 has no features yet. Close the window to stop the app.

### The Copilot runtime in the build

`Workbench.Core` references the GitHub Copilot SDK, whose build places the Copilot runtime (`copilot-runtime` 1.0.107, about 275 MB per project) under `bin/.../runtimes/<rid>/native/` of Core and of every project that references it ([ADR-0004](../adr/0004-agent-runtime.md)). The first build fetches the runtime archive for your system once, into `.cache/copilot-runtime/` (ignored by Git), and every build checks it (WB-024b):

- The archive must match its SHA-256 in [`build/copilot-runtime/archives.sha256`](../../build/copilot-runtime/archives.sha256).
- The files the SDK is about to copy, and the final `runtimes/<rid>/native/` contents of every project's output, must match the committed manifest in [`build/copilot-runtime/manifests/`](../../build/copilot-runtime/manifests/). Any extra, missing or changed file fails the build with error `WBRT010` or `WBRT011`.
- The build fails with `WBRT001` if your environment sets any variable whose name starts with `Copilot` or `_Copilot`, in any case. That includes `COPILOT_GITHUB_TOKEN` and other Copilot CLI settings, so build in a shell where none is set. The message names the variables and never shows their values. `WBRT002` is the same for `-p:` properties.
- The build fails with `WBRT017` or `WBRT009` if `Directory.Build.props` or `Directory.Build.targets` was switched off, for example by `ImportDirectoryBuildProps` or `ImportDirectoryBuildTargets` in your environment. Each project file imports `build/copilot-runtime/CopilotRuntimeGuard.targets` for this; a new project anywhere outside `spikes/` must import it too, or the runtime integrity build tests fail.

If a check fails after you changed nothing, delete the project's `obj/` and `bin/` folders and build again. If it still fails, do not work around it: report it, because it means the runtime differs from the one the team reviewed. Builds for systems other than macOS on Apple silicon, Windows x64 and Linux x64 fail until a manifest for that runtime identifier is committed.

## 6. Run the command-line harness

`src/Workbench.Cli` is a command-line harness that shares the engine (`Workbench.Core`) with the app but has no UI. For now it only prints its version:

```sh
dotnet run --project src/Workbench.Cli
```

It prints a line such as `workbench 0.1.0-dev+<commit>` and exits with code 0.

## 7. Run the tests

```sh
dotnet test --solution Workbench.sln
```

`global.json` selects Microsoft.Testing.Platform as the test runner, so the tests run on xUnit v3 natively. This is the command the team uses; it builds the solution first if needed.

To restore the way CI does, failing if a committed lock file (`packages.lock.json`) is out of date, add `-p:ContinuousIntegrationBuild=true` to `dotnet build` or `dotnet test`. If you change a package reference, run a normal `dotnet restore` and commit the updated lock files.

If you run the tests from inside a sandboxed agent session (for example the Claude Code sandbox on macOS), `dotnet test` can hang because the test host talks to `dotnet test` over local inter-process communication that the sandbox blocks. Run it outside the sandbox.

### Local-only tests

[Specification section 2.15](../spec/squad-workbench-spec.md#215-testing-strategy) sets which tests run where:

- Unit, fixture, core integration and headless UI tests run in CI on macOS, Windows and Linux, and locally with the command above.
- Side-effect acceptance tests are **local only**. A real agent is asked to create a marker file; allow must create it and deny must not. They need the GitHub Copilot CLI, signed in with a Copilot entitlement, and they spend Copilot usage, so they cannot run in CI.
- Manual smoke tests (a full approval cycle on each supported system) are local and run once per release.

Any test that needs Copilot or the Squad CLI is tagged and excluded from CI (section 2.15). The tag is the xUnit trait `Category=Live`, and CI skips it with `--filter-not-trait "Category=Live"`; see [CONTRIBUTING.md, "Live tests"](../../CONTRIBUTING.md#live-tests) for how to tag such a test.

Live agent runs happen only in disposable test repositories, never in this repository's working tree ([working agreement 10](../spec/squad-workbench-spec.md#218-working-agreements)). A helper script for creating those repositories is planned in WB-006.

## 8. Work with the team

This repository uses Squad. See [CLAUDE.md](../../CLAUDE.md) for how to start the team in Claude Code, and [CONTRIBUTING.md](../../CONTRIBUTING.md) for branches, commits and the definition of done.
