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
| .NET SDK | exactly 10.0.405, as pinned in [`global.json`](../../global.json) | n/a | building and testing, from milestone M0 onward |
| GitHub Copilot CLI | any recent | yes, with a Copilot entitlement | the spikes and all live tests |

You can build the app, run it and run the CI test suite with only Git and the .NET SDK. The other tools are needed to work with the Squad team, and Copilot is needed for the spikes and for the local-only tests described in [Local-only tests](#local-only-tests).

`global.json` pins SDK 10.0.405 with `rollForward: disable` and `allowPrerelease: false`, so only SDK 10.0.405 builds this repository. A newer 10.0 patch, a .NET 11 SDK or a preview SDK is ignored; having one installed is fine, but it does not satisfy the pin. CI installs exactly the SDK `global.json` names, and moving to a new SDK patch is a deliberate pull request that changes `global.json` and adds the reviewed analyzer pins for that SDK (see [Which SDK builds the tests accept](#which-sdk-builds-the-tests-accept)).

The recommended way to install it on every system is Microsoft's install script with `--jsonfile global.json`, described in [Check the .NET SDK version](#check-the-net-sdk-version-all-systems). It always installs the build the tests accept.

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

# .NET SDK 10.0.405: install it with `dotnet-install.sh --jsonfile global.json`
# after you clone (see "Check the .NET SDK version" below). On Apple silicon you
# can instead run Microsoft's installer for exactly SDK 10.0.405 (Arm64 .pkg)
# from https://dotnet.microsoft.com/download/dotnet/10.0. Not the "latest"
# download, and not the x64 .pkg: see "Which SDK builds the tests accept".
# Do not use `brew install --cask dotnet-sdk`: that cask follows the newest
# .NET version, which does not satisfy global.json.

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

# .NET SDK 10.0.405: install it with `dotnet-install.ps1 -JSonFile global.json`
# after you clone (see "Check the .NET SDK version" below). Do not use winget or
# the Windows installer: they install the latest 10.0 patch, which does not
# satisfy global.json, and their builds of the analyzers are not reviewed
# (see "Which SDK builds the tests accept").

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

# .NET SDK 10.0.405: install it with `dotnet-install.sh --jsonfile global.json`
# after you clone (see "Check the .NET SDK version" below). Distribution and
# Microsoft packages (apt, dnf, snap) and source-built SDKs ship other versions or
# builds, which global.json or the analyzer tests reject.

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

Run `dotnet --list-sdks`. You need SDK 10.0.405 exactly. Install it with Microsoft's install script and `--jsonfile global.json`, run from the repository root after you clone it (step 4). This is the recommended route on every system: it installs the version `global.json` names, from the same files on nuget.org that CI uses, so the analyzer tests accept it. See [About the install scripts](#about-the-install-scripts) first.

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

The script does not change your permanent `PATH`. Add the install folder to `PATH`, ahead of any other folder that holds a `dotnet`, and set `DOTNET_ROOT` to it in your shell profile or user environment variables, as described in [the script's documentation](https://learn.microsoft.com/dotnet/core/tools/dotnet-install-script#set-environment-variables). If you have more than one .NET install, read the next section first. The prerequisite check in step 4 tells you whether the SDK it finds satisfies `global.json`.

### If you have more than one .NET install

A machine can have several .NET installs: the script's folder, Microsoft's installer, Homebrew, dotnetup, Visual Studio. They do not share SDKs. When you run `dotnet`, the first `dotnet` on `PATH` uses only the SDKs in its own install folder. An SDK in another install is invisible to it, and `DOTNET_ROOT` does not change that. `DOTNET_ROOT` tells the test host and other .NET programs which runtime to use, so set it to the same folder as the `dotnet` that comes first on `PATH`. If that folder has no SDK 10.0.405, every `dotnet` command in this repository fails with "A compatible .NET SDK was not found", even though `/usr/local/share/dotnet/dotnet --version` or another install's `dotnet` reports 10.0.405.

To see which installs you have and which one wins:

```sh
# macOS, Linux: the first line is the one that runs
which -a dotnet
echo "DOTNET_ROOT=$DOTNET_ROOT"
```

```powershell
# Windows: the first line is the one that runs
where.exe dotnet
"DOTNET_ROOT=$env:DOTNET_ROOT"
```

Then do one of these:

- **Install 10.0.405 into the folder that wins.** Run the install script with `--install-dir` (Windows: `-InstallDir`) set to that folder, for example `bash dotnet-install.sh --jsonfile global.json --install-dir "<that folder>"`. The SDK it installs is a reviewed build. On Windows, `C:\Program Files\dotnet` needs an administrator terminal.
- **Put a reviewed install first.** Put the folder of a reviewed 10.0.405 install (see [Which SDK builds the tests accept](#which-sdk-builds-the-tests-accept)) first on `PATH`, and set `DOTNET_ROOT` to the same folder. On Windows, folders in the system `PATH` come before folders in your user `PATH`, so a user-level install loses to `C:\Program Files\dotnet` unless you put it first yourself.

Then open a new terminal and run `dotnet --version` from the repository root. It must print `10.0.405`.

**dotnetup.** dotnetup (Microsoft's preview .NET toolchain manager) installs to `~/Library/Application Support/dotnetup/dotnet` on macOS, puts that folder first on `PATH` and sets `DOTNET_ROOT` to it from your shell profile. If you use it, it is the install that wins. **SDK 10.0.405 installed by dotnetup has not been reviewed against the analyzer pins.** Do not install 10.0.405 through dotnetup and expect the architecture tests to pass; they may fail `CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage`. Use one of the two options above instead.

**Example: macOS with dotnetup and the Arm64 .pkg.** `which -a dotnet` prints:

```text
/Users/<you>/Library/Application Support/dotnetup/dotnet/dotnet
/opt/homebrew/bin/dotnet
/usr/local/share/dotnet/dotnet
```

dotnetup's `dotnet` comes first on `PATH`, so `dotnet` uses only the SDKs in the dotnetup folder, which has SDK 10.0.402 and an 11.0 release candidate but not 10.0.405. `/opt/homebrew/bin/dotnet` is a link to `/usr/local/share/dotnet/dotnet`, Microsoft's Arm64 .pkg install, which has SDK 10.0.405 and is a reviewed build. Put the .pkg install first:

```sh
# This terminal only
export DOTNET_ROOT=/usr/local/share/dotnet
export PATH="/usr/local/share/dotnet:$PATH"
rehash   # zsh; in bash use: hash -r
which -a dotnet          # first line must be /usr/local/share/dotnet/dotnet
dotnet --version         # from the repository root: 10.0.405
```

To keep it for new terminals, add the two `export` lines to `~/.zshrc` after the `# dotnetup: end` line, so they run after dotnetup's own setup. Or run `dotnetup env set none`, which turns off dotnetup's `PATH` and `DOTNET_ROOT` setup for `dotnet` and keeps the `dotnetup` command itself on `PATH`; check with `dotnetup env show` (`dotnet access` must read `none`). In a new terminal `/opt/homebrew/bin/dotnet` then wins and finds the .pkg's SDKs without `DOTNET_ROOT`. Either way, `dotnetup`'s SDKs are still installed but are no longer the ones `dotnet` uses.

### Which SDK builds the tests accept

The architecture tests check the bytes of each source generator the compiler is given against reviewed SHA-256 pins (`PinnedGeneratorAnalyzers` in `tests/Workbench.Tests/Architecture/ProjectDependencyTests.Analyzers.cs`). Microsoft's distributions do not all ship the same bytes, so only these SDK 10.0.405 builds pass:

- SDK 10.0.405 from `dotnet-install --jsonfile global.json`, or from `actions/setup-dotnet` in CI. Their analyzers match the packages on nuget.org.
- Microsoft's macOS installer (.pkg) for SDK 10.0.405 on Apple silicon (Arm64), installed to `/usr/local/share/dotnet`.

Any other build fails `CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage`, even at version 10.0.405. That includes the Windows installer and winget, the macOS x64 .pkg, dotnetup, Linux distribution packages and source-built SDKs, none of which has been reviewed. The failure prints the analyzer's SHA-256 and the review steps (`PinReviewHint` in the same file) to follow before anyone pins a new build. Do not pin a hash only because a build printed it. If you hit this, install the SDK with the script above instead.

### About the install scripts

Some commands in this step download a script from the vendor and run it as-is, with your user's permissions, without a chance to read it first:

- `curl -fsSL https://claude.ai/install.sh | bash` and `irm https://claude.ai/install.ps1 | iex` (Claude Code)
- `curl -fsSL https://gh.io/copilot-install | bash` (GitHub Copilot CLI)
- `dotnet-install.sh` and `dotnet-install.ps1` (.NET SDK, above)

These are the vendors' documented install commands, and the URLs are the vendors' own. If you prefer not to run a remote script, use the package-manager route listed next to each one: Homebrew, WinGet, npm, or the apt and dnf repositories. Those install signed or checksummed packages through a tool you already trust. If you do use a script, you can download it, read it, and then run the local copy, as the .NET steps do. The .NET SDK has no such package-manager route here, because `global.json` needs exactly SDK 10.0.405 and the tests accept only reviewed builds of it; on Apple silicon, Microsoft's Arm64 .pkg for SDK 10.0.405 is the alternative.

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

#### Side-effect acceptance suite (WB-046)

The suite checks the file system, not agent text: an allowed request must leave its marker, a denied one must leave nothing. It has two parts.

**Runs in CI and locally** (no Copilot needed). `tests/Workbench.Copilot.Tests/SideEffectTests.cs` sends the recorded Spike A requests (a write in the project, a write outside it, a URL fetch) through the production permission handler and the real approval broker. It then starts a real process (`Workbench.FakeAgent act`) that appends the marker line, or fetches a loopback URL, only if the handler approved. It covers allow, deny, a request held five minutes (on a manual clock) and answered either way, a request that expires, and a session that ends while a request is open. `tests/Workbench.Tests/Sessions/RealProcessStopTests.cs` starts real agent and child processes and checks that Stop, Stop all and Quit (the shutdown coordinator over a real host) end the whole tree, even when the runtime's own stop does nothing.

**Local only, against a live Copilot session**: `tests/Workbench.Copilot.Tests/Live/LiveSideEffectTests.cs`. Every test has `Category=Live`, so CI skips it. They are also skipped unless you set `WB_LIVE_COPILOT=1`, so an ordinary local `dotnet test` never spends Copilot usage by accident. They need the Copilot CLI signed in, every `COPILOT_*` variable unset, and for the team-member tests the Squad CLI 2.x on the `PATH` (`scripts/disposable-repo.sh` runs `squad init`).

```sh
# Everything except the live tests (what CI runs):
dotnet test --solution Workbench.sln --filter-not-trait "Category=Live"

# The live side-effect suite only:
WB_LIVE_COPILOT=1 dotnet test --solution Workbench.sln --filter-trait "Category=Live" --filter-class "*LiveSideEffectTests"

# One test, for example the five-minute member hold with allow:
WB_LIVE_COPILOT=1 dotnet test --solution Workbench.sln --filter-method "*AMemberRequestHeldForFiveMinutesCreatesTheMarkerWhenAllowed"
```

Expect about 25 to 30 minutes for the whole live suite. This is an estimate from the test design, not a measurement: six short tests (allow and deny for a write in the project, a write outside it and a URL fetch) are bounded at four minutes each, the two team-member tests hold a request for five real minutes each and are bounded at twelve, and the Stop test is bounded at four. Each test makes its own disposable repository and removes it afterwards.

## 8. Work with the team

This repository uses Squad. See [CLAUDE.md](../../CLAUDE.md) for how to start the team in Claude Code, and [CONTRIBUTING.md](../../CONTRIBUTING.md) for branches, commits and the definition of done.
