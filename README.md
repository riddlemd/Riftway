<div align="center">

![Riftway: cross-platform desktop apps for .NET](docs/assets/social-preview.png)

[![NuGet](https://img.shields.io/nuget/vpre/Riftway?logo=nuget&label=NuGet&color=004880)](https://www.nuget.org/packages/Riftway)
[![Publish](https://github.com/riddlemd/Riftway/actions/workflows/publish.yml/badge.svg)](https://github.com/riddlemd/Riftway/actions/workflows/publish.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Chromium 154](https://img.shields.io/badge/Chromium-154%20%28CEF%29-4285F4)](eng/cef.json)
[![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey)](#platforms)
[![Blazor Hybrid](https://img.shields.io/badge/Blazor-Hybrid-512BD4?logo=blazor&logoColor=white)](#blazor-hybrid)
[![Electron-style API](https://img.shields.io/badge/API-Electron--style-2F6F8F)](docs/ELECTRON-PARITY.md)
[![Status](https://img.shields.io/badge/status-pre--alpha-orange)](docs/PLAN.md#milestones)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

[Features](#features) ·
[Install](#install) ·
[Quick start](#quick-start) ·
[Blazor Hybrid](#blazor-hybrid) ·
[Packaging](#packaging-and-publishing-apps) ·
[Build from source](#build-from-source) ·
[Docs](#documentation)

</div>

---

Riftway is a .NET desktop framework modelled on Electron®. Desktop apps in C#, rendered by Chromium (CEF) for Windows, Mac, and Linux. It uses Blazor Hybrid
as the default UI model and Electron's concepts (`app`, `BrowserWindow`, `webContents`, IPC, `protocol`) in idiomatic C#.
The main process is your .NET app; there is no Node.js.

> [!WARNING]
> **Pre-alpha (M2 in progress).** On macOS, Linux (X11) and Windows x64: `RiftwayApp` and `BrowserWindow` with much of
> Electron's window API, IPC (`ipcMain`, `ipcRenderer`, `contextBridge`) and custom schemes (`Protocol`). APIs will change
> between previews. See [the todo list](docs/todo.md) for what remains and [ELECTRON-PARITY.md](docs/ELECTRON-PARITY.md)
> for module-by-module coverage.

## Features

- **One engine everywhere.** The same Chromium on Windows, macOS and Linux, so a page renders and plays media the same
  on each, unlike system webviews (WebView2, WKWebView, WebKitGTK).
- **Electron's model in C#.** `RiftwayApp`, `BrowserWindow`, `WebContents`, `Session`, `Protocol`, `ipcMain`/`ipcRenderer`,
  `contextBridge`, `Menu`, `Tray`, `Dialog`, `Clipboard`, `safeStorage` and more, with options records, events and `async`.
- **Blazor Hybrid built in.** Razor components run in your process and render into a window: no server, no port, no
  WebAssembly. Hot reload works with `dotnet watch`.
- **Any web UI.** The core is UI-agnostic: plain HTML/JS, React, Vite or anything else that runs in Chromium.
- **Chromium's sandbox.** Renderers run sandboxed, as in Electron.
- **Packaging included.** `dotnet publish` lays out a Windows app, a Linux app or a signed, notarised macOS `.app`;
  [Velopack](https://velopack.io) installers and auto-updates through `Riftway.AutoUpdater`.

## Platforms

| OS | x64 | arm64 |
| --- | --- | --- |
| Windows | ✅ | Builds; not yet run on Arm hardware |
| macOS | ✅ (tested under Rosetta) | ✅ |
| Linux (X11) | ✅ | ✅ |

## Install

Riftway is on NuGet as a preview. An app references `Riftway` and one `Riftway.Runtime.<rid>` for each platform it ships:

```xml
<PackageReference Include="Riftway" Version="0.1.0-preview.1" />
<PackageReference Include="Riftway.Blazor" Version="0.1.0-preview.1" />          <!-- optional: Blazor Hybrid -->
<PackageReference Include="Riftway.Runtime.osx-arm64" Version="0.1.0-preview.1" /> <!-- one per RID you ship -->
```

| Package | What it is |
| --- | --- |
| [`Riftway`](https://www.nuget.org/packages/Riftway) | The API: `RiftwayApp`, `BrowserWindow`, IPC, `Protocol` and the rest, plus the build targets that lay out your app |
| [`Riftway.Blazor`](https://www.nuget.org/packages/Riftway.Blazor) | Blazor Hybrid: Razor components rendered into a `BrowserWindow` |
| [`Riftway.AutoUpdater`](https://www.nuget.org/packages/Riftway.AutoUpdater) | Electron's `autoUpdater`, over Velopack |
| [`Riftway.Cef`](https://www.nuget.org/packages/Riftway.Cef) | C# bindings to CEF's C API (a dependency of `Riftway`) |
| `Riftway.Runtime.<rid>` | Chromium (CEF) and Riftway's native host for one platform: [`win-x64`](https://www.nuget.org/packages/Riftway.Runtime.win-x64), [`linux-x64`](https://www.nuget.org/packages/Riftway.Runtime.linux-x64), [`osx-arm64`](https://www.nuget.org/packages/Riftway.Runtime.osx-arm64), [`osx-x64`](https://www.nuget.org/packages/Riftway.Runtime.osx-x64) |

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

## Quick start

```csharp
using Riftway;

var app = RiftwayApp.Create();

app.Ready += (_, _) =>
{
    var window = new BrowserWindow(new BrowserWindowOptions { Width = 1200, Height = 800, Title = "Hello Riftway" });
    window.LoadUrl("https://example.com");
};

return app.Run();
```

`dotnet run` opens the window (on a Mac, as `bin/<config>/<tfm>/<App>.app`). See [Packaging and publishing apps](#packaging-and-publishing-apps)
to ship it.

## Blazor Hybrid

`Riftway.Blazor` runs Razor components in the app's process and renders them into a `BrowserWindow`: no server, no port,
no WebAssembly. The page loads from `app://localhost/` (one origin for every window) and Blazor's messages travel over
Riftway's IPC.

```csharp
var app = RiftwayApp.Create();
var services = new ServiceCollection();
services.AddRiftwayBlazor();               // before app.Run(): registers the app scheme
services.AddSingleton<SongLibrary>();
var provider = services.BuildServiceProvider();

app.Ready += (_, _) =>
{
    var window = new BrowserWindow(new() { Width = 1440, Height = 900, Title = "KHost" });
    window.LoadBlazor<App>(provider);    // wwwroot/index.html, component at #app
};
return app.Run();
```

The app project uses `Microsoft.NET.Sdk.Razor`; its `wwwroot/index.html` loads `_framework/blazor.webview.js`. Every
window shares the app's services. `samples/Riftway.BlazorSample` has two windows on one counter and JS interop both ways;
`--self-check` drives it and exits non-zero on a failure.

`BlazorWebViewOptions` takes more root components (e.g. `HeadOutlet` at `head::after`) and a `RequestHandler`, asked
first for every request to `app://localhost/` (MAUI's `WebResourceRequested`): an app that also runs ASP.NET Core
endpoints answers them there, and a null response falls through to `wwwroot` and the host page.

On a Mac, `-p:RiftwayMacBundle=true` (or `RiftwayMacBundle=true` in the environment) makes `dotnet build` lay the output
out as an `.app`, and `dotnet run` and `dotnet watch` start it. Hot reload of `.razor` and C# edits reaches the running
window without a restart:

```sh
RiftwayMacBundle=true dotnet watch --project samples/Riftway.BlazorSample
```

### Generative UI

[Riftway.OpenUI](https://github.com/riddlemd/Riftway.OpenUI) (experimental) lets a model answer with
[OpenUI Lang](https://www.openui.com/docs/openui-lang) that Blazor draws as live components while it streams. The
model is called from the .NET main process, and the program's queries and actions call the app's C# code directly.

### A browser page inside your layout

A page can hold an isolated browser page (its own process and partition, no IPC bridge) in its layout: mark an element
and attach a `WebContentsView` to it, and the view follows the element's bounds, clipping and visibility.

```html
<div riftway-view="preview" style="flex: 1"></div>   <!-- Blazor: <RiftwayWebView Name="preview" style="flex: 1" /> -->
```

```csharp
var guest = new WebContentsView(new() { WebPreferences = new() { Partition = "persist:preview" } });
using var anchor = window.AttachViewToElement(guest, "preview");
await guest.WebContents.LoadUrl("https://example.com");
```

It is a native view over the element, not an in-page `<webview>` (that needs a CEF patch, M7): it trails fast scrolling
by a frame, and draws above the page, so menus that must cover it freeze it into a picture first (`anchor.FreezeAsync()`
or `riftway-view-freeze-when=".menu.open"`). Details: [docs/parity/webview.md](docs/parity/webview.md).

## Why one Chromium

System webviews (WebView2, WKWebView, WebKitGTK) mean three engines with different rendering and codecs. Riftway ships one Chromium everywhere, like Electron, but with .NET as the main process instead of Node. The cost is size, about the same as Electron.

### Codecs

Riftway runs on stock CEF: open codecs (AV1, VP9, Opus, …), no H.264 or AAC. A drop-in runtime variant built with Chrome's proprietary codecs is planned; switching is a package change, not a code change. See [the plan](docs/PLAN.md).

## Packaging and publishing apps

Outside this repo an app references `Riftway` and one `Riftway.Runtime.<rid>` per RID it ships. The runtime package carries CEF and Riftway's native host, and `Riftway`'s build targets lay out the publish folder, with no Git Bash, MSVC or scripts:

```xml
<PackageReference Include="Riftway" Version="0.1.0-preview.1" />
<PackageReference Include="Riftway.Runtime.win-x64" Version="0.1.0-preview.1" />
```

```powershell
dotnet publish -c Release -r win-x64 --self-contained   # bin/Release/net10.0/win-x64/publish/<App>Run.exe
```

On Windows the result is the sandboxed layout described under [Build from source on Windows](#on-windows) (`RiftwayExeName` names the exe; the same rules apply). On Linux the native executables get their exec bits when publishing on Linux; `chrome-sandbox` still needs `chown root:root` and `chmod 4755` from the installer before `EnableSandbox()`. `-p:RiftwayLayout=false` leaves the publish untouched.

To build the packages yourself into a local folder feed (`artifacts/pkg`), for example to try an unreleased change:

```powershell
eng/pack.ps1                                            # Riftway, Riftway.Cef
eng/runtime/stage-windows.ps1 artifacts/runtime/win-x64 # needs MSVC, as above
dotnet pack eng/runtime/Riftway.Runtime.csproj -c Release -p:RiftwayRuntimeRid=win-x64 -p:RiftwayRuntimeStage=$PWD/artifacts/runtime/win-x64 -o artifacts/pkg
```

`RiftwayRuntimeStage` must be absolute: a relative path resolves against `eng/runtime/`. A `dotnet build` or `dotnet run` with no RID on the machine a runtime package is for puts its CEF beside the app too, as a RID build does.

For linux-x64, stage with `eng/runtime/stage-linux.sh artifacts/runtime/linux-x64` in the `riftway-linux-dev` image (it strips libcef.so, over 1 GB with symbols) and pack the same way; the package is 154 MB, win-x64's 184 MB.

### macOS

Reference `Riftway.Runtime.osx-arm64` and/or `osx-x64`; each carries CEF's framework and the helper executable, and
Riftway's targets put them into an app bundle. With both referenced, a publish takes the one for its `-r`, and a build
takes the one for the Mac it runs on. On a Mac, `dotnet build`, `dotnet run` and `dotnet watch` then run the app as
`bin/<config>/<tfm>/<App>.app` with no extra flags (`-p:RiftwayMacBundle=false` turns that off), and
`dotnet publish -r osx-arm64 --self-contained` lays out `<publish-dir>/<App>.app`:

```sh
dotnet publish -c Release -r osx-arm64 --self-contained \
  -p:RiftwayMacSignIdentity="Developer ID Application: Name (TEAMID)" \
  -p:RiftwayMacNotaryProfile=<notarytool-profile>      # optional: notarise and staple
```

Extra `Info.plist` keys, entitlements and the app icon (Electron's `extendInfo`/`extendHelperInfo`, `mac.entitlements`/
`mac.entitlementsInherit` and `icon`):

```xml
<PropertyGroup>
  <RiftwayMacIcon>build/app.icns</RiftwayMacIcon>                       <!-- Contents/Resources/app.icns + CFBundleIconFile -->
  <RiftwayMacExtendInfo>build/extend.plist</RiftwayMacExtendInfo>       <!-- keys merged into the main Info.plist -->
  <RiftwayMacExtendHelperInfo>build/helper.plist</RiftwayMacExtendHelperInfo>  <!-- ... into every helper's -->
</PropertyGroup>
<ItemGroup>
  <RiftwayMacInfo Include="NSMicrophoneUsageDescription" Value="Records your voice notes" />
  <RiftwayMacInfo Include="LSUIElement" Value="true" Type="bool" />      <!-- Type: string (default), bool, integer, raw -->
  <RiftwayMacHelperInfo Include="SomeKey" Value="..." />
  <RiftwayMacEntitlement Include="com.apple.security.personal-information.location" />   <!-- value true; or Value/Type -->
  <RiftwayMacHelperEntitlement Include="com.apple.security.network.client" />
</ItemGroup>
```

An item replaces a key from the extend file, which replaces Riftway's own default. `RiftwayMacExtendInfo`,
`RiftwayMacExtendHelperInfo` and `RiftwayMacIcon` must name existing files, and the icon must be an `.icns`; a missing
file fails the build. `Type` is `string` (the default), `bool` (`Value` is `true`, `false`, `YES` or `NO`, any case),
`integer` (a whole number) or `raw` (a plist XML fragment); any other `Type`, or a `Value` that doesn't fit its `Type`,
fails the build with a message naming the item. An entitlement item with a `Value` and no `Type` is a string; with no
`Value` it is boolean `true`. Values and keys may hold any character except a tab or a newline (both fail the build).
Backslashes in item values read as `/` (MSBuild path fixing on macOS); put such values in the extend file. A
`RiftwayMacIcon` that is later removed or renamed leaves the old file in `Contents/Resources` until a clean build (the
build never deletes there, as the folder can hold the app's own `.icns` files); `CFBundleIconFile` no longer names it.
When `RiftwayMacIcon` is set, `CFBundleIconFile` is always the icon's file name, even if an item or the extend file sets
another; the extension may be in any case. `CFBundleExecutable`, `CFBundleIdentifier` and `CFBundlePackageType` always
keep Riftway's values (`RiftwayMacBundleName`, `RiftwayMacBundleId`, `APPL`; the helpers' own likewise): an item or an
extend file that sets one is ignored with a build warning, so set the bundle id with `RiftwayMacBundleId`.
Paths (the extend files, icon, entitlements files, output and intermediate directories) and the signing identity reach
the build's shell steps as environment variables, so spaces, `$`, quotes and backticks in them are safe. A `;` in a path
must be written `%3B` in MSBuild text, as MSBuild itself requires, because a bare `;` ends the list item.
`CFBundleName` and `CFBundleDisplayName` can be overridden. A `RiftwayMacEntitlement` item is ignored, with a warning,
when `RiftwayMacEntitlements` names a file (likewise the helper pair).

The main `Info.plist` always ships Electron's default usage strings (`NSMicrophoneUsageDescription`,
`NSCameraUsageDescription`, `NSAudioCaptureUsageDescription`, `NSBluetoothAlwaysUsageDescription`,
`NSBluetoothPeripheralUsageDescription`); override them with your own wording. Under the hardened runtime, microphone or
camera capture without `com.apple.security.device.audio-input` / `.camera` fails silently (the user is never asked), so a
signed bundle whose main `Info.plist` has the microphone or audio capture string gets `audio-input` on the app and the
plain helper (`<exe> Helper.app`), and the camera string gets `camera`; macOS still asks the user. As the default usage
strings are always present, every signed app gets both entitlements unless it sets `RiftwayMacAutoEntitlements=false`
(compared without regard to case). The GPU, Renderer, Plugin and Alerts helpers don't get them automatically, as with
Electron's default signing (`@electron/osx-sign`); `RiftwayMacHelperEntitlement` adds an entitlement to all helpers.
Entitlement items are merged into copies of the default files; a file named by
`RiftwayMacEntitlements`/`RiftwayMacHelperEntitlements` is used as is. Items, extend files, entitlement items and the icon
need a macOS host (`plutil`, `PlistBuddy`, `codesign`): on another host a publish for an osx RID writes the default
plists and warns that they were ignored. `eng/check-macos-bundle-info.sh` builds BlazorSample with the defaults, items,
extend files, an icon, special characters in values, an intermediate path with a space, auto entitlements off, an
explicit entitlements file and an unsigned bundle, plus bad inputs that must fail, and asserts the plists and signed
entitlements; the non-macOS path is only simulated on a Mac.

`RiftwayMacSignIdentity` signs inside out with the hardened runtime (`-` signs ad hoc, for this Mac only);
`RiftwayMacEntitlements` and `RiftwayMacHelperEntitlements` replace the default entitlements wholesale (JIT and unsigned
executable memory for .NET and V8, library validation off). `RiftwayMacBundleName`, `RiftwayMacBundleId` and
`RiftwayMacBundleVersion` fill `Info.plist`. A Developer ID-signed app keeps Chromium's cookie key in the real Keychain; unsigned and ad-hoc
builds use Chromium's mock keychain, as their identity changes every build. Stage and pack the runtime on a Mac:

```sh
eng/runtime/stage-macos.sh artifacts/runtime/osx-arm64 osx-arm64
dotnet pack eng/runtime/Riftway.Runtime.csproj -c Release -p:RiftwayRuntimeRid=osx-arm64 -p:RiftwayRuntimeStage=$PWD/artifacts/runtime/osx-arm64 -o artifacts/pkg
```

In this repo, `-p:RiftwayMacBundle=true` does the same for the samples without the package (CEF from `eng/fetch-cef.sh`).

### Installers and updates

[Velopack](https://velopack.io)'s `vpk` (a dotnet tool, the same version as the `Velopack` package `Riftway.AutoUpdater` uses) packs the published folder:

```powershell
vpk pack --packId MyApp --packVersion 1.0.0 --packDir <publish-dir> --mainExe MyAppRun.exe --skipVeloAppCheck   # Windows: Setup.exe
vpk pack --packId MyApp --packVersion 1.0.0 --packDir <publish-dir> --mainExe MyApp                              # Linux: an AppImage (needs mksquashfs)
```

On macOS `--packDir` is the app bundle, and vpk makes a `.pkg` installer and a portable zip. vpk adds its updater to
the bundle, which breaks a signature made before it, so give vpk the identity too; it re-signs the bundle with
`--deep`, which keeps the helpers' entitlements and needs the per-file signatures `RiftwayMacSignIdentity` already made:

```sh
dotnet publish -c Release -r osx-arm64 --self-contained -p:RiftwayMacSignIdentity="Developer ID Application: ..."
vpk pack --packId MyApp --packVersion 1.0.0 --packDir <publish-dir>/MyApp.app --mainExe MyApp \
  --signAppIdentity "Developer ID Application: ..." --signEntitlements <Riftway package>/buildTransitive/Riftway.mac.entitlements \
  --notaryProfile <profile>
```

`--skipVeloAppCheck`: on Windows the main exe is CEF's native bootstrap, which vpk cannot inspect for a `VelopackApp` call. The installer runs that exe with hook arguments (`--veloapp-install` and others), which reach `Main` like any others; call `AutoUpdater.HandleInstallerHooks()` first in `Main`, before `RiftwayApp.Create()`, so those runs exit before a window opens. `AutoUpdater.Default` then checks a feed and installs an update, as Electron's `autoUpdater`. An AppImage mounts `nosuid`, so `chrome-sandbox` cannot be setuid in one: leave the sandbox off (Riftway's Linux default) or rely on unprivileged user namespaces.

## Build from source

The repo builds its samples without the packages, with CEF from `eng/fetch-cef.sh`.

### On macOS

```sh
src/Riftway.Subprocess.Native/build.sh artifacts/subprocess/Riftway.Subprocess macosarm64   # sandbox-capable helper
dotnet publish samples/Riftway.Sample -r osx-arm64 -c Release --self-contained -o artifacts/sample
eng/bundle-macos.sh artifacts/sample Riftway.Sample artifacts/subprocess/Riftway.Subprocess artifacts
open artifacts/Riftway.Sample.app
```

More on Mac builds, bundles and signing is under [Packaging and publishing apps](#macos).

### On Linux (Docker)

```sh
docker build -t riftway-linux-dev -f eng/docker/linux-dev.Dockerfile eng/docker
eng/fetch-cef.sh linuxarm64   # or linux64 on x64 hosts
docker run --rm -v "$PWD":/src -v "$HOME/.cache/riftway/cef":/cef-cache --shm-size=1g riftway-linux-dev /src/eng/docker/run-linux.sh
# artifacts/linux/screen.png, app.log, exit.txt
# Sandboxed, as a non-root user (sandbox.txt shows each process's seccomp mode and namespaces):
docker run --rm --cap-add SYS_ADMIN --cap-add SYS_PTRACE --security-opt seccomp=unconfined -v "$PWD":/src -v "$HOME/.cache/riftway/cef":/cef-cache --shm-size=1g riftway-linux-dev /src/eng/docker/run-linux.sh --sandbox
# A test app under another window manager (mutter, kwin or xfwm4; openbox by default), from an image that adds them:
docker build -t riftway-linux-dev-wm -f eng/docker/linux-dev-wm.Dockerfile eng/docker
docker run --rm -e RIFTWAY_WM=mutter -v "$PWD":/src -v "$HOME/.cache/riftway/cef":/cef-cache --shm-size=1g riftway-linux-dev-wm /src/eng/docker/test-linux.sh samples/Riftway.WindowTest Riftway.WindowTest
```

### On Windows

Needs Git Bash (for `fetch-cef.sh`) and Visual Studio or Build Tools with the "Desktop development with C++" workload (MSVC and a Windows SDK); `build.ps1` finds it through vswhere.

```powershell
bash eng/fetch-cef.sh windows64
src/Riftway.Host.Native/build.ps1 artifacts/host/Riftway.Host.dll
dotnet publish samples/Riftway.Sample -r win-x64 -c Release --self-contained -o artifacts/sample
eng/layout-windows.ps1 artifacts/sample artifacts/host/Riftway.Host.dll RiftwaySample
artifacts/sample/RiftwaySample.exe
```

Or in one step: `dotnet publish samples/Riftway.Sample -r win-x64 -c Release --self-contained -o artifacts/sample -p:RiftwayWindowsLayout=true -p:RiftwayExeName=RiftwaySample` builds the host DLL (once per RID, into `src/Riftway.Host.Native/obj/<rid>/`) and runs the same layout after publishing. `RiftwayExeName` defaults to the assembly name plus `Run`.

Renderers run in Chromium's sandbox, as in Electron. Only CEF's `bootstrap.exe` can host the Windows sandbox broker, so the layout makes it the app: `bootstrap.exe` is renamed to the exe name you give (`RiftwaySample.exe`), `Riftway.Host.dll` sits beside it under the same name (`RiftwaySample.dll`), and the .NET apphost is removed, its version resources and icon copied onto the new exe. Every process starts as that exe. The host DLL runs CEF directly in renderer, GPU and utility processes, and starts .NET (hostfxr from the self-contained publish) and the app's `Main` in the browser process only. So:

- the exe name must differ from the app's assembly name, whose `.dll` stays beside it;
- publish self-contained (no framework-dependent or single-file publish);
- sign the exe, `<Exe>.dll` and `chrome_elf.dll` with the same trusted certificate, or none of them (a certificate Windows does not trust stops the launch, docs/DRIFT.md P13); `eng/verify-windows-signing.ps1 <Exe>.exe`, run after signing, names any file that would stop it;
- lay out before the exe ever runs at its final path: on first launch the shell caches the exe's FileDescription per path (MuiCache), and later launches of the stamped exe keep "CEF Bootstrap Application" on the taskbar. Installers copy the laid-out folder, never a half-done one. The stale name goes only if that path's `<path>.FriendlyAppName` value is removed from `HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache`; replacing or touching the exe doesn't clear it;
- a crash on start writes its reason to stderr, or shows it in a message box when there is none;
- `--no-sandbox` turns the sandbox off; `sandbox: false` is per session, not per window (`SessionOptions.Sandbox`, with Riftway's CEF patch 0010; docs/DRIFT.md W13).

`dotnet run`, and `eng/layout-windows.ps1 <publish-dir> -Subprocess <Riftway.Subprocess.exe>` (built by `src/Riftway.Subprocess.Native/build.ps1`), keep the unsandboxed apphost layout: the app's own `.exe`, with `Riftway.Subprocess.exe` for the children.

For Windows on Arm, pass `windowsarm64` to the build and layout scripts and publish with `-r win-arm64`; it cross-builds from x64 too, with the "MSVC ARM64 build tools" component installed. Not yet run on Arm hardware.

## Known issues

### Video crashes the renderer on Linux arm64 VMs on Apple M4+ (worked around)

Chromium's libyuv, which converts video frames, uses its SME code whenever the CPU reports SME. That code is built for ARMv9-A and starts with an SVE instruction. Apple M4 and later have SME but no SVE, and Linux VMs on them (Docker, Rancher, Parallels, UTM) pass that through, so any `<video>` killed the renderer with SIGILL ("Aw, Snap!") on its first software-converted frame. Chrome and Electron have the same bug on those VMs; macOS, Windows and x64 are unaffected.

`Riftway.Subprocess.Native` works around it. On Linux arm64 it defines its own `getauxval`, which takes precedence over glibc's for libcef.so, and clears the SME bits only when SVE is absent. Every renderer and GPU process runs this exe, so apps need nothing. libyuv falls back to its NEON code. CPUs with SVE see their real flags. The .NET browser process is not covered; no crash there has been seen.

The workaround goes once Chromium fixes libyuv upstream: it should require SVE for those paths, or build them without SVE.

## Documentation

- [docs/PLAN.md](docs/PLAN.md): architecture, Blazor Hybrid hosting, codecs, milestones
- [docs/ELECTRON-PARITY.md](docs/ELECTRON-PARITY.md): Electron's modules and how far each is implemented
- [docs/DRIFT.md](docs/DRIFT.md): deliberate differences from Electron, and why
- [docs/todo.md](docs/todo.md) and the per-OS lists ([Windows](docs/windows-todo.md), [macOS](docs/mac-todo.md), [Linux](docs/linux-todo.md)): open work
- [samples/](samples): `Riftway.Sample` (one window), `Riftway.BlazorSample` (Blazor Hybrid, two windows, `--self-check`) and test apps per area

## Repository layout

- `src/Riftway` - public API: Electron's modules in C# (`RiftwayApp`, `BrowserWindow`, ...)
- `src/Riftway.Cef` - CEF C API bindings (`Interop/` is generated) and the native plumbing under them
- `src/Riftway.Host.Native` - Windows: the DLL that CEF's `bootstrap.exe`, renamed to the app's exe, loads in every process; it runs the children and starts .NET in the browser process (C, reusing the subprocess code)
- `src/Riftway.Subprocess.Native` - the exe Chromium runs for its zygote/renderer/GPU/utility processes on Linux, and on Windows in the unsandboxed apphost layout (a small C program: the zygote must be single-threaded, which no .NET process is)
- `src/Riftway.Subprocess` - the same exe for macOS, in NativeAOT C# (until the macOS sandbox moves it to the native one)
- `tools/cef-interop` - regenerates `Riftway.Cef/Interop` from the pinned CEF headers (ClangSharp)
- `eng/` - `cef.json` pins the CEF release; `fetch-cef.sh` downloads it; `bundle-macos.sh` assembles a .app; `layout-windows.ps1` lays out a Windows app; `pack.ps1` and `runtime/` build the NuGet packages
- `samples/` - sample apps
- `tests/` - unit tests

## License

[MIT](LICENSE) © 2026 Michael Riddle

Riftway is an independent project, not affiliated with or endorsed by the OpenJS Foundation or the Electron project.
Electron® is a registered trademark of the OpenJS Foundation. Chromium is a trademark of Google LLC. .NET and Blazor are
trademarks of Microsoft Corporation.
