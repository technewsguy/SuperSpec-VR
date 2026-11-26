# SuperSpec-VR

An unofficial VR mod for **SuperSpec Rallycross** (Steam, PC). Race from behind your car or from the driver's seat,
in stereo 3D, with free head tracking.

> Early test version. It is playable, but expect rough edges. Please report what you find (see Feedback below).

SuperSpec Rallycross has no VR support of its own. This mod loads into the game through BepInEx, draws every frame
for both eyes from your tracked head, and sends the images to SteamVR:

- **Three race cameras**, switched with one button:
  - **Far chase** and **near chase**: the camera follows behind your car and swings round smoothly as it turns. Your
    head moves freely, 1:1, so looking around never drags the world with you.
  - **Windscreen**: you sit in the driver's seat. The mod builds a rallycross interior around you: a bucket seat with
    harness, a steering wheel that turns with your steering, speed and rev gauges, and a roll cage. The car shakes
    around you (a little), while your view stays steady.
- **The HUD moves into the cockpit** in windscreen view. The track map is on a GPS screen in the middle of the dash,
  the race positions sit on the passenger side, the lap timer box is where a car stereo would be, and notifications
  appear across the top of the windscreen.
- **Menus and the race HUD** float on a panel in front of you (no double vision). In the chase views the HUD's corner
  pieces are spread a little wider so they don't cover the track.
- **Shadows at 90 fps**: small props (grass, stones, flowers) stop casting shadows nobody would notice. That removes
  about 40% of the shadow casters, enough to keep shadows on at 90 fps.
- **One-click installer.** Afterwards you play from Steam's normal **SuperSpec Rallycross** entry, which also shows
  under **VR** in the SteamVR library. The game's own files are never changed.

Tested with a PlayStation 4 controller on a Bigscreen Beyond (RX 6600 XT, steady 90 fps). Other SteamVR headsets
should work but are untested. Motion controllers have default bindings (Index, Touch, Vive wands) but a gamepad is the
way to drive.

## Requirements

