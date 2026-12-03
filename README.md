# Tibia MultiTool Editor By WhiteCrixu

Cross-platform suite for **Tibia / Canary** server content — `appearances.dat`,
sprite sheets, `items.xml`, `items.otb`, **monsters** (`.lua`) and
**proficiencies** (`proficiencies.json`). Formerly *Tibia Asset Editor*.

Windows / Linux desktop editor plus an Android app, rebuilt from the original
Windows WPF editor on **.NET 9.0 + Avalonia 11** with **Semi.Avalonia**
theming, SkiaSharp for image work and Magick.NET for GIF/APNG handling.

## Download

Every release ships Windows, Linux and Android together under one version:
[latest release](https://github.com/whitecrixu/TibiaAssetEditor/releases/latest).

| Platform | File | Notes |
|---|---|---|
| Windows x64 | `TibiaMultiToolEditor-vX-win-x64.zip` | unzip and run `Tibia MultiTool Editor.exe` |
| Linux x64 | `TibiaMultiToolEditor-vX-linux-x64.tar.gz` | extract and run `Tibia MultiTool Editor` |
| Android 8.0+ | `TibiaMultiToolEditor-vX-android.apk` | in testing; allow installs from the browser |

The desktop editor and the Android app check GitHub for a newer version at
startup. The desktop editor downloads, verifies (SHA-256) and installs it
itself; on Android the APK is opened in the browser and installed by the system.

## Android app (in testing)

A touch version of the editor for phones and tablets, for Tibia 7.10 – 10.99
clients (`Tibia.dat` / `Tibia.spr`) and 11+ clients (assets folder with
`catalog-content.json`):

- Choose the client folder and the server folder (`items.otb`, `items.xml`);
  the app works on a copy and writes changes back with a `-bak` of every file
  it replaces. 11+ clients: only the catalog and the appearances file are
  copied, the sprite sheets are read from the chosen folder when needed, and
  the appearances keep their file name on save (like *Compile to Assets*).
- Browse items, outfits, effects and missiles with previews; search by id,
  id range or name.
- Play animations, turn outfits in four directions, switch idle / walking,
  save the shown picture or every frame as PNG.
- Edit dat flags, `items.otb` flags and the main `items.xml` attributes; a
  Save button at the top shows up with unsaved changes, and leaving or
  choosing another folder asks to save or discard them.
- Same file-format code as the desktop editor: client detection by signature,
  byte-identical round trips of unchanged files.

## What's new in v2.6

Windows, Linux and Android share one version number and are published in a
single release. See [`CHANGELOG.md`](CHANGELOG.md).

- v2.6.9: the Android app opens Tibia 11+ clients (assets folder), plays
  animations, turns outfits, saves pictures and asks before unsaved changes
  are lost.
- v2.6.8: DAT editor exports outfits like items (an animated GIF per direction,
  idle / walking, addon and mount), the selected appearance on its own and each
  category in its own folder; Christmas theme for everyone this season.
- v2.6.7: Christmas theme (default 1 December – 6 January) with a greeting
  window; Monster Editor *Export pictures…* saves one picture per monster or
  every position (all directions and frames, GIF animations, a sheet).

## What's new in v2.5

Every official legacy client (7.10 – 10.99 and 13.10) is recognised by its dat
signature and named on the main screen; the server tools are now called
**Project Wolf Server Tools** (v2.5.1).

## What's new in v2.4

Clearer interface: redesigned main screen, legacy 8.60 editor and OTB editor,
icons that show on Linux (bundled Noto Emoji), working secondary colours in
both themes. See [`CHANGELOG.md`](CHANGELOG.md).

## What's new in v2.3

The editor updates itself from GitHub releases: it checks at startup, shows the
release notes and can download, verify (SHA-256) and install the new version,
then restart. See [`CHANGELOG.md`](CHANGELOG.md).

## What's new in v2.2

Audit release — see [`CHANGELOG.md`](CHANGELOG.md) for the full list.

- Starts from anywhere (desktop shortcuts); settings in `~/.config/TibiaMultiToolEditor`.
- Legacy 8.60 editor: texture/slot editing, image import split into tiles,
  import from other clients and OBD, animated preview, compile change summary.
- Modern editor: catalog written with lowercase keys again, many flag
  round-trip fixes, safe sprite deletion and publish.
- Monster Editor edits TFS revscript (`mType:`) monsters in place.
- New **Project Wolf Server Tools**: consistency report (dat / otb / items.xml / monsters),
  things hashes, diff and export for approval.
- Tests: `dotnet test tests/AssetsEditor.Tests`.

## What's new in v2.1

Compatibility update for **TFS 1.x / protocol 8.60** servers with OTClient
8.60 clients (extended sprites, frame durations, frame groups):

- Legacy DAT/SPR **Compile** works; untouched `Tibia.dat` / `Tibia.spr` /
  `items.otb` are written back byte-identical.
- Fixes for data lost on save: Market, Lens help, animation loop counts,
  non-ASCII market names, empty sprites, and id shifts when deleting objects.
- `items.xml` is patched in place (ranges, comments, `decayTo="0"`, nested
  `field` attributes and encoding are kept).
- Monster Editor treats TFS revscript (`mType:`) monsters as read-only.

See [`CHANGELOG.md`](CHANGELOG.md).

## What's new in v2.0

Major release. The app is no longer just a DAT/sprite editor — it's a full
dashboard for Canary / OpenTibia server content, with two brand-new editors,
a hub-style MainWindow, and a modern UI.

- **Monster Editor** — recursive `.lua` folder loader, 6-tab typed editor
  (Basic / Outfit / Flags / Bestiary / Bosstiary / Raw Blocks), live Lua
  preview, auto-fill Bestiary & Bosstiary from folder path + experience + HP,
  outfit thumbnails from the loaded DAT. No `monsters.xml` needed — modern
  Canary scans the folder.
- **Proficiencies Editor** — full `proficiencies.json` editor (180+ entries,
  27k+ lines) with typed perks, smart field visibility per Type, value hints,
  ~35 preset perks, 11 weapon-category templates, and an L1…L7 level pill
  bar. DatEditor's Proficiency ID flag gets a `…` picker wired to it.
- **Hub MainWindow** — no longer auto-hides after Load Assets; stays as the
  dashboard with a 6-card Tools grid (DAT / Sprite / Monster / Proficiencies
  / Items XML / OTB). Sprites count visible alongside Items/Outfits/Effects/
  Missiles. Load Assets button shows live **%**.
- **Modern UI** — [`Semi.Avalonia`](https://github.com/irihitech/Semi.Avalonia)
  theme, custom window chrome with `TransparencyLevelHint="Mica,AcrylicBlur,Blur"`,
  FontAwesome vector icons on toolbars, Comfortable/Cozy/Compact density
  toggle, shared design tokens in `Resources/Theme.axaml`.
- **Renamed** from Tibia Asset Editor → **Tibia MultiTool Editor**
  (`AssemblyName` / `Product` / `FileVersion` = 2.0.0). Namespace kept as
  `Assets_Editor` to avoid breaking protobuf bindings and user settings.

See the full entry and fix list in [`CHANGELOG.md`](CHANGELOG.md) or the
[v2.0 GitHub release](https://github.com/whitecrixu/TibiaAssetEditor/releases/tag/v2.0).

## Features

- **Appearance editor** — full flag support (62 flags), sprite slot editing,
  frame group management, multi-direction preview, animated preview with
  outfit colorizer (head/body/legs/feet).
- **items.xml editor** — typed forms for ~40 OpenTibia attributes, per-item
  thumbnails from `appearance.dat`, custom-attribute preservation.
- **Sprite editor** — sheet viewer with grid overlay, drag-and-drop tile
  import, batch downscale, range export.
- **OTB editor** — server-side item database (read/write).
- **NPC editor** — revscript NPCs (TFS 1.x and Canary / Crystal Server): outfit, shops, messages and
  keyword answers, edited in place; shop check across all NPCs (free gold,
  price differences, unknown ids, names that differ from items.xml).
- **Lua scripting** via MoonSharp + AvaloniaEdit syntax highlighting.

### Workflow tools

- Recent files menu, autosave + crash recovery, quick jump (Ctrl+G),
  bookmarks (Ctrl+B), undo/redo (Ctrl+Z / Ctrl+Y), revert (Ctrl+R),
  multi-select on the appearance list, Ctrl+scroll preview zoom.
- Tooltip preview on hover.
- Settings dialog.

### Sprite toolkit

- **Deduplicator** — SHA256-based duplicate elimination across the whole
  asset folder.
- **Reference graph** — find every appearance using a given sprite ID.
- **Flip / rotate** for all sprites of an appearance.
- **Outline / shadow generators** — pixel-edge effects in one click.
- **GIF / APNG import** — split frames, build animated appearance.
- **Resize sprites** between sheet sizes (32 ↔ 64) with remap.

### Power features

- **Template library** — save an appearance's flags + structure as a
  reusable template, apply to new items.
- **items.xml ↔ DAT sync checker** — find orphan entries on either side,
  auto-fix.
- **Validator** — broken sprites, duplicate IDs, semantic flag warnings
  (Container without Take, Light without Brightness, etc).
- **Visual flag diff** — side-by-side comparison of two appearances.
- **Compare DAT** — diff two `appearances.dat` files.
- **Statistics dashboard** — counts, ID ranges, sheet/sprite breakdown.
- **Batch flag setter, batch import / export PNGs, copy sprite IDs to
  clipboard** as CSV.
- **Compile to assets** — overwrites the live Tibia client `appearances-*.dat`
  + `catalog-content.json` (lowercase property names — the Tibia parser is
  case-sensitive).
- **Publish to client** — full integrity-chain rewrite via `AssetsPublisher`.

## Build

```bash
# Build (debug)
~/.dotnet/dotnet build AssetsEditor.csproj

# Run
~/.dotnet/dotnet run --project AssetsEditor.csproj

# Publish single-file binary for Windows x64
~/.dotnet/dotnet publish AssetsEditor.csproj -c Release -r win-x64 \
    --self-contained true /p:PublishSingleFile=true \
    /p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64

# Publish single-file binary for Linux x64
~/.dotnet/dotnet publish AssetsEditor.csproj -c Release -r linux-x64 \
    --self-contained true /p:PublishSingleFile=true \
    /p:IncludeNativeLibrariesForSelfExtract=true -o publish/linux-x64
```

Requires .NET 9.0 SDK. The project builds with **0 errors**.

```bash
# Tests
~/.dotnet/dotnet test tests/AssetsEditor.Tests

# Android APK (needs the Android SDK and a JDK 21)
cd android
~/.dotnet/dotnet publish -c Release -f net9.0-android \
    -p:AndroidSdkDirectory=$HOME/android-sdk -p:JavaSdkDirectory=<JDK 21>
# -> bin/Release/net9.0-android/publish/com.whitecrixu.tibiamultitool-Signed.apk
# Release APKs: set TMT_ANDROID_SIGNING_DIR to the folder with the release keystore
# (see the comment in android/TibiaMultiTool.Android.csproj); without it the debug key is used.
```

When releasing, keep the version in `AssetsEditor.csproj` and in
`android/TibiaMultiTool.Android.csproj` (`Version`, `ApplicationDisplayVersion`,
`ApplicationVersion`) the same.

## Architecture

- **`MainWindow`** — hub dashboard: preset/version selection, Load Assets,
  6-card Tools grid that opens each editor.
- **`DatEditor`** — primary appearance editor for modern (protobuf) clients.
- **`LegacyDatEditor`** — pre-protobuf clients with hand-rolled `.dat`
  structures.
- **`OTBEditor`** — server-side `items.otb` editor (binary tree).
- **`SprEditor`** — sprite sheet viewer / batch tools.
- **`ItemsXmlEditor`** — OpenTibia `items.xml` editor.
- **`MonsterEditor`** + **`MonsterData.cs`** — Canary monster `.lua` folder
  loader, typed editor, Lua generator, auto-fill Bestiary/Bosstiary.
- **`NpcEditor`** + **`NpcScripts.cs`** — TFS 1.x and Canary / Crystal revscript NPC reader /
  in-place writer and the cross-NPC shop check.
- **`ProficienciesEditor`** + **`Proficiencies.cs`** — Canary
  `proficiencies.json` editor with typed perks, presets and templates.
- **`Sprite.cs`** — sprite decode/encode + SkiaSharp bitmap conversion.
- **`LZMA.cs`** — sprite sheet (BMP-like) compression.
- **`OBD/ObdDecoder.cs`** — `.obd` legacy bundle import/export.
- **`AssetsPublisher.cs`** — content-addressed assets publishing with
  `assets.json` + sha256 rewrite.
- **`TemplateLibrary.cs`** — reusable appearance templates.
- **`ItemsXml.cs`** — items.xml load/save with typed `ItemEntry` model.
- **`KnownClients.cs`** — dat signatures of the official legacy clients and
  their structure / layout flags (shared by desktop, Android and tests).
- **`ServerTools.cs`** — Project Wolf Server Tools (consistency report,
  things hashes, diff and export).
- **`android/`** — the Android app; links the shared format files.
- **`Resources/Theme.axaml`** — design tokens (spacing, radii, typography)
  + shared control classes (`card`, `appbar`, `statusbar`, `hero`,
  `spriteSlot`, `primary`, `tool`, `action`, `icon`).

See `CHANGELOG.md` for the full feature list.

## License

Private repository.
