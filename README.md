<p align="center"><img src="assets/icon.png" width="112" height="112" alt="Virtual Desktop Unlock icon" /></p>

# Virtual Desktop Unlock

**v0.4.4-alpha** · Windows x64 · Unofficial · MIT

Custom VR programs can launch through VDXR (default) or SteamVR. Choose **Launch via** when adding a program; VDXR requires OpenXR support.

An unofficial program for extending Virtual Desktop Streaming through Windows components; the headset client requires no modification. Add custom Steam games, including games that use third-party VR mods, to Virtual Desktop's actual headset Games tab using the optional runtime helper. The desktop companion app organizes your installed Steam games, saves selections for the helper, and provides optional headset-specific bitrate ceilings. There is also an option to set application launch presets, such as for FPS, quality, and FOV tangent.

> The application has only been tested on the Quest 3. The Quest client may differ from the versions for Pico 4, Galaxy XR (Android XR), HTC Vive Focus 3, etc., so this mod might not function correctly on those devices. Additionally, the mod is still under development and may contain bugs.

![Virtual Desktop headset Games panel showing custom Steam games](screenshots/0.3.4/VirtualDesktop.Android-20261124-235742.jpg)

## Unlock features

| Feature | Description |
|---|---|
| Third-party games | Adds custom Steam IDs to Streamer's game discovery. There is also an option to add games from [Venture](https://github.com/Villagers654/Venture) to the Oculus Games category (this feature has not yet been tested on the Pico 4). Add a VR `.exe` with an optional PNG or JPEG cover. Without a cover, a title card uses the executable's icon and program name. |
| Game launch presets | Allows you to set custom launch parameters, such as FPS, quality, FOV tangent, VDXR render resolution, sharpening and gamma. These settings are applied before the game launches. Once the game is closed, the settings revert to their original values ​​as configured in VD. |
| Unlimited bitrate | Allows you to set your own bitrate limit for Wi-Fi or USB connections, though there is no guarantee that the stream will work correctly. This is an experimental feature. |
| Remap Buttons | Key binding modifications for SteamVR and OpenXR games at the streamer level. |
| Monitoring | View FPS, measured video payload bitrate, battery, and latency graphs with hover readings and averages. Samples are collected every second while Monitoring is open or a Monitoring overlay is enabled, with a rolling two-hour history and four time ranges. |
| Overlays (experimental) | Display a monitor, window, or Monitoring panel inside x64 OpenXR games using Direct3D 11/12. Anchor it to the headset, either controller, or the play-area floor center, with independent position/rotation offsets and panel widths. Choose a capture rate of 1–30 FPS (default 1) and optionally show the panel only within the selected angle (15° by default) of headset viewing direction.|
| Offset Controllers | Modify the controller offset for position and rotation |
| Organize Screenshots | Naming screenshots based on the game title, date, and time |

## Download and run