- SuperSpec Rallycross (Steam), on Windows, or on Linux through Proton (untested)
- SteamVR and a VR headset
- A gamepad (recommended) or motion controllers
- Internet on the first start (BepInEx downloads Unity's base libraries once)

## Install

### Windows

1. Download `SuperSpec-VR-Setup-v*.exe` from [Releases](../../releases).
2. Close the game and double-click the installer. It finds SuperSpec Rallycross in your Steam libraries (or use
   **Browse...**) and installs with one click. If Windows SmartScreen warns about an unknown app, click
   **More info > Run anyway**.
3. If Steam is open, the installer offers to restart it so the game shows up in SteamVR's **VR** library tab. If you
   say no, it's listed the next time Steam closes.
4. Play **SuperSpec Rallycross** from Steam, on the desktop or in the headset. It starts in VR and starts SteamVR if
   needed. **The first start takes a minute or two** with no window while BepInEx prepares the game; later starts are
   normal.

The installer adds the BepInEx 6 mod loader and the mod to the game folder (`winhttp.dll`, `doorstop_config.ini`,
`BepInEx\`, `dotnet\`).

**Uninstall:** run **SuperSpec-VR Uninstall.exe** in the game folder (or the setup exe again and click **Uninstall**).
It removes everything the mod added, including BepInEx unless other BepInEx mods are installed. Setting
`EnableVR = false` in the config (below) plays the normal flat game without uninstalling.

### Linux / Steam Deck (untested)

1. In Steam, right-click **SuperSpec Rallycross > Properties > Compatibility**, tick **Force the use of a specific
   Steam Play compatibility tool**, and pick Proton.
2. Add the downloaded `SuperSpec-VR-Setup-v*.exe` to Steam with **Add a Non-Steam Game**, set it to Proton the same
   way, and start it from Steam. It finds the game in your Linux Steam libraries.
3. Set the game's **Launch Options** to (the installer has a **Copy launch option** button):
   ```
   WINEDLLOVERRIDES="winhttp=n,b" %command%
   ```

SteamVR for Linux is needed. The VR library tab listing is Windows only.

### With UniGetUI or Scoop

SuperSpec-VR is in the [scoop-vr-mods](https://github.com/technewsguy/scoop-vr-mods) bucket
(`scoop install vrmods/superspec-vr`, or through UniGetUI). It runs the same installer silently; uninstalling the
package removes the mod.

### Command line

`SuperSpec-VR-Setup.exe /S` installs silently (log in `%TEMP%\ssvr-setup.log`). Add `/UNINSTALL` to remove the mod,
and `/GAMEDIR="<folder with SuperSpec Rallycross.exe>"` if the game isn't found.

## Controls

The game's own controls are unchanged. The mod adds:

| Gamepad | Motion controllers | Keyboard | Action |
|---|---|---|---|
| Y / Triangle | Left A / X | C | Switch camera: far chase > near chase > windscreen |
| Right stick click (R3) | Right stick click | F8 | Recenter the view |
| Right stick | Right stick | | Chase views: up/down = closer/farther, left/right = lower/higher (saved) |
| | | F12 | Save a screenshot of both eyes to `BepInEx\ssvr_shots` |

Sit the way you want to drive and press recenter; switching into the windscreen view also recenters. The windscreen
seat is fixed (the stick doesn't move it), so the cockpit always lines up.

With motion controllers: left stick steers, right trigger accelerates, left trigger brakes, right A/B accept/back,
left B pauses. Bindings can be changed in SteamVR's controller settings.

## Settings

Edit `BepInEx\config\superspecvr.mod.cfg` in the game folder (created on the first start). The useful ones:

| Setting | Default | |
|---|---|---|
| `[View] CameraView` | 0 | Camera at the start: 0 far chase, 1 near chase, 2 windscreen |
| `[View] ChaseDistance` / `ChaseHeight` | 6 / 2.5 | Far chase camera position (the right stick changes these) |
| `[View] NearDistance` / `NearHeight` | 7 / 2.8 | Near chase camera position |
| `[View] ChaseTurnSpeed` | 3 | How quickly the chase camera swings round after the car |
| `[View] HoodForward` / `HoodHeight` / `HoodSide` | -0.04 / 0.69 / -0.33 | Driver's seat position |
| `[View] CockpitShake` | 0.25 | How much of the car's shake you see from inside (0 = none, 1 = the game's) |
| `[Graphics] RenderScale` | 0.7 | Eye resolution relative to SteamVR's recommendation (lower = faster) |
| `[Graphics] ChaseShadows` | true | Shadows in the headset |
| `[Graphics] ShadowMinSize` | 1.5 | Objects smaller than this stop casting shadows (0 = the game's shadows) |
| `[UI] HudSpread` | 1.4 | How far the HUD's corner pieces sit from the middle in chase views |
| `[General] EnableVR` | true | false = the normal flat game |

Comfort: anything below 90 fps makes the world swim in the headset. If that happens, lower `RenderScale` first, then
turn `ChaseShadows` off.

## Known limits

- The cockpit and roll cage are fitted to the default car (the beetle). Other cars use the same interior, which may
  not line up perfectly with their windows and pillars.
- The cars' side mirrors don't reflect anything yet.
- The desktop window shows the left eye during races (the game's own camera would halve the frame rate).

## Feedback

Please open an [issue](../../issues) with:

- what happened and what you expected, and where in the game,
- your headset, controller and graphics card,
- `BepInEx\LogOutput.log` from the game folder, and an F12 screenshot if it is something you can see.

## Building from source

1. `fetch-deps.ps1` downloads BepInEx 6.0.0-be.793 (IL2CPP) and `openvr_api.dll` into `deps\`.
2. Install that BepInEx into a copy of the game and start it once (this generates `BepInEx\interop`, which the plugin
   compiles against).
3. `build.ps1 -GameDir "<that copy>" [-Deploy]` builds `build\SuperSpecVR.dll` and `build\SuperSpec-VR-Setup.exe`
   (.NET 6 SDK for the plugin; the installer uses the C# compiler that comes with Windows).
4. `make-release.ps1` makes the release files in `dist\`.

## Disclaimer

Fan-made and unofficial. Not affiliated with or endorsed by the makers of SuperSpec Rallycross. You need your own copy
of the game; this repository contains no game code or assets.

## License

MIT for this mod's code (see `LICENSE`). Third-party components: see `THIRD_PARTY.md`.
