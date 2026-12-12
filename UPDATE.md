# Updating verpixeld on a Raspberry Pi

For a Pi that runs verpixeld itself. First installation: [Raspberry Pi setup](https://github.com/Jan1503/verpixeld/blob/main/docs/RASPBERRY_PI_SETUP.md).
A Pi that only runs the [verpixeld receiver](https://github.com/Jan1503/verpixeld-receiver) needs none of this: update the host, and the receiver with `git pull && make && sudo make install`.

Targets .NET 10. Run all Pi commands over SSH. Replace `<pi>` with the host/IP.

## 0. Back up settings and data
```bash
cd ~/verpixeld && tar czf ~/verpixeld-backup.tgz --ignore-failed-read appsettings.json server.pfx Config Data
```

## 1. System upgrade (Pi)
```bash
sudo apt update && sudo apt full-upgrade -y
sudo apt install -y vlc                 # libVLC, only for the VLC player extension
sudo reboot                              # if kernel/firmware updated
```
FFmpeg: the packaged one has no SMB support. If you use network shares, keep or rebuild your own, see
[FFmpeg with SMB and PulseAudio](https://github.com/Jan1503/verpixeld/blob/main/docs/FFMPEG_SMB.md).
After a system upgrade check that it still starts: `ffmpeg -version`.

## 2. .NET 10 ASP.NET Core runtime (Pi, arm64)
App is framework-dependent, so it needs the runtime (not the SDK).
```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o dotnet-install.sh
chmod +x dotnet-install.sh
# Installs Microsoft.AspNetCore.App and Microsoft.NETCore.App 10.0 (arm64), next to older versions
sudo ./dotnet-install.sh --channel 10.0 --runtime aspnetcore --install-dir /opt/dotnet
/opt/dotnet/dotnet --list-runtimes                   # expect Microsoft.AspNetCore.App 10.x
```

## 3. yt-dlp (static binary; apt version is too old)
```bash
sudo apt remove -y yt-dlp
sudo wget https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp_linux_aarch64 -O /usr/local/bin/yt-dlp
sudo chmod a+rx /usr/local/bin/yt-dlp
hash -r
yt-dlp --version                         # expect 2026.x
```

## 4. Build & deploy (Windows dev machine)
```powershell
./deploy.ps1 -Configuration Release -Rid linux-arm64 -FontsSource ./Fonts
```
Stop the service, then copy from a shell that has rsync (Linux, macOS, WSL):
```bash
ssh pi@<pi> "sudo systemctl stop rgbdisplay"
rsync -av --exclude /appsettings.json deploy/ pi@<pi>:/home/pi/verpixeld/
```
**Do not add `--delete`** without excluding `/Config`, `/Data`, `/Media`, `/Images`, `/appsettings.json`, `/server.pfx`
and `/librgbmatrix.so.1`: they are in the same folder and would be gone.

`deploy/` already contains verpixeld (`verpixeld.dll` and the `verpixeld.Wall.dll` it starts), all Extensions/, Filters/, and Fonts/ (BDF).

## 5. Fonts (Pi)
`deploy/Fonts/*.bdf` are copied by step 4. Verify:
```bash
ls ~/verpixeld/Fonts/*.bdf
```
deploy.ps1 warns if any BDF has mismatched STARTCHAR/ENDCHAR (corrupt).

## 6. Config (Pi) — keep your appsettings.json
`WebServer` (ports, certificate) is read from `~/verpixeld/appsettings.json` at every start. `Matrix`, `HomeAssistant` and
the other sections are read once: the first start of a version from 2026-12-12 or later copies them, `Config/` and `Data/`
to `Data/Walls/<id>/`, where the settings of the wall are from then on. The old files stay as they are.

## 7. Native deps (only if missing)
- `librgbmatrix.so.1` — built from rpi-rgb-led-matrix (required).
- `libbass.so` — only for the Audio Player extension.

## 7a. Material Design Icons (optional — real HA icons)
The Home Assistant extensions render proper MDI glyphs if the webfont + its name→codepoint map are present
in `Fonts/`; otherwise they fall back to the built-in drawn icons. Use the **same MDI version** for both files.
```bash
cd /home/pi/verpixeld/Fonts          # (or your -FontsSource folder before deploy)
VER=7.4.47
wget -O materialdesignicons-webfont.ttf "https://cdn.jsdelivr.net/npm/@mdi/font@${VER}/fonts/materialdesignicons-webfont.ttf"
wget -O meta.json                        "https://cdn.jsdelivr.net/npm/@mdi/svg@${VER}/meta.json"
sudo systemctl restart rgbdisplay
```
- Files recognised: `materialdesignicons-webfont.ttf` + `meta.json` (or `mdi-meta.json`).
- `deploy.ps1` auto-copies these from `-FontsSource` into `deploy/Fonts/` if present.
- On startup the log shows `[MDI] Loaded N icon names …` (N ≈ 7000) when enabled.

## 8. Restart & verify
```bash
sudo systemctl restart rgbdisplay
sudo systemctl status rgbdisplay
sudo journalctl -u rgbdisplay -f        # watch logs
```
Checks:
- Web UI loads; default layout auto-loads on startup.
- `curl http://<pi>:5000/api/homeassistant/status` → `connected: true`.
- `curl "http://<pi>:5000/api/homeassistant/entities?q=temp"` lists entities.