Download **Virtual Desktop Unlock Installer.exe** from [Releases](https://github.com/ShadowManXR/VirtualDesktop-Unlock/releases). Disconnect the headset, run the installer, and approve Windows administrator access.

The single installer includes the desktop app, .NET 10 desktop runtime, runtime helper and compatibility analyzer. It finds Streamer through the installed location, running process or registry and supports browsing to a custom folder. It analyzes metadata, normalized method bodies, and managed/native dependencies before installing the integration. A generated SHA-256/MVID-bound profile maps the helper to that specific binary. The signed Streamer executable remains unchanged.

The app installs in `%ProgramFiles%\Virtual Desktop Unlock` with a Start menu shortcut and an entry in Windows **Settings → Apps → Installed apps**. After installation, **Create a desktop shortcut** and **Launch Virtual Desktop Unlock** are selected by default; click **Finish** to apply them. Windows **Uninstall** removes the app, its shortcuts, and managed Streamer integration while keeping saved settings and presets. Installed app library state is kept in `%APPDATA%\Virtual Desktop Unlock`; other existing preferences are preserved. Running an installer again updates or repairs the app and integration. From the installed app, the integration link invokes the same installer with `--integration-only`. To remove only the integration, run the same installer with `--uninstall`.

Launch the Virtual Desktop Unlock program; you can then close the window, as the application will remain in the system tray. For its features to be available, the program must be running in the background; to ensure this, select the option in the application settings to have it launch automatically when Windows starts.

> [!WARNING]
> This add-on only works with a current, licensed version of Virtual Desktop.

## Troubleshooting

Compatibility analysis is saved to `%ProgramData%\Virtual Desktop Unlock\compatibility-report.txt`. The desktop app writes startup events, library scan warnings, and exception details to `%LOCALAPPDATA%\Virtual Desktop Unlock\Logs\app.log`. It keeps the previous log as `app.log.1`. Streamer helper and installer errors are recorded in `%ProgramData%\Virtual Desktop\LibraryOverrides.log` and `%ProgramData%\Virtual Desktop Unlock\installer.log`.

## Future plans

| Feature | Description |
|---|---|
| FOV Tangent Fill-Reconstruct | The FOV tangent sets reduced rendering dimensions, which results in the appearance of black areas; these can be filled using various methods, such as gradients, blurring, or mirroring. |
| Anti-drift stick | Handle stick presses when a finger is resting on the stick, by leveraging the ability to detect finger contact with the stick. A partial solution. |
| Configuring foveated streaming | The ability to adjust the sharpness percentage for a given area, as well as the boundaries of the central zone and the curve that determines the reduction in sampling density. |
| Fix Dongle Wi-Fi | Add the ability to connect to a PC via a USB or PCIe Wi-Fi adapter. |
| Custom VR environments | Upload your own VR environments |
| Fix Screenshot Issue | Removing edge blur and black bars at low tangent FOV |
| Gamma adaptation | Use gamma for dark scenes, or conversely, for light scenes |

## Screenshots

**Game library**

![Main window showing the Steam games and VD cache games lists](screenshots/0.4.0/Screenshot%202026-12-01%20171549.png)

**Bitrate profiles**

![Quest 3 Wi-Fi bitrate profile with limits for H.264, H.265, and AV1](screenshots/0.3.9/Screenshot%202026-11-28%20175642.png)

**Launch preset**

![Forefront launch preset with quality, FPS, FOV tangent, render resolution, and sharpening controls](screenshots/0.3.4/Screenshot%202026-11-24%20214636.png)

**Scan details**

![Forefront scan results showing advertised OpenVR and OpenXR support and the last observed VDXR runtime](screenshots/0.3.4/Screenshot%202026-11-24%20214714.png)

**Monitoring**

![Monitoring](screenshots/0.3.4/Screenshot%202026-11-24%20213240.png)

**Monitoring in OpenXR game**

![Monitoring](screenshots/0.4.0/VirtualDesktop.Android-20261201-154018.jpg)

## Build

Install the .NET 10 SDK on Windows x64. The build also uses the .NET Framework C# compiler and WPF reference assemblies supplied with Windows. The app has no third-party NuGet dependencies.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The build downloads official Microsoft runtime packs from NuGet, runs the companion UI/storage tests and an AppDomain-manager loading test, then creates `Virtual Desktop Unlock Installer.exe` and its SHA-256 checksum in `artifacts/dist/`. The app payload is self-contained: users do not need the .NET SDK or a separate .NET 10 Desktop Runtime installation. For the additional delayed-initialization test against your own supported Streamer installation:

```powershell
.\build.ps1 -StreamerPath 'C:\Program Files\Virtual Desktop Streamer\VirtualDesktop.Streamer.exe'
```

That test uses an isolated configuration directory and does not launch a VR game or install the integration. A build never changes your current Streamer installation.

The MIT license applies to this project's original code. The icon incorporates Virtual Desktop branding; see [artwork attribution](assets/README.md). Install Virtual Desktop and Steam separately from their official sources.

Controller offsets: select a game in **VD cache games**, then click **Controllers**. Configure per-game left/right position (meters) and rotation (degrees). Experimental Streamer-level support for SteamVR/OpenVR and VDXR/OpenXR, disabled by default. Update the Streamer integration and restart Streamer after upgrading, then save a preset and launch the game through Virtual Desktop. The OpenXR layer does not apply controller offsets.

Screenshot names: **Settings → Use game names for screenshots** is enabled by default. Launch a game from VD’s Games tab. VD screenshots saved by Streamer use a safe lowercase game prefix, such as `forefront-20261203-123456.jpg`, retaining the timestamp, extension and screenshot folder. You can disable it in Settings. Existing files are not renamed. Delayed transfers use saved game-session history (up to 90 days / 2,000 sessions); unknown or ambiguous sessions keep the original name. Keep the headset and PC clocks/time zones aligned. Update the Streamer integration after upgrading.

Screenshot cropping: **Settings → Crop screenshot bars and low-quality edges** is enabled by default and independent of game-name filenames. It trims detected black borders and strongly smeared peripheral bands from new VD JPEG/PNG screenshots. It does not stretch images or recover discarded detail; dimensions and aspect ratio may change. Uncertain automatic edges remain unchanged, but a fixed extra 5% of the original image width is always trimmed from the left while cropping is enabled (including at 100% FOV tangent). The exact original is saved in an **Originals** subfolder before any cropped image is written. Cropped JPEGs are re-encoded at quality 95; PNG crops are lossless. This needs the updated Streamer integration.

## Disclaimer

All rights in Virtual Desktop belong to its creators and respective rights holders.

We respectfully ask the creators of Virtual Desktop to allow this unofficial add-on to remain available. Its sole purpose is to improve the Virtual Desktop experience by adding optional features. We would welcome seeing these features implemented officially in Virtual Desktop.

If the rights holders ask, we will stop development and remove this repository.
