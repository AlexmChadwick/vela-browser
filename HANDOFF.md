# Vela — handoff notes for the next AI (or human)

Living document. Whoever is working on Vela keeps it current: update it at
every milestone (merge, build result, test pass, decision) and push it on the
`integration` branch. Last updated: **2026-12-19**, during the first build (vcpkg triplets now pinned to x64-windows for target and host).

## Goal

The repository owner asked for a finished, feature-complete Windows browser
built from Kagi's open-sourced Orion for Windows
(https://github.com/kagisearch/orion-windows, Apache 2.0, archived when Kagi
stopped Windows/Linux development in Oct 2026), tested in their Parallels
Windows VM, open source on their GitHub. Realistic scope agreed: a fork that
builds and runs, with the README's "Not yet implemented" items done where
technically feasible and tested, and an honest list of what isn't.

## Decisions already made by the owner (don't re-ask)

- Name: **Vela** (Apache 2.0 grants no rights to Kagi's "Orion" trademark).
  Repo: https://github.com/AlexmChadwick/vela-browser (public).
- Keep **both engines** (WebKit and Blink/CEF), runtime-selectable as before.
- The Parallels VM "Windows 11" may use **8 cores / 32 GB** (raised from
  4 / 16; leave it, the owner approved it without asking for a revert).
- Subagent model choice: Haiku for trivial tasks, Sonnet for simple to
  moderate, Opus for complex.
- Default search engine stays Kagi for now (a user setting).
- Ask before anything outward-facing beyond pushing to this repo.

## Branches

- `main` — only commits that have been through the build. The VM builds
  from here.
- `integration` — `main` plus merged feature work that has **not been
  compiled yet**. Merge agent branches here, build in the VM, fix, then
  fast-forward `main`.
- Feature agents work in local git worktrees on the owner's Mac (branches
  `worktree-agent-*`). Those exist only on that Mac until merged into
  `integration` and pushed.

## What is done (on `main`)

