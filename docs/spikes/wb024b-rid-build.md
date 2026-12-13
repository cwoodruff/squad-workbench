# Spike WB-024b: a RID-specific build keeps `runtimes/<rid>/native/` runtime-only

Refs #132, #24. Asked for by the Product Owner on 2026-12-13 after Parker's WB-024 spike (draft PR #149): GitHub.Copilot.SDK 1.0.29 starts its runtime only from `<AppContext.BaseDirectory>/runtimes/<rid>/native/`. On Linux and Windows, `Workbench.App`'s Avalonia natives share that folder.

**Answer: yes.** When `Workbench.App` and `Workbench.Cli` are built with `RuntimeIdentifier` set, NuGet copies SkiaSharp, HarfBuzzSharp, ANGLE and AvaloniaNative to the app root. `runtimes/<rid>/native/` then holds only the files the Copilot SDK's targets place there, for osx-arm64, linux-x64 and win-x64. The SDK still starts the runtime from that folder. Avalonia still loads its natives from the root on macOS (the real app, and a headless probe) and on Linux (a headless probe in a linux/amd64 container). Windows is a cross-build listing only, which a Windows CI run still has to confirm.

The change has costs. Lock files gain RID sections. 9 architecture tests and #138's integrity script need the RID segment in their paths. Cross-RID builds also carry the host's runtime folder. All are listed under "What else changes".

## How it was tested

- Source tree: PR #138's branch `squad/132-runtime-binary-integrity` at `25f86ed`, extracted with `git archive` to a temporary folder. main does not reference the SDK yet, so a main build has no runtime to place. #138 adds the SDK to Core and the build-time manifest checks.
- Host: macOS arm64, .NET SDK 10.0.402, Docker 29.10.1 (linux/amd64 emulation) for the Linux run.
- Harness: `spikes/wb024b-rid-build/` (outside `Workbench.sln`, no new packages; every version is already pinned in the root `Directory.Packages.props`):
  - `run.sh <tree>` builds App and Cli with no RID and with `-r osx-arm64|linux-x64|win-x64`, then lists the app root natives and `runtimes/*/native/`. It also builds the probe for the three RIDs and runs it on the host and, with `DOCKER_LINUX=1`, in a `linux/amd64` container.
  - `Wb024b.RidProbe` (`Program.cs`) has two modes. `natives` renders text through Avalonia headless with **real Skia drawing and HarfBuzz shaping** (`UseHeadlessDrawing = false`, unlike the tests), then prints the native libraries the process mapped. `copilot` runs `CopilotClient.StartAsync` with no `Connection`, `CliPath` or `COPILOT_CLI_PATH`, using Parker's method.
  - `apply-candidate.sh <tree-copy>` applies the candidate build change below to a copy of the tree and regenerates its lock files.
