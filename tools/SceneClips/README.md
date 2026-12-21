# Scene Clips

Endless footage for a wall from a few fixed camera places: a pond, a meadow, a feeding place. Each place has one resting
picture, and every clip there starts and ends on it, so clips of a place follow each other without a cut. The
**Scene Clips** extension plays them; this tool makes them.

The clips are computed by a GPU gateway (the gpu-gateway service) with two recipes: `text-to-image` for
the resting pictures and `loop-video` for the clips. Its examples contain both.

## Start

```powershell
dotnet run --project tools/SceneClips -c Release -- D:\SceneClips
```

Without a folder the tool uses `%LOCALAPPDATA%\SceneClips`. It refuses a folder inside a git checkout,
because the folder holds the gateway key and every generated picture and clip. The folder is created
with two files to fill in:

| File | Contents |
|---|---|
| `settings.json` | `gateway_url`, `gateway_key` (a key with the two recipes and at most `batch`), `publish_folder` (where the wall reads; in JSON write `D:/Clips` or `D:\\Clips`), wall size |
| `scenes.json` | the places, their resting picture, and what happens there; the example is about capybaras |

Then open http://localhost:5090. The page is only reachable from this computer.

## Work

1. **Order pictures** for a place and pick the best as its resting picture. Pictures take seconds.
2. **Order missing clips.** Each action is ordered as often as `count` says. Clips take minutes each, so this is work for a
   night; the tool may be closed meanwhile, the jobs wait in the gateway. Collected results land in `clips/`.
3. **Keep** or **Discard** each clip. Ordering again replaces only the discarded ones.
4. **Publish kept clips** writes every kept clip in wall size into `publish_folder`, the full-size masters into
   `masters/` below it, and `clips.json`. Clips discarded later are removed on the next publish.

## On the wall

Add the **Scene Clips** extension and set its directory to the publish folder as the host sees it. The camera stays at
one place for a few minutes (`Minutes per Place`), then cuts to another. At a place every clip is shown once before any
comes again; highlights come late in such a round and never twice in a row. The host needs ffmpeg, as for Trailers.

## Prompts

- Describe the resting picture so that an animal can leave it and come back: one clear pose, nothing about to happen.
- Every clip prompt gets `clip_style` appended, which asks for a still camera and the same pose at the end. The model
  follows that mostly, not always; such clips are what Discard is for.
- `mood` is `calm`, `funny` or `highlight`. How often a mood is seen depends on how many clips of it you keep.
