# CanvasManagement

![Turbo Kart GP running on a 256×128 LED wall: Palm Beach, Neon City, Canyon Run, Lava Keep](docs/images/turbokart-teaser.png)

*Turbo Kart GP — one of the bundled game extensions: Mode-7 kart racing on a 256×128 LED wall, 8 tracks, Grand Prix, CPU rivals, items. Keyboard or gamepad from the Studio browser.*

.NET 10 canvas engine for LED walls and other low-resolution displays. It composites **multiple canvases**, loads **content extensions** and **post-processing filters** as plugins, and renders with SkiaSharp.

The host that talks to hardware, the web UI, media playback and voice lives in **[verpixeld](https://github.com/Jan1503/verpixeld)**. This repository is the shared framework those pieces sit on.

[![.NET 10](https://img.shields.io/badge/.NET-10.0-purple)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/License-MIT-blue)](LICENSE)

## What it does

```
  Extensions (clocks, games, weather, …)     each owns one ICanvas
                 │
                 ▼
        CanvasManager  ── z-order, opacity, transparent holes
                 │
                 ▼
        Filters (blur, scanline, overlays, …)   full-frame, after composite
                 │
                 ▼
        SKBitmap  ── verpixeld sends this to GPIO / PixPlane / HDMI / SPI / preview
```

- **Canvases** are independent bitmaps with position, size, z-order, opacity, optional per-pixel alpha, and `PanelColorBits` (8 or 14) for network LED walls.
- **Extensions** are plugins that draw into a canvas (animation loop, clocks, stream players).
- **Filters** run on the *composited* frame, not on a single canvas.
- **BDF fonts** give pixel-perfect text on a 256×128 or 384×192 wall.

If you want to add a new clock, game or visual effect: start with [docs/EXTENSIONS.md](docs/EXTENSIONS.md).  
If you want a look (CRT scanlines, blur, seasonal overlay): start with [docs/FILTERS.md](docs/FILTERS.md).

## What's new

Dated from the public GitHub history. Newest first.

### 2026-12-20 — Dashboards from Home Assistant

![A dashboard with power, a gauge, the weather, a door and a lamp on a 384×192 wall](docs/images/ha-dashboard.png)

**HA Dashboard** shows a dashboard that was made in Home Assistant. It reads the cards and draws them itself in bitmap fonts, so they are sharp on LEDs and cost next to nothing: one look per second, and nothing is drawn if nothing changed. Order, widths and sections come from the dashboard, the size is as large as it fits, and what does not fit goes to further pages. Views of nothing but cards it cannot draw are left out. One view can be picked, and turning the pages can be slow or off (`Seconds Per Page` = 0). It knows tile, entity, sensor, light, button, heading, entities, glance, gauge, history graph, weather forecast, thermostat, media control, clock and markdown cards, grids, stacks and conditions for visibility. With the parameter `Entities` it arranges a plain list of entities without any dashboard. A host feeds it through `HomeAssistantBridge` (`WantedDashboards`, `SetDashboard`, `SetForecast`).

![The automatic dashboards Home, Energy, Security and Room](docs/images/ha-templates.png)

Four dashboards make themselves: `template:home` (clock, weather with a moving sky, rooms, what is open or on), `template:energy` (a stream of dots from grid, sun and battery through the house to what uses the power, and the hours of today), `template:security` (a shield that says whether all is well, locks, doors, smoke detectors, motion, and what happened last; a doorbell or an alarm takes over the shield) and `template:room` (one room with the temperature of the last day, lights, heating, air and music; `View` names the room, without it they take turns). They pick the entities: the sensor of the air in a room, not the chip of a plug; the power beside the energy counter of a device; people in front of a camera, not every motion in its picture. A sensor that does not report never counts as closed. With `-demo` behind the name they show made-up values and need no Home Assistant, so a new wall has something to show at once. The host supplies `Rooms`, `Places`, `Energy` and `EnergyHours`. On a dashboard of its own a card of type `custom:verpixeld-home`, `-energy`, `-security` or `-room` is the same, drawn in the place of that card and moving; `show` picks one part (`sky`, `rooms`, `shield`, `tiles`, `events`, `warmth`), `area` the room, `demo: true` the made-up values, and `use` and `leave_out` the entities.

### 2026-12-14 — Fireworks as on a photo, and a fire that burns down

![Fireworks: a bouquet over a lake, the year written with sparklers, a finale, a snowflake, golden willows, a countdown](docs/images/fireworks.png)

**Fireworks**, drawn anew like a photo with a long exposure: light adds up without a limit, every star draws its track, embers cool from gold to red, bright shells shine into the drifting smoke. Fifteen kinds of shells (peony, chrysanthemum, willow, kamuro, palm, saturn, crossette, crackling stars and more), fans, salvos and a finale. Between them figures (`Figures`: heart, smiley, cat, butterfly and others, some only at Christmas or New Year), the year (`Show Year`, in December already the next one) and your own `Text`, written with sparklers. The **countdown** shows the last hour before New Year, or before any time or date (`Countdown To`), counts the last ten seconds in large numbers and ends in a finale; "Countdown Now" tries it out. `Ground` puts a dark town or a lake with reflections below the sky. Sound is optional and off at first. Layouts saved before keep working, the old particle settings are gone.

**Fireplace**: the wood burns down. The flames get smaller, the logs char and fall in with a shower of sparks until single flames flicker over the embers; then new logs are put on and the fire grows again. `Burn Time` is 30 minutes, 0 keeps the fire high for ever, "Add Wood" does it at once.

### 2026-12-12 — A coral reef and a wood fire

![The aquarium by day and at night, the fireplace with its room and close up, each at 384×192 pixels](docs/images/aquarium-fireplace.png)

**Aquarium**, drawn anew: a reef with anemones, sponges and sea fans, ten species of fish that bend their spine and turn round like real ones, a school, a blacktip shark, a turtle, a manta, jellyfish, crabs with proper legs and claws. Sun rays and the net of light on the sand move with the waves. `Light` follows the clock: bright by day, golden in the evening, glowing jellyfish and corals at night; or always the same. Layouts saved before keep their numbers of animals. Calm music and the sound of the water are optional and off at first.

**Fireplace**, new: the flames are moving air (a small fluid simulation), so they lean, split and never repeat, and they light the stones, the logs and the whole room with its shadows. Around them a mantel clock with the real time, candles, a window that shows the time of day and snow, and a sleeping cat; from December to Epiphany also a tree, a garland and stockings. `Scene` shows the room or only the fire; walls too small for the room get the fire alone. It crackles and pops on the wall's audio panel, and the loud pops belong to the sparks you see. `Flame Speed` goes from calm to lively. "Poke the Fire" makes it flare up.

For other extensions: `Relief` (in `CanvasManagement.Interfaces`) models things out of balls, tubes and plates and lights them, also by a lamp with shadows; `AmbientMusic` and `StereoReverb` make calm music without a file.

### 2026-12-12 — Analog Clock, drawn anew

![Analog Clock in its 14 styles, each at 128×128 and 64×64 pixels](docs/images/analog-clocks.png)

The analog clock has 14 styles: Classic, Minimalist, Roman, Modern, Counter-Clockwise, Railway (the second hand waits at the top, the minute jumps), Skeleton with turning wheels, Retro, and new ones: **Neon, Diver, Chronograph** (weekday, seconds, 24 hours), **Rings, Radar, Orbit**. It fills its canvas and adapts from 32 pixels up. Hands tick with a small swing or glide, a date window is optional. With a transparent background colour and "Transparent background" on the canvas only the clock itself is seen. Each style brings its colours; a colour you choose yourself wins over them. Layouts saved before keep their style, but look different: black, white and red as they used to be preset now mean "as the style has it".

### 2026-12-11 — Bitmap text that fits

Bitmap fonts cannot be shrunk, so a text too wide for its place used to lose its first and last letters. `CanvasText.Render` and `CanvasText.Draw` (with `maxWidth`) now take the largest font whose characters fit the width, and shorten with "…" only if even the narrowest one is too wide. All Home Assistant tiles and the Digital Clock use it. `ICanvas.GetBestBdfFontForSize(height, maxCharWidth)` is the choice behind it.

Fonts that share a height (6x13, 7x13, 8x13, 8x13B) used to be picked at random after every start. Now the plain one wins, then the wider one.

### 2026-11-19 — Optional sound for extensions

`ICanvas.Audio` is null when the host has no board. Otherwise an extension can play tones or its own clips (`Play`, `LoopSample`) without opening a device and without a new constructor. Turbo Kart GP uses that for a crossfaded engine that follows speed, a skid, the nearest rival and short race cues; Pac-Man makes all its sounds with `SoundSynth`. The samples and their licenses are in `Extensions/CanvasManagement.Extension.TurboKart/Audio/CREDITS.txt`. verpixeld mixes every extension into one stream and stays quiet while a movie owns the board.

### 2026-10-17 — Live display resize

`CanvasManager.Resize` swaps the composite bitmap while the render loop is running. Existing canvases keep their size and position; pixels outside them stay black. The VLC extension leaves audio off inside a container, and on Linux when no ALSA card can be opened, so a missing sound device does not retry forever. It connects live streams (RTSP, FLV, MJPEG, HLS) again when they end or when no new picture arrives for ten seconds, for example after the network was gone, and keeps trying until the camera is back. Files and recordings are left alone.

### 2026-08-26 — Playable LED games, 1:1 pixel art

Seven new original games, all drawn **one sprite glyph = one LED pixel** (`PixelArt`, integer scale on taller walls): **Tetris** (7-bag, hold, next×3, ghost piece), **Pixel Plumber** (side-scroller, stomp, coins and power-ups), **Street Crosser**, **Rainbow Breakout**, **Bubble Pop**, **Bomber Maze**, **Fruit Fall**. Pac-Man, Snake, Pong, Space Invaders, Dino Runner and Flappy Bird use the same art path and BDF HUDs.

Every game has sound effects and its own background tune (made in code, switchable per game). Games **auto-play** until the first key in [verpixeld](https://github.com/Jan1503/verpixeld) Studio. The wall has no keyboard — Studio maps `KeyboardShortcut` on methods in category **Controls**. Dino Runner has an optional **Modern Look**. Pac-Man runs on generated symmetric mazes with a tunnel and a ghost pen; the ghosts have arcade personalities and scatter/chase waves, and the demo player plans each turn by playing the next seconds forward. It has synthesized sound and gamepad controls.

Shared helpers in `CanvasManagement.Interfaces`: `PixelArt` (blit / disc / ring / HSV) and `CanvasText` (BDF or Skia labels). `ICanvas.GetBestBdfFontForHeight` picks the largest registered BDF that is not taller.

### 2026-08-24 — Fonts on a data volume

`BdfFontRegistry` also looks in `Data/Fonts` next to the app so [verpixeld](https://github.com/Jan1503/verpixeld) can seed BDFs on a Docker **Data** volume without an extra fonts mount. Pi hosts that keep fonts next to the DLL are unchanged.

### 2026-08-23 — Engine unit tests

`CanvasManagement.Tests` (xUnit, net10) covers the pieces that used to be untested compositor math: `DisplayScale` (0×0 through 384×192), canvas z-order, `PixelateFilter.Apply` on a small bitmap, and `SetPixel`/`GetPixel` plus brightness clamp. The library still has **no** DI container — tests go through public APIs and `InternalsVisibleTo`. Run `dotnet test CanvasManagement.sln` on any machine; no panel and no `CanvasManager.Run()` loop.

### 2026-08-22 — HA Departures

New **HA Departures** tile: next trains/buses from a Home Assistant sensor (HVV, HAFAS, RMV, similar). Reads a `departures` / `next` JSON attribute list and draws coloured line badges (U-Bahn, S-Bahn, AKN, bus, ferry), destination, and countdown or clock time. The host stores array/object HA attributes as JSON strings so the list is available to the plugin.

Wall toasts now carry an optional **severity** on `HomeAssistantBridge.Notification` (`HaNotification`), so the host overlay can pick error/warning/success/info accents.

### 2026-08-22 — HA tiles, weather sky, plugin hot-reload

Home Assistant content plugins: **Sensor**, **Grid**, **Graph**, **Energy**, **Weather** (animated sky), **Now Playing**, **Climate**, **Waste**. Plugin DLLs load from a memory copy into a collectible context, so files on disk are not locked — copy a new DLL and **Reload plugins** in verpixeld (or `POST /api/plugins/reload`) without a process restart.

### 2026-08-21 / 2026-08-20 — Panel colour depth

`ICanvas.PanelColorBits` is 8 or 14 (default 14) for network LED walls. verpixeld takes the max of *visible* canvases and live-switches [verpixeld-panel](https://github.com/Jan1503/verpixeld-panel) firmware 1.7 with `livemode`. HDMI / SPI / GPIO / simulation ignore it.

### 2026-08-19 — YouTube 403 workaround, public engine

VLC and YouTube extensions pass yt-dlp android extractor-args so playback is less likely to 403. First public docs for the engine, extension API and filter API; clone the repo as **`CanvasManagement`** (PascalCase) so verpixeld’s project references resolve.

---

## Panel colour depth (network walls)

`ICanvas.PanelColorBits` is **8** (triple-buffer, high fps) or **14** (double-buffer, video quality). Default **14** so a video canvas is not silently quantized. HDMI, SPI, GPIO and simulation ignore it.

On a [verpixeld-panel](https://github.com/Jan1503/verpixeld-panel) the RP2350 cannot keep both buffer layouts in SRAM. verpixeld therefore takes the **maximum** of every *visible* canvas (hidden, or opacity below ~0.01, is ignored) and live-switches the panel with firmware 1.7 `livemode` — no reboot. One 14-bit canvas on the wall forces 14-bit for everyone; hide it and a clock-only layout can drop back to 8-bit.

This property is a **host/layout** control (web UI / persisted canvas JSON). Extensions should not override it unless they are a dedicated depth switch. See [verpixeld](https://github.com/Jan1503/verpixeld) for the switch sequence and [PixPlane](https://github.com/Jan1503/pixplane) `SetColorModeLiveAsync`.

## Layout

```
CanvasManagement/                 compositor (CanvasManager, Canvas)
CanvasManagement.Interfaces/      ICanvas, PixelArt, CanvasText, attributes
CanvasManagement.BdfFontManager/  bitmap font renderer
CanvasManagement.Tests/           xUnit: scale, z-order, pixelate, pixels/brightness
CanvasManagement.WinForms.Demo/   run extensions on a window (no Pi, no panel)
Extensions/                       one project per plugin
Filters/CanvasManagement.Filters/ all stock filters in one assembly
Fonts/                            redistributable BDF set — see Fonts/NOTICE.md
docs/EXTENSIONS.md
docs/FILTERS.md
deploy.ps1                        publish verpixeld + plugins + fonts
```

Expected siblings (same parent folder):

| Folder | Repo |
|--------|------|
| `verpixeld/` | [Jan1503/verpixeld](https://github.com/Jan1503/verpixeld) |
| `pixplane/` | [Jan1503/pixplane](https://github.com/Jan1503/pixplane) |
| `pixtone/` | [Jan1503/pixtone](https://github.com/Jan1503/pixtone) |

Clone this tree as **`CanvasManagement`** (PascalCase). verpixeld’s project reference is `../CanvasManagement/...`. On Linux:

```bash
git clone https://github.com/Jan1503/canvasmanagement.git CanvasManagement
```

## Build

```powershell
dotnet build CanvasManagement.sln -c Release
```

Target framework is **net10.0**. SkiaSharp is pinned to **3.116.1** in `Directory.Packages.props` (3.119.x is missing Raspberry Pi native assets). Do not bump it.

```powershell
dotnet test CanvasManagement.sln
```

### Try an extension without hardware

```powershell
dotnet run --project CanvasManagement.WinForms.Demo -c Release
```

### Deploy with verpixeld (Raspberry Pi / panel host)

From this folder:

```powershell
./deploy.ps1 -Configuration Release -Rid linux-arm64
```

That publishes both verpixeld programs (orchestrator and wall) into one folder, copies every extension DLL into `deploy/Extensions/<name>/`, filters into `deploy/Filters/`, and BDFs into `deploy/Fonts/`. Copy `deploy/` to the device (keep the device’s `appsettings.json` and `server.pfx`).

Plugin load paths at runtime (next to `verpixeld.dll`):

- Extensions: `Extensions/**/*.dll`
- Filters: `Filters/**/*.dll`

Plugin DLLs are loaded from a memory copy into a collectible load context, so the files on disk are **not locked**. After copying a new `Extensions/` or `Filters/` DLL, Settings → Plugins → **Reload plugins** (or `POST /api/plugins/reload`) unloads the old types, loads the new ones, and restores running canvases/filters. A process restart is still required if `CanvasManagement.Interfaces` / SkiaSharp / the host itself changed, or if a native plugin (VLC, FFmpeg) pins the old context.

## How plugins are discovered

| | Extensions | Filters |
|---|------------|---------|
| Marker | `[ExtensionInfo(...)]` on the class | `ICanvasFilter` (+ `[FilterInfo]` for the UI) |
| Constructor | `(ICanvas canvas)` — may be `internal` | parameterless |
| UI parameters | `[ExtensionParameter]` on properties | `[FilterParameter]` on properties |
| Icon | 48×48 SVG, `EmbeddedResource`, `IconResourceName = "foo.svg"` | same |
| When it runs | `Start()` / `Stop()` on a canvas | `Apply(bitmap)` every composed frame |

An extension can bring its own setup page (`ExtensionInfo.SetupPage`, files embedded under `Web/`) for settings a form cannot hold; the host serves it and offers a "Set up…" button.

Details, templates and a checklist: [docs/EXTENSIONS.md](docs/EXTENSIONS.md) and [docs/FILTERS.md](docs/FILTERS.md).

## Stock extensions (overview)

Clocks: Analog (14 styles), Digital, Binary, Flip, Word, Tetris Clock.  
Content: Weather, News Ticker, Now Playing, Home Assistant (sensor, grid, graph, energy, weather, now-playing, climate, waste, departures, **dashboard**), Advertising, Slideshow, Scroll text, GIF, YouTube, VLC, Trailers, **Scene Clips** (endless scenes from short generated clips, see [tools/SceneClips](tools/SceneClips/README.md)), Audio, Network Stream (TPM2.NET), LAV1.  
Visuals: Starfield, Night Sky, Day/Night Terminator, Aquarium, Fireplace, Lava Lamp, Plasma, Fireworks, Matrix Rain, Falling Sand, Game of Life, Arena screensaver.  
Cameras: **House View** (several RTSP/HTTP cameras, lens straightened, cropped, as a moving band or grid; neighbouring cameras joined on its own setup page).  
Games (original SkiaSharp, 1:1 pixel art, playable from Studio): Pac-Man, Snake, Pong, Space Invaders, Dino Runner, Flappy Bird, **Tetris**, **Pixel Plumber**, **Street Crosser**, **Rainbow Breakout**, **Bubble Pop**, **Bomber Maze**, **Fruit Fall**, **Turbo Kart GP** (Mode-7 kart racer: 8 themed tracks in 2 cups, Grand Prix with points and podium, CPU rivals, items, drift boosts, configurable laps, optional race audio). AutoPilot until the first Studio key; gamepads work via the browser Gamepad API; `KeyboardShortcut` on **Controls** methods.

## Stock filters (overview)

Image: Blur, Pixelate, Grain, Vignette, Scanline, Oil painting, Ink sketch, Cel shading, Comic.  
Overlays: Matrix rain / overlay / transform, Neo Code Vision, Weather overlay.  
Seasonal: Christmas, Halloween, Valentine, New Year.

## Fonts

`Fonts/` ships X11 misc-fixed (public domain), TeX Gyre Adventor (GUST), and the Adobe/DEC `helvR12` BDF (redistributable with the notice in the file). See [Fonts/NOTICE.md](Fonts/NOTICE.md).

Private / non-redistributable files (Quake III logo & font, Webcomic Whore, Disney-named script) are **gitignored** and must not be added.

## License

MIT for the C# framework. See [LICENSE](LICENSE).

Turbo Kart’s clips are not MIT. Most are CC0. The tire skid is CC-BY 3.0 and stays under that license: keep [the credit](Extensions/CanvasManagement.Extension.TurboKart/Audio/CREDITS.txt) with any copy, including the author’s name, the title, the license, and the note that the file was resampled.

- LibVLCSharp (VLC player) is LGPL; VLC native libs are a **runtime** dependency, not in this repo.
- verpixeld as a combined application is **GPL-3.0-or-later** because of rpi-rgb-led-matrix and YouTubeMusicAPI.

Fan-style extensions are not affiliated with trademark owners. The Arena screensaver ships original placeholder art only.
