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
3. **Supported RIDs (revised after the PO ruling of 2026-12-13).** The supported build RIDs are four: `osx-arm64`, `linux-x64`, `win-x64` and `win-arm64`. Intel Mac (`osx-x64`) is not supported. So:
   - `RuntimeIdentifiers` in every RID-specific project lists all four: `osx-arm64;linux-x64;win-x64;win-arm64`.
   - Adding `win-arm64` needs two things in WB-024b. The first is a #138 manifest, `build/copilot-runtime/manifests/win-arm64.txt`, written with `WorkbenchWriteCopilotRuntimeManifest -p:RuntimeIdentifier=win-arm64` and reviewed. The pinned archive `github-copilot-1.0.107-win32-arm64.tgz` already has a line in `archives.sha256`, so no new archive is needed. The second is a `net10.0/win-arm64` section in each RID-specific project's `packages.lock.json`, which regenerating the lock files adds. The revision below did both on a scratch copy.
   - `win-arm64` has no native CI runner. It is built and checked against its manifest (a cross-build on another CI host, which runs #138's output check), but it is not run in CI. Nothing in CI starts the app, the runtime or a real-Skia probe on Windows on Arm.
   - WB-090 (#90) drops its `osx-x64` publish profile, leaving `osx-arm64`, `linux-x64`, `win-x64` and `win-arm64`.
   - A host whose portable RID is not one of the four (Intel Mac, linux-arm64, musl) defaults to a RID outside `RuntimeIdentifiers` with no manifest. Its build fails visibly (NU1004 under locked restore, or #138's check). That is the intended result for an unsupported host. The setup guide should say so.
4. **musl.** A linux-x64 build run on Alpine makes the SDK look in `runtimes/linux-musl-x64/native/` (Parker's RID table), which this build does not create. Not a supported target today. Not tested.
5. **Windows not executed.** Only the folder listing and the build are evidence for win-x64 (see above).

## Recommendation

The strict runtime-only launch check can stand, as the PO decided. WB-024b (#132, owner Brett) carries:

- the three-property build change;
- the regenerated lock files;
- the RID segment in the two architecture-test path helpers and in #138's integrity script;
- a Windows CI confirmation.

#24 can resume once that lands. Its launch check verifies `<AppContext.BaseDirectory>/runtimes/<portable-rid>/native/` against the runtime-only manifest for that RID.

## Revision (Kane, 2026-12-13): test projects and the four-RID list

Brett's findings above stand. This section answers Ripley's REJECT of `09d9658` (required change 1, test projects) and applies the PO's RID ruling (caveat 3 above, required change 2). It supersedes two things above: the `Workbench.Tests` row under "What else changes", and the three-RID list in "The build change WB-024b would need".

**Answer: yes, test projects can be RID-specific too.** With the same three properties on `Workbench.Tests` and `Workbench.JournalWriter`, each test project's `runtimes/<rid>/native/` holds only the Copilot runtime, and every test passes on macOS. WB-024b's task ("the strict runtime-only output check, with no allowance for other packages' files, in Core and every referencing project, including each test project") can be met without a spec change to its strictness. It does need three test-code changes, listed below.

### How it was tested

- Source tree: `main` at `7828871` (after #138 merged), extracted with `git archive` to a scratch folder. No file in this PR's branch changed except this document.
- Host: macOS arm64, .NET SDK 10.0.405 (the `global.json` pin), Docker 29.10.1 for the linux/amd64 run.
- Change applied to `Workbench.App`, `Workbench.Cli`, `Workbench.Tests` and `Workbench.JournalWriter` (the four projects that reference Core directly or through App), the same way as Brett's change, with the four PO RIDs:

  ```xml
  <PropertyGroup>
    <RuntimeIdentifiers>osx-arm64;linux-x64;win-x64;win-arm64</RuntimeIdentifiers>
    <RuntimeIdentifier Condition="'$(RuntimeIdentifier)' == ''">$(NETCoreSdkPortableRuntimeIdentifier)</RuntimeIdentifier>
    <SelfContained>false</SelfContained>
  </PropertyGroup>
  ```

  `Workbench.FakeAgent` references nothing and has no runtime, so it stays RID-agnostic. Core stays RID-agnostic.
- Then `dotnet restore Workbench.sln --force-evaluate`, `dotnet build Workbench.sln -c Release -p:ContinuousIntegrationBuild=true` and `dotnet test Workbench.sln -c Release --no-build`, each under `timeout`. No new packages and no live Copilot run.

### Evidence: folder listings (macOS host, `osx-arm64`)

The runtime's subfolders (`animations`, `builtin`, `builtin-skills`, `copilot-sdk`, `definitions`, `plugins`, `preloads`, `ripgrep`, `schemas`, `tgrep`) and `restart-supervisor.js` are in every runtime listing below and are left out.

| Project output | App root natives | `runtimes/` folders | `runtimes/osx-arm64/native/` |
|---|---|---|---|
| `tests/Workbench.Tests/bin/Release/net10.0/osx-arm64/` | `libAvaloniaNative.dylib`, `libHarfBuzzSharp.dylib`, `libSkiaSharp.dylib` | `osx-arm64` only | `.copilot-runtime-assets`, `copilot`, `copilot-runtime`, `libcopilot_runtime.dylib`, `libmsalruntime_arm64.dylib`, `libOneAuthInterop.dylib` (+ `.stamp.json`, `OneAuthInterop.LICENSE.txt`), `msal-node-runtime.node`, `runtime.node` |
| `tests/Workbench.JournalWriter/bin/Release/net10.0/osx-arm64/` | none | `osx-arm64` only | same as above |
| `src/Workbench.App/.../osx-arm64/`, `src/Workbench.Cli/.../osx-arm64/` | as in Brett's table | `osx-arm64` only | same as above |

Before the change, `Workbench.Tests` was portable, with the many `runtimes/*/native` folders of Brett's "Before" table. After it, `Workbench.Tests.deps.json` has no `runtimeTargets` entry at all. `ResolvePackageAssets` gives `Workbench.Tests` 0 `RuntimeTargetsCopyLocalItems` and 3 `NativeCopyLocalItems` (the three dylibs, no `DestinationSubDirectory`, so they go to the root). `Workbench.JournalWriter` has 0 of each. So no package file is headed for `runtimes/<rid>/native/`, and #138's `OtherNativeAssets` allowance has nothing to admit. A strict check with no allowance would see the same files. #138's output check passed for all four projects.

On macOS the Avalonia natives used the RID-less `osx` folder, so a macOS listing alone cannot show the Linux and Windows mix going away. Cross-builds of `Workbench.Tests` from the macOS host give the listings for the other three RIDs. These builds were not in locked mode; see the `-r` note below.

| `Workbench.Tests -r` | Root natives | `runtimes/<rid>/native/` | Other `runtimes/*` |
|---|---|---|---|
| `linux-x64` | `libHarfBuzzSharp.so`, `libSkiaSharp.so` | `.copilot-runtime-assets`, `copilot`, `copilot-runtime`, `libcopilot_runtime.so`, `runtime.node` | `osx-arm64` (the host's runtime, from Core: caveat 1) |
| `win-x64` | `av_libglesv2.dll`, `libHarfBuzzSharp.dll`, `libSkiaSharp.dll` | `.copilot-runtime-assets`, `copilot.exe`, `copilot-runtime.exe`, `copilot_runtime.dll`, `dpapi.node`, `msal-node-runtime.node`, `msalruntime.dll`, `OneAuthInterop.dll` (+ `.stamp.json`, `.LICENSE.txt`), `runtime.node` | `osx-arm64` (caveat 1) |
| `win-arm64` | `av_libglesv2.dll`, `libHarfBuzzSharp.dll`, `libSkiaSharp.dll` | as `win-x64`, but `msalruntime_arm64.dll` in place of `msalruntime.dll` | `osx-arm64` (caveat 1) |

No Skia, HarfBuzz or ANGLE file is under any `runtimes/<rid>/native/`.

### Evidence: `dotnet test` (macOS)

| Run | Result |
|---|---|
| Change applied, test code unchanged | 1067 total, 1048 pass, **19 fail**, all in `Architecture/` (below) |
| Plus the test-code changes below | **1067 total, 1067 pass** |

All 19 failures come from deriving `bin/<config>/<tfm>` from the test assembly's own folder. The test output is now one level deeper (`.../net10.0/osx-arm64/`), so `BuildTargetFramework` read `osx-arm64` and `BuildConfiguration` read `net10.0`:

- `NoListenerTests` (8): every product assembly path, Core included.
- `ProjectDependencyTests` (11): `BuiltAssemblyPathsPointAtThisConfiguration`, `BuiltAssemblyReferencesNoSdkAssembly` (App, Cli), `CoreCompilesOnlyItsOwnSourcesAndOnlyTheAdapterNamesTheSdk`, `CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage` and the analyzer/compile-set tests that read Core's `obj/<config>/<tfm>`.

Brett's run had 9 failures because only the App/Cli segment was missing. Making the test project RID-specific breaks the other 10 too.

The test-code changes, tried on the scratch copy only:

1. `Workbench.Tests.csproj` writes `$(Configuration)`, `$(TargetFramework)` and `$(RuntimeIdentifier)` into the test assembly as `AssemblyMetadata`. The helpers read them from there instead of from the output path. There is no fallback and no glob, so a missing assembly still fails. This matches Ripley's condition.
2. App and Cli product paths gain the `<rid>` segment. Core's does not.
3. `CompileSetCheckAdmitsRealGeneratorOutput` and `ChecksumCheckFlagsChangedGeneratorOutputInARealPdb` take `Workbench.Tests.pdb` as a real sample of generator output and move its `obj/<config>/<tfm>/<generator>/...` paths onto Core. Now the test project's path is `obj/<config>/<tfm>/<rid>/<generator>/...`, so the move must drop exactly that one segment, after asserting it equals the build's RID. Without this, the two tests fail with "the generator path shape changed" and "not a generated build file". This is the third change WB-024b needs, beyond Brett's list.

With those changes, the parts Ripley asked about passed:

- **Headless Avalonia:** `Workbench.Tests.App.MainWindowTests` (10), `ShellServicesTests` (14), `GlobalExceptionHandlerTests` (12), `ViewsHaveNoLogicTests` (10).
- **JournalWriter child process:** both `JournalCrashTests.KillingTheWriterMidWriteLeavesAJournalThatReadsBackWithoutError` cases. The test starts `Workbench.JournalWriter`, now copied from its `osx-arm64` output into the test folder.
- **FakeAgent child process:** the `FakeAgentProcessTests` tree-kill tests. FakeAgent stays RID-agnostic and is still copied next to the tests.

**Optional linux/amd64 Docker check: skipped, over the 10-minute limit.** I ran the `-r linux-x64` `Workbench.Tests` output in `mcr.microsoft.com/dotnet/runtime:10.0` under linux/amd64 emulation, limited to the `App`, `Journal` and `Fakes` namespaces. The runner discovered the tests and started, then printed nothing more for over 30 minutes, and I stopped it. `timeout 600` did not stop it: the `docker run` client needs three SIGTERMs before it exits. So there is no Linux result for the RID-specific test project. Brett's Linux probe above stays the Linux evidence for natives loading from the root. WB-024b's `ubuntu-latest` CI job is the real check.

### Other findings

- **Lock files.** `Workbench.Tests` (736 to 976 lines) and `Workbench.JournalWriter` (158 to 162) gain `net10.0/<rid>` sections for all four RIDs, as App (570 to 770) and Cli (158 to 162) do. Core and FakeAgent are unchanged. All four must be regenerated and committed together, or locked restore fails with NU1004.
- **`-r` under locked restore fails.** `dotnet build src/Workbench.App -c Release -r linux-x64 -p:ContinuousIntegrationBuild=true` fails with NU1004 on `Workbench.Core`, and so does `-r osx-arm64` on an osx-arm64 host. `-r` is a global property, so restore applies the RID to Core (and FakeAgent), whose lock files have no RID sections. The default (no `-r`, RID from the host) works in locked mode, and that is what CI and `dotnet run` use. This is not new: `main` fails the same way today for any `-r`. But WB-090 should not plan on `dotnet publish -r <rid>` under locked restore without testing it. It could build on each OS with no `-r`, or give Core and FakeAgent RID lock-file sections too. Brett's statement above that "an explicit `-r` still wins" holds only outside locked mode.
- **WBRT014 count (Ripley's condition b).** With `RuntimeIdentifiers` declared, the first cross-RID build for each RID in the scratch copy passed: `Workbench.Tests -r linux-x64` (copy with no `bin`/`obj` at all), then `Workbench.Tests -r win-x64` and `Workbench.App -r win-arm64` (no output for that RID yet). That is three more first builds. Together with Brett's run, no first build has failed with `RuntimeIdentifiers` declared.
- **`win-arm64` manifest.** On the scratch copy, `WorkbenchWriteCopilotRuntimeManifest -p:RuntimeIdentifier=win-arm64` wrote a 102-line manifest from the pinned, hash-checked archive. Its top-level files differ from `win-x64` only in `msalruntime_arm64.dll`. App and Tests cross-built for `win-arm64` passed #138's output check against it. Not run: no Windows on Arm machine.

### What WB-024b carries (revised)

On top of Brett's list:

- the three properties on `Workbench.Tests` and `Workbench.JournalWriter` too (on every project that references Core, other than Core itself), with the four-RID `RuntimeIdentifiers`;
- `build/copilot-runtime/manifests/win-arm64.txt`, generated and reviewed;
- regenerated lock files for App, Cli, Tests and JournalWriter;
- the three test-code changes above, in place of "the RID segment in the two architecture-test path helpers";
- the RID guard Ripley asked for, which should cover all four RID-specific projects and the four RIDs.

### Not done

- Nothing ran on Windows. `win-x64` is covered by the `windows-latest` CI run that WB-024b adds. `win-arm64` is a cross-build listing only, by the PO's ruling.
- #138's `scripts/test-copilot-runtime-integrity.sh` was not run against the RID-specific layout.
