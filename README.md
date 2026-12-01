# SteamWrapper v2

<p align="center">
  <img src="assets/brand/steamwrapper.svg" alt="SteamWrapper icon" width="112" height="112" />
</p>

English | [简体中文](README.zh-CN.md)

**Configure a game once, then launch it normally from Steam.** SteamWrapper connects a Steam library entry to your chosen game executable or launcher. Manager handles configuration; Steam calls the independent, headless Rust Runner during daily play.

[Documentation](https://yangyus8.top/SteamWrapper/) · [Getting started](https://yangyus8.top/SteamWrapper/guides/getting-started/) · [Installation](https://yangyus8.top/SteamWrapper/guides/installation/) · [Issues](https://github.com/YangYuS8/SteamWrapper/issues)

## Current status

Windows is the priority. The **WinUI 3/C# Manager** supports local Steam discovery, native pickers, syntax-preserving configuration and advanced arguments. **Save and apply to Steam** lets you review the selected account's Launch Options, then writes them with a backup for restoring the previous value. **Save only** and manual copying remain available. WinUI is the only Manager. **[v0.2.9](https://github.com/YangYuS8/SteamWrapper/releases/tag/v0.2.9) is the latest stable release**, with matching [CNB downloads](https://cnb.cool/Nesoriel/SteamWrapper/-/releases/tag/v0.2.9): Setup, the complete portable ZIP and `SHA256SUMS`. v0.2.7 was the first stable Windows release. Use Windows 11 24H2 x64 and the Windows account you normally use with Steam. Follow the [installation guide](https://yangyus8.top/SteamWrapper/guides/installation/).

Manager initially follows the supported system UI language, with English as the fallback and complete Simplified Chinese localization. A saved manual language choice takes priority. Language changes preserve game names, paths, arguments and saved profiles. Keep official Steam installations separate from third-party translations; see [translated games, saves and achievements](https://yangyus8.top/SteamWrapper/guides/translated-games/). Compatibility observations are recorded per game and scenario, not promised for every title.

Covers prefer custom and local Steam images. Optional official Steam CDN fallback is off by default, with a bounded SteamWrapper cache and a clear action; missing artwork never blocks configuration or launch. See [cover settings](https://yangyus8.top/SteamWrapper/guides/configuration/#cover-settings).

Pull requests and `main` run relevant tests and compile checks. Version tags build and publish Setup and the portable ZIP: pure version tags select stable, prerelease suffixes select preview. Manual workflow runs produce trial artifacts without publishing a Release. Windows Authenticode signing is optional; application updates authenticate project-signed metadata and verify the exact installer. The full [v0.2.9 tag workflow](https://github.com/YangYuS8/SteamWrapper/actions/runs/37557175992) passed; both sources' three downloads and signed update channels were independently verified. Client/native results retain their exact payload and environment boundaries. See [release preparation](https://yangyus8.top/SteamWrapper/development/distribution/) and the [code signing policy](https://yangyus8.top/SteamWrapper/project/design/code-signing/).

## Launcher discovery and play history

The development build adds a Windows launcher picker, an optional notification-area monitor and a local play calendar. The portable ZIP contains the self-contained WinUI 3 Manager with its .NET and Windows App SDK files. Keep the extracted directory together. Its root `SteamWrapper.exe` opens Manager on double-click or with `--gui`. Steam uses the independent Rust Runner, a single native executable.

1. Choose **Add game**, search the local Steam library or enter an AppID. Choose the runtime folder if the translation lives outside the Steam installation.
2. Select **Find translated launchers**. Check the filename, path, score and matching patterns, then confirm one program. A score of zero identifies a generic executable. Enable Locale Emulator to pass the selected program to a detected or manually specified `LEProc.exe`.
3. Save the profile. **Test saved profile** starts Runner directly for a local test. To count time in Steam, copy the generated Launch Options and launch from Steam. **Save and apply to Steam** is an explicit, account-specific alternative and requires Steam to exit.
4. Open **Play history** for live processes, yearly or monthly activity, per-game filters and daily sessions. Click a date to select it, then click it again to see the whole period. **Minimize to tray** keeps Manager available through its notification icon. Double-click to restore it or right-click for history, logs and exit.

**Scan rules and folders** stores weights, exclusion patterns, skipped directory names, additional game folders and an optional emulator path in `entry-rules.json`. Patterns match the executable name without its extension, case-insensitively, using `*` and `?`. The strongest matching weight wins. For example, `90 *chs*` ranks higher than `50 *loader*`. The scanner skips reparse points and asks you to confirm a candidate.

Runner keeps one JSON record per play session under `%LOCALAPPDATA%\SteamWrapper\sessions\`. A writer flushes a temporary file and replaces the visible record on process events and every four seconds during play. Interrupted sessions count through their last persisted update. Manager splits elapsed time at local midnight, including DST transitions. For portable history, set `STEAMWRAPPER_HISTORY_DIR` to the same absolute directory in the environments that start Steam and Manager. The stable Runner and v2 profiles retain their usual locations.

**Upgrading v1.** If your existing Steam entry calls a game-local wrapper, place the portable package's root `SteamWrapper.exe` at the old wrapper's path, keeping its existing filename and adjacent `wrapper.config.json`. This preserves the game's launch target, positional arguments, inherited environment, wrapper-relative working directory and full Windows exit code. `WaitForChildProcessTree` selects root or descendant waiting. A standalone first run creates the v1 configuration and Chinese guide. For v2 profiles, keep `"<stable-runner-path>" --appid "<appid>" -- %command%`. Back up the old wrapper before replacing it.

| Launcher selection | Annual activity and live processes |
| --- | --- |
| ![Ranked launcher candidates](docs/screenshots/entry-detection.png) | ![Annual activity and running game](docs/screenshots/play-history.png) |
| ![Editable discovery rules](docs/screenshots/scan-rules.png) | ![Monthly play history](docs/screenshots/play-month.png) |

## Documentation

The [Astro Starlight documentation site](https://yangyus8.top/SteamWrapper/) is the primary usage and development reference, with complete [Simplified Chinese](https://yangyus8.top/SteamWrapper/zh-cn/).

| Audience | Start here |
| --- | --- |
| Players | [Getting started](https://yangyus8.top/SteamWrapper/guides/getting-started/), [configuration](https://yangyus8.top/SteamWrapper/guides/configuration/), [troubleshooting](https://yangyus8.top/SteamWrapper/guides/troubleshooting/) |
| Developers | [Windows setup](https://yangyus8.top/SteamWrapper/development/windows/), [architecture](https://yangyus8.top/SteamWrapper/development/architecture/), [testing](https://yangyus8.top/SteamWrapper/development/testing/) |
| Contributors | [Documentation workflow](https://yangyus8.top/SteamWrapper/development/documentation/), [roadmap](https://yangyus8.top/SteamWrapper/project/roadmap/), [contribution guide](CONTRIBUTING.md) |

The editable source is in [docs/](docs/README.md). Historical designs and validation records remain separate from current user instructions.

## Develop locally

Start a focused feature branch from `main` and target pull requests to `main`. Install the tools needed for your change using your preferred method. [mise](mise.toml) is an optional convenience, not a contributor requirement. Follow the Windows setup guide for SDK versions and MSVC/SDK installation. With PowerShell 7, .NET and Rust on PATH, the WinUI development commands are:

```powershell
pwsh -NoProfile -File scripts/windows/Invoke-WinUI.ps1 -Action Test
pwsh -NoProfile -File scripts/windows/Test-WinUIContracts.ps1
pwsh -NoProfile -File scripts/windows/Invoke-WinUI.ps1 -Action Publish
pwsh -NoProfile -File scripts/windows/New-WinUIRelease.ps1 -Tag v0.2.10-preview.1 -Commit (git rev-parse HEAD)
pwsh -NoProfile -File scripts/windows/Invoke-WinUI.ps1 -Action Sandbox
```

The published directory is `target/winui/publish`; keep it intact. The sandbox uses disposable Steam/user-data fixtures. Use the sandbox for routine previews. See the testing guide for WinUI and platform-specific Runner gates.

To work only on the documentation, use Node 24.18.0 (the verified reference version) and the pnpm version declared in `package.json`, installed by your preferred method, then run:

```sh
pnpm install --frozen-lockfile
pnpm docs:dev
pnpm docs:check
pnpm docs:build
```

Node/pnpm are development and static-site build tools, not desktop application runtime requirements.

## Community and license

Read [Contributing](CONTRIBUTING.md), [Code of Conduct](CODE_OF_CONDUCT.md), [Security](SECURITY.md) and [Support](SUPPORT.md). English and Simplified Chinese reports are welcome. Never include credentials, unredacted user data, saves or game binaries in reports. SteamWrapper does not inject DLLs, patch game/Steam binaries, bypass DRM or upload user data.

The default `main` branch contains v2 and uses [Apache-2.0](LICENSE). Historical v1 tags and commits retain their original license. Pull requests target `main`, which also supplies the community templates and GitHub Pages documentation. Future work follows the [delivery roadmap](https://yangyus8.top/SteamWrapper/project/roadmap/).

The [original project icon](assets/brand/README.md) combines a Rust-inspired copper gear and a Steam-inspired connecting rod. SteamWrapper is not affiliated with or endorsed by Valve or the Rust project.
