# Dolby Vision FEL Detector for Emby

> **Status:** `v1.2.2` — verified live on Emby Server `4.10.3.0` (`netstandard2.0`, compatible with Emby 4.8–4.10+).

<p align="center">
  <img src="src/thumb.png" alt="Dolby Vision FEL Detector" width="480" />
</p>

An Emby Server plugin that inspects **Dolby Vision Profile 7** movies and episodes in your library, distinguishes true **Full Enhancement Layer (FEL)** releases from **Minimal Enhancement Layer (MEL)** releases by parsing the HEVC RPU header (`disable_residual_flag`), and automatically tags them in Emby.

## Why this plugin exists

MediaInfo and Emby's built-in probe only tell you that a file is **Dolby Vision Profile 7 (`dvhe.07.06`, `BL+EL+RPU`)** — not whether the Enhancement Layer actually contains a 12-bit residual (**FEL**) or an empty minimal layer (**MEL**).

If you use both a native TV app (like **Emby for LG** with `dts_restore_plus`, which plays P7 MEL & FEL as Base Layer + RPU) and a dedicated dual-layer player (like a **Ugoos AM6B+ running CoreELEC**), knowing at a glance which releases carry a genuine **FEL** layer (and/or PGS-only subtitles) lets you pick the right player before pressing Play.

## Features

- **Zero external dependencies:** Pure-C# HEVC `NAL_UNSPEC62` (`7C 01 19`) + Dolby Vision `RpuDataHeader` parser (no `dovi_tool` or extra Docker mods needed).
- **Fast & disk-friendly:** Queries Emby's DB for `ExtendedVideoTypes.DolbyVision` only and reads just the first few megabytes of Profile 7 files.
- **Native Emby Settings UI** (`BasePluginSimpleUI`):
  - **Video header badge:** Displays `(P7 FEL)` (and optionally `(P7 MEL)`) directly in the movie/episode `Video` line (`4K Dolby Vision HEVC (P7 FEL)`) across all Emby apps without touching Genres
  - Custom tag name for **P7 FEL** (default: `DV-FEL`) and optional **P7 MEL** tag (default: `DV-MEL`)
  - Optional distinct tags for graphical-only subtitles (**`PGS-Only`** vs. **`VobSub-Only`** when no text subtitles like SRT/ASS/VTT exist)
  - Optional Genre badge (`ShowFelInGenres`, off by default — automatically cleans up previously added FEL/MEL genre entries when disabled)
  - Automatic background scan when new items are added to your library
- **Scheduled Task:** Appears under **Emby Dashboard → Scheduled Tasks → Library → Scan Dolby Vision Profile 7 (FEL / MEL)** with live progress reporting.

## Installation

1. Copy `Emby.DvFelDetector.dll` into your Emby Server's `plugins/` folder (e.g. `/config/plugins/` on Docker).
2. Restart Emby Server.
3. Open **Emby Dashboard → Settings → Plugins → Dolby Vision FEL Detector** to customize tag names.
4. Run **Dashboard → Scheduled Tasks → Scan Dolby Vision Profile 7 (FEL / MEL)** once to tag your existing library.

## Building from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and four Emby Server reference DLLs (`MediaBrowser.Common.dll`, `MediaBrowser.Controller.dll`, `MediaBrowser.Model.dll`, `Emby.Web.GenericEdit.dll`):

```bash
dotnet build src/Emby.DvFelDetector.csproj -c Release -p:EmbyRefsDir=/path/to/emby/system
```

## Transparency & License

- RPU header bit layout follows ETSI TS 103 572 and [`quietvoid/dovi_tool`](https://github.com/quietvoid/dovi_tool).
- Developed with AI-assisted tooling and verified against live Emby Server `4.10.3.0`.
- Licensed under the [MIT License](LICENSE).