- Builds from public sources only: upstream WebKit pinned in
  `ports/webkit-win/WEBKIT_REF` (475b76a4, 2026-11-23) + patches in
  `ports/webkit-win/patches/` (0001: register custom URL scheme handlers on
  Windows WebViews — Kagi's private fork carried this). The fetch script
  makes a sparse, shallow tarball from github.com/WebKit/WebKit. CEF official
  156.0.35 from the public CEF CDN, pinned in root `CEF_VERSION`. vcpkg
  binary cache is local (`VELA_VCPKG_BINARY_SOURCES` to share one).
- Kagi's private GCS bucket, gcloud steps and Kagi CI workflows removed.
- Native ARM64 clang-cl for WebKit on Windows-on-ARM hosts, still targeting
  x64 (`vcpkg-tools.json`, `portfile.cmake`).
- Submodule pins restored (Kagi's archive dropped them): `external/vcpkg`.
  The core module (`external/orion-gtk`, from kagisearch/orion-linux 3f041d9)
  is now **vendored into this repo** so it can be changed.
- Core module CMake configured with `-A x64` on any host; first-time setup
  (`setup_orion_gtk_submodule.bat`) now fetches WebKit source, runs
  `vcpkg install`, then configures the core module.
- Rebrand: `Vela.exe`, app id `io.github.alexmchadwick.vela` (one constant
  each in `OrionBackend/app_id.h` and `Orion/AppIdentity.cs` — keep equal),
  original sail logo (`icons/vela.svg` → all PNG/ICO sizes), README/NOTICE
  credit Kagi and disclaim affiliation, Orion+ UI removed, MSIX identity
  `Vela.Browser` / `CN=Vela` with a new self-signed test cert.
  Internal identifiers (`namespace Orion`, `OrionBackend.dll`, `orion://`
  internal scheme) deliberately unchanged.

## On `integration`, not compiled yet

- Bookmark HTML import/export, password CSV export (with Windows Hello
  re-verification via `UserConsentVerifierInterop`, verify at runtime).
- Tab/window management: mute/unmute + audible indicator (WebKit
  `WKPageSetMuted`/`isPlayingAudioDidChange`; CEF `SetAudioMuted` +
  `CefAudioHandler` stream start/stop — **riskiest bit, verify playback and
  that muted tabs keep their indicator**), duplicate, move to new window,
  merge windows, close window / all windows / tabs to the left / tree,
  suspend. Engine adapters are in `OrionBackend/forwarding_engine.h`. Check
  the tab template layout visually (`OrionTabViewItem` audio button column).
- Edit menu (WebKit `WKPageExecuteCommandForTesting`, CEF frame commands),
  copy URL / as Markdown, use selection for find, Open File, default-browser
  registration (HKCU ProgId `VelaHTML`, `ms-settings:defaultapps` deep link)
  plus command-line/activation URL handling, Reset Vela (new core call
  `delete_settings_matching`, engine `clearWebsiteData`), one shared C#
  JavaScript-dialog path for both engines (CEF `CefJSDialogHandler`;
  WebKit beforeunload not covered), spell-check on Blink only (WebKit's
  Windows `TextChecker` is a stub upstream). Verify: OrionCodeGen picks up
  the new `ContextMenuRequest` fields, Edit commands while focus is in XAML,
  packaged-app activation.
- Address bar: suggestion dropdown (`Controls/OmniboxPopup`), inline
  completion, open tabs/bookmarks/history (frecency)/search suggestions,
  keyboard handling, privacy gates on what is sent to the suggest endpoint.
  New async export `SearchHistorySuggestions` (`exports_omnibox.cpp`) and
  core call `get_history_suggestions`. Verify: clicking a dropdown row
  doesn't lose to the box's LostFocus; `x:Bind` function binding in
  `OmniboxPopup.xaml`; GeneratedRegex patterns in `OmniboxInput`.

## In progress (feature agents, worktrees on the Mac)

| Area | Model | Status |
|---|---|---|
| Zoom, print (incl. WebKit), export as PDF, screenshots | Opus | running |
| Private windows (ephemeral data, both engines) | Opus | running |
| Permissions: geolocation, notifications, WebKit camera/mic | Opus | running |
| WebExtensions on WebKit (content scripts, messaging, background, popups, APIs) | Opus | running |

All agents were told: no VM access, new exports in `OrionBackend/exports_<area>.cpp`,
new P/Invokes in `Orion/Interop/OrionBackend.<Area>.cs` with `OrionBackend`
made `partial`, preserve CRLF/BOMs, update README feature lists. Expect merge
conflicts in `browser_engine.h`, `engine_impl.h`, both `*_engine_plugin.cpp`,
`browser_engine_types.h` (BrowserCallbacks), `OrionBackend.vcxproj`,
`MainWindowContent.Menu.cs`, `README.md`.

## Building and testing in the VM

- VM: Parallels "Windows 11" (Windows 11 ARM64, VS 2026 Community 18.x with
  the `.vsconfig` workloads, MSVC 14.50.35717). Checkout at `C:\src\vela`.
  Full build script `C:\src\build_all.cmd` (setup script, then
  `ci\build_release.cmd`), log at `C:\src\build.log`.
- Control it from the Mac with Parallels' CLI, e.g.
  `prlctl exec "Windows 11" --current-user cmd /c "..."`. `prlctl exec`
  strips quotes, so send PowerShell base64-encoded:
  `powershell -NoProfile -EncodedCommand <UTF-16LE base64>`.
  (The owner's VMBridge MCP's trial expired; it is not needed.)
- First build compiles WebKit from source (hours); afterwards vcpkg restores
  it from the local binary cache in `%LOCALAPPDATA%\vcpkg\archives`.
- Run the app: `x64\Release\...\Vela.exe` (check `ci/` and publish layout),
  `--engine=webkit|blink` to choose the engine. Test both engines.

## Known risks / open questions

- WebKit upstream API drift vs. Kagi's fork: OrionEngineWK may need small
  fixes to compile against upstream 475b76a4.
- CEF 156 API drift vs. whatever version Kagi built against.
- Windows-on-ARM: Vela's own C++ uses x64 MSVC under emulation (slow but OK).
- Not feasible / out of scope (say so in README): cloud sync (no service),
  Kagi translate/summarize, extensions under Blink, WebDriver BiDi,
  possibly WebKit camera/mic if the Windows port has no capture backend.

## Conventions

- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Many files are CRLF and some have BOMs: edit byte-preservingly.
- Read `CLAUDE.md` before touching code (search warning, MVVM rules,
  interop ownership rules, WebKit ref-counting rules).