- No live Copilot run (WA6). The only "runtime" ever started is a recorder script that appends its path to a marker file and exits. No credentials. Network was used only for NuGet, the pinned runtime archives (#138's pre-fetch, hash-checked), and the container image plus `libfontconfig1`.

## Evidence: folder listings

`runtimes/<rid>/native/` below lists the top level. The Copilot runtime's own subfolders (`animations`, `builtin`, `builtin-skills`, `copilot-sdk`, `definitions`, `plugins`, `preloads`, `ripgrep`, `schemas`, `tgrep`) and `restart-supervisor.js` are in every Copilot listing and are left out of the "runtime files" column.

### Before: no `RuntimeIdentifier` (today's layout)

`Workbench.App` portable build, macOS host:

| Folder | Contents |
|---|---|
| app root natives | none (only the `Workbench.App` apphost) |
| `runtimes/linux-x64/native/` | `libHarfBuzzSharp.so`, `libSkiaSharp.so` |
| `runtimes/win-x64/native/` | `av_libglesv2.dll`, `libHarfBuzzSharp.dll`, `libSkiaSharp.dll` (+ `.pdb`) |
| `runtimes/osx/native/` | `libAvaloniaNative.dylib`, `libHarfBuzzSharp.dylib`, `libSkiaSharp.dylib` |
| `runtimes/osx-arm64/native/` | the Copilot runtime |
| also | 14 more `runtimes/*/native` folders (linux-arm, linux-musl-*, win-x86, ...) |

The SDK names its folder from the host's portable RID. On a Linux host the runtime therefore lands in `runtimes/linux-x64/native/` next to Skia and HarfBuzz, and on Windows in `runtimes/win-x64/native/` next to Skia, HarfBuzz and ANGLE. That is the problem Parker found. On macOS the Avalonia natives use the RID-less `osx` folder, so macOS was never mixed.

### After: `RuntimeIdentifier` set (candidate change applied)

| Build | App root natives | `runtimes/<rid>/native/` runtime files | Avalonia files under `runtimes/<rid>/native/` |
|---|---|---|---|
| App osx-arm64 | `libAvaloniaNative.dylib`, `libHarfBuzzSharp.dylib`, `libSkiaSharp.dylib` | `.copilot-runtime-assets`, `copilot`, `copilot-runtime`, `libcopilot_runtime.dylib`, `libmsalruntime_arm64.dylib`, `libOneAuthInterop.dylib` (+ `.stamp.json`, `LICENSE.txt`), `msal-node-runtime.node`, `runtime.node` | none |
| App linux-x64 | `libHarfBuzzSharp.so`, `libSkiaSharp.so` | `.copilot-runtime-assets`, `copilot`, `copilot-runtime`, `libcopilot_runtime.so`, `runtime.node` | none |
| App win-x64 | `av_libglesv2.dll`, `libHarfBuzzSharp.dll`, `libSkiaSharp.dll` | `.copilot-runtime-assets`, `copilot.exe`, `copilot-runtime.exe`, `copilot_runtime.dll`, `dpapi.node`, `msal-node-runtime.node`, `msalruntime.dll`, `OneAuthInterop.dll` (+ `.stamp.json`, `LICENSE.txt`), `runtime.node` | none |
| Cli osx-arm64 / linux-x64 / win-x64 | none | same as App for that RID | none |

Each RID build produced exactly one `runtimes/<rid>/native/` for its own RID, except for the cross-build caveat below. #138's output check (`_WorkbenchCopilotVerifyOutput` against `manifests/<rid>.txt`) passed for every one of these builds, so the folder holds exactly the manifest's files.

## Evidence: the SDK still resolves the runtime there

`RidProbe copilot`, built with `-r <rid>`, with a recorder placed by `run.sh`:

| Platform | Recorder at | Result |
|---|---|---|
| osx-arm64 (host) | `runtimes/osx-arm64/native/copilot-runtime` + `runtime.node` | `STARTED <OUT>/probe-osx-arm64/runtimes/osx-arm64/native/copilot-runtime` (the SDK then reports "JSON-RPC connection was lost", as expected for a recorder) |
| osx-arm64 (host) | app root `copilot-runtime` + `runtime.node` | not started: "Copilot runtime wrapper not found at '.../runtimes/osx-arm64/native/copilot-runtime'" |
| linux-x64 (container) | `runtimes/linux-x64/native/copilot-runtime` + `runtime.node` | `STARTED /app/runtimes/linux-x64/native/copilot-runtime` |

A RID-specific build leaves `AppContext.BaseDirectory` as the output folder. The SDK computes `<rid>` at run time from the OS and architecture, and that matches the folder its build targets name from `RuntimeIdentifier`. Parker's other findings (no RID fallback, no `prebuilds`) do not change.

## Evidence: Avalonia still finds its natives

| Run | Result |
|---|---|
| `RidProbe natives`, osx-arm64, host | rendered text with Skia, 730 dark pixels; mapped `<OUT>/probe-osx-arm64/libSkiaSharp.dylib` and `libHarfBuzzSharp.dylib` |
| `RidProbe natives`, linux-x64, `mcr.microsoft.com/dotnet/runtime:10.0` on linux/amd64 | rendered text with Skia, 451 dark pixels; mapped `/app/libSkiaSharp.so` and `/app/libHarfBuzzSharp.so` |
| real `Workbench.App`, osx-arm64, `dotnet run --project src/Workbench.App -c Release`, killed after 8 s | window opened; `lsof` shows `bin/Release/net10.0/osx-arm64/libSkiaSharp.dylib`, `libHarfBuzzSharp.dylib` and `libAvaloniaNative.dylib` loaded from the app root |
| `RidProbe` win-x64 | build and listing only: `av_libglesv2.dll`, `libHarfBuzzSharp.dll` and `libSkiaSharp.dll` in the root. **Not run on Windows.** WB-024b's CI run on `windows-latest` has to confirm it (a build plus the existing headless tests, plus `RidProbe natives` if wanted). |

The host resolves these natives through `<app>.deps.json`. With a RID, they are listed under `native` and the build copies them flat into the app folder, where the host finds them by file name. With no RID, they are listed under `runtimeTargets` with their `runtimes/<rid>/native/` path. Avalonia's own probing is not involved. That is why the probe and the real app behave the same way.

## The build change WB-024b would need

In `src/Workbench.App/Workbench.App.csproj` and `src/Workbench.Cli/Workbench.Cli.csproj` (not in `Directory.Build.props`: Core and the test projects stay RID-agnostic):

```xml
<PropertyGroup>
  <RuntimeIdentifiers>osx-arm64;linux-x64;win-x64</RuntimeIdentifiers>
  <RuntimeIdentifier Condition="'$(RuntimeIdentifier)' == ''">$(NETCoreSdkPortableRuntimeIdentifier)</RuntimeIdentifier>
  <SelfContained>false</SelfContained>
</PropertyGroup>
```

Then regenerate the lock files once (`dotnet restore Workbench.sln --force-evaluate`) and commit them.

- `RuntimeIdentifier` defaults to the build host's portable RID, so `dotnet build`, `dotnet run` and the CI matrix need no `-r`. Each CI job builds its own OS's RID. An explicit `-r` still wins.
- `RuntimeIdentifiers` puts all three RIDs in one restore graph and one lock file. The lock file is then the same on every OS, and locked restore (`ContinuousIntegrationBuild=true`) passes everywhere. It also fixed a first-build failure seen without it (see below).
- `SelfContained=false` keeps today's framework-dependent output. .NET 8+ no longer infers self-contained from a RID; the line states it so it cannot drift.

## What else changes (all verified on the tree copy unless marked)

| Area | Effect | Needed in WB-024b |
|---|---|---|
| Output path | `bin/<config>/net10.0/<rid>/` instead of `bin/<config>/net10.0/` for App and Cli | Docs that name the path (setup guide) |
| Lock files | App and Cli `packages.lock.json` gain `net10.0/osx-arm64`, `net10.0/linux-x64` and `net10.0/win-x64` sections (App 570 to 720 lines). Without regenerating them, locked restore fails with NU1004 ("The project's runtime identifiers have changed"). `Workbench.Tests`'s lock file is unchanged. | Regenerate and commit |
| `dotnet build Workbench.sln -c Release -p:ContinuousIntegrationBuild=true` | Succeeds. Only the existing MSB4011 double-import warning appears, which #138 already has. | none |
| `dotnet run --project src/Workbench.App` / `src/Workbench.Cli` | Both work and run from the `<rid>` folder (Cli prints `workbench 0.1.0-dev`) | none |
| `dotnet test` | 1036 pass, **9 fail**: `NoListenerTests` (6) and `ProjectDependencyTests` (3: `BuiltAssemblyPathsPointAtThisConfiguration`, `BuiltAssemblyReferencesNoSdkAssembly` x2). They build `src/<name>/bin/<config>/<tfm>/<name>.dll` with no RID segment (`NoListenerTests.cs:389`, `ProjectDependencyTests.CompiledOutput.cs:229`). | Add the RID segment to that path. This corrects the path to the real layout and does not relax any check. |
| `Workbench.Tests` (references App) | Builds with no RID and no error (no NETSDK1150/1151, since nothing is self-contained). Its own output stays portable, so on Linux and Windows its `runtimes/<rid>/native/` still mixes Skia with the runtime. | WB-024's launch-check tests must use fixture folders, not the test output folder, as the folder that must be runtime-only |
| #138 build-time checks | The output check already works per RID and passed for all three. `scripts/test-copilot-runtime-integrity.sh` hard-codes `bin/Release/net10.0/runtimes/...` and `obj/Release/net10.0/copilot-cli/...` for Cli (lines 60-63), which become `.../net10.0/<rid>/...` | Update the script paths (not run in this spike) |
| CI matrix time | No new jobs. Each OS builds its host RID as today. Not measured on CI. | none |

### Downsides and caveats

1. **Cross-RID builds carry the host's runtime as well.** `-r linux-x64` on a macOS host produces both `runtimes/linux-x64/native/` (App's own SDK targets) and `runtimes/osx-arm64/native/` (flowed from Core, which is built RID-agnostic and so uses the host RID). The launch check only reads the running RID's folder, so this does not weaken it. But a package built by cross-compiling would ship a foreign runtime. WB-090 should build each RID's package on its own OS, or WB-024b should stop Core's copy from flowing (out of scope here). Same-OS builds (CI, `dotnet run`) are not affected, because both copies are the same folder and the same files.
2. **First cross-RID build fails without `RuntimeIdentifiers`.** On #138 as-is, the first `dotnet build -r linux-x64` (or `win-x64`) of App or Cli in a fresh tree failed with #138's WBRT014: App's own SDK targets placed no `runtimes/<rid>/native/`, and only the host copy from Core arrived. Running the same command again succeeded. With `RuntimeIdentifiers` declared (the candidate), the first build succeeded. I did not find the root cause. It is recorded here so nobody drops `RuntimeIdentifiers`, and #138's check catches it either way.
3. **Hosts outside the three RIDs.** An Intel Mac (osx-x64), Windows on Arm or linux-arm64 machine would default to a RID that is not in `RuntimeIdentifiers` and has no #138 manifest, so the build fails there. That is consistent with today's supported platforms, but it is a visible failure for such a contributor. Adding a RID means a lock-file section and a #138 manifest.
4. **musl.** A linux-x64 build run on Alpine makes the SDK look in `runtimes/linux-musl-x64/native/` (Parker's RID table), which this build does not create. Not a supported target today. Not tested.
5. **Windows not executed.** Only the folder listing and the build are evidence for win-x64 (see above).

## Recommendation

The strict runtime-only launch check can stand, as the PO decided. WB-024b (#132, owner Brett) carries:

- the three-property build change;
- the regenerated lock files;
- the RID segment in the two architecture-test path helpers and in #138's integrity script;
- a Windows CI confirmation.

#24 can resume once that lands. Its launch check verifies `<AppContext.BaseDirectory>/runtimes/<portable-rid>/native/` against the runtime-only manifest for that RID.
