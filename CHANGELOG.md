# Changelog

## 0.4.4-alpha — 2026-12-04

- Added a Launch via selector when adding a custom VR executable: VDXR (default) or SteamVR. The choice is saved per application and applied through Streamer before the game process starts.
- Existing custom entries without a saved runtime default to VDXR. VDXR requires an OpenXR-compatible application; game-specific launch arguments remain available.

## 0.4.3-alpha — 2026-12-03

- Added screenshot cropping for detected black bars and strongly smeared peripheral bands; enabled by default with a separate Settings checkbox.
- Saves untouched images in the screenshot folder’s Originals subfolder before saving a cropped image. Uncertain automatic edges remain unchanged; cropping also trims a fixed extra 5% of original width from the left, including at 100% FOV tangent, and never stretches the result.


## 0.4.2-alpha — 2026-12-03

- Removed Fovea Size from Settings and stopped applying legacy fovea overrides.
- Added optional game names for VD screenshots, enabled by default. Preserves capture timestamps, image extensions, and the configured screenshot folder.
- Uses recorded game sessions for delayed transfers and creates unique filenames without overwriting existing screenshots.


## 0.4.1-alpha — 2026-12-02

- Added per-game left/right controller position and rotation offsets through the Controllers window.
- Applies controller-local transforms in Streamer’s shared tracking publisher for SteamVR and VDXR; disabled by default.


## 0.4.0-alpha — 2026-12-01

- Add overlay Fade (opacity), adjustable from 0.00 (transparent) to 1.00 (fully visible, default), with persistent settings and source-alpha composition over the game.

- Replace GDI window capture with Windows Graphics Capture to support accelerated and occluded windows. Recreate capture when switching sources, handle resize/close/minimize explicitly, and report capture errors in the settings status and app log. Keep desktop capture independent of the game layer.
- Update hand defaults: Left hand roll −120°; both hand panels 0.4 m wide.

- Add a play-area-center overlay anchor using OpenXR STAGE space and save placement separately for each anchor. Default Headset to Z −1 m and width 1 m; Left hand to yaw −90°, roll −120°, width 0.4 m; Right hand to yaw 90°, roll 120°, width 0.4 m. Preserve existing custom placement.

- Move the remove/restore bitrate-limit button into Bitrate profiles. Highlight Overlays, Bitrate profiles and Monitoring in green while their corresponding features are enabled or collecting; restore the standard button color when inactive.

- Add a configurable overlay capture rate (1–30 FPS, default 1 FPS) and optional look-to-show visibility within the selected angle (15° by default) of the panel center, using headset direction. Keep capture cadence independent of tracking, visibility checks and the host heartbeat.

- Add an opt-in Overlays window beside the bitrate controls, with Display, Window and Monitoring sources, headset/left-controller/right-controller anchors, position and rotation offsets, and panel width.
- Add an experimental x64 OpenXR API layer for Direct3D 11 and 12. Capture runs locally at the selected rate while VD Unlock is running; placement follows OpenXR tracking at the game's frame rate. Install the layer in the architecture-specific 64-bit machine registry and a protected application directory on first activation, with administrator approval. The layer stays passive when the feature is disabled or VD Unlock is closed.
- Share the one-second telemetry collector between the Monitoring window and an active Monitoring overlay. Collection stops when neither needs it.
- Package the native layer in the unified installer and remove its machine and legacy per-user registrations during app removal. Add bounded renderer diagnostics to overlay-layer.log.
- Fix the initial overlay registration blocking 32-bit OpenXR startup, negotiate compatible OpenXR 1.0/1.1 API versions, and log negotiation, instance creation, dispatch failures, and session creation. Migrate the old shared per-user registration automatically.


## 0.3.9-alpha — 2026-11-28

- Add an optional launch argument string when adding a third-party VR executable, with a context-menu editor for existing entries in either game list.
- Preserve arguments across library selection changes and pass them through the custom-game supervisor without shell interpretation, retaining quoted values and Unicode. Existing entries default to empty arguments.

## 0.3.8-alpha — 2026-11-28

- Fix integration updates launched beside the bundled .NET runtime by resolving Streamer metadata against Windows .NET Framework libraries before application-directory probing. Log preflight errors to installer-bootstrap.log.

- Default the monitor bitrate control to 200 Mbps while preserving existing saved values and the opt-in override.
- Add an optional monitor-stream bitrate limit in Bitrate profiles, saved separately per headset and Wi-Fi/Ethernet profile. The total is shared across streamed monitors and stays disabled by default.
- Update the Streamer Helper to 0.3.8.0 with a verified desktop bitrate ceiling hook and live desktop-change notifications, while retaining slider scaling and network bandwidth limiting.

## 0.3.7-alpha — 2026-11-26

- Show a responsive installation progress window during compatibility analysis, Streamer integration, file copying, and app registration.

- Add checked completion options for a desktop shortcut and app launch, plus Windows Installed apps registration and removal of the application and integration while preserving preferences.

- Fix installation over a running elevated Streamer: query executable paths through the Windows API, wait for file locks to clear, and replace/roll back integration files atomically. Report lock owners instead of silently skipping inaccessible processes.

- Distribute one self-contained Virtual Desktop Unlock Installer.exe for app installation, integration updates, repair, and integration removal.
- Detect nondefault Streamer paths and analyze managed/native dependencies, metadata structures and normalized method bodies before installing.
- Resolve internal symbols for compatible Streamer layouts into a hash/MVID-bound profile, revalidated by the helper at runtime. Cover both signed 1.34.25 builds; reject missing or ambiguous hooks.
- Preserve integration rollback/service state and user preferences, close older app processes during upgrades, and add a Start menu shortcut.

## 0.3.6-alpha — 2026-11-25

- Add an optional per-game gamma launch override (0.50–2.00, neutral 1.00), applied before launch and restored after exit while preserving manual changes.

## 0.3.5-alpha — 2026-11-25

- Add padding inside the search field and use the English placeholder "games or Steam app ID…".
- Move the author credit to the About window beside Close and add a Show logs button beside Done in Settings.
- Restore third-party VR selections from the shared catalog when reopening the app or switching builds, and update those selections only when games are explicitly added to or removed from VR.

## 0.3.4-alpha — 2026-11-24

- Add Monitoring beside the bitrate controls, with FPS, measured video bitrate, and headset battery graphs.
- Collect one sample per second only while the Monitoring window is open and retain up to two hours in memory.
- Switch the graph time range between 1 minute, 5 minutes, 30 minutes, and 2 hours.
- Show red sample values when hovering over monitoring graphs and averages for the selected time range in each graph's upper-right corner.
- Open Monitoring directly from the system tray menu, including while the main window is hidden.
- Add a latency chart with Total, Game render time, and Encoding time series, per-series averages, and red hover readings.
- Pause and restore the Virtual Desktop background service during integration maintenance to prevent Streamer from restarting and locking the helper DLL during updates.

## 0.3.3-alpha — 2026-11-24

- Open an About window from the application title, with a description, GitHub repository link, and Ko-fi donation link.

## 0.3.2-alpha — 2026-11-24

- Add VR executables with optional cover art from a button below Steam games.
- Generate a cover from the executable icon and program name when artwork is omitted.
- Show custom programs in dark green and offer Delete when they are selected in Steam games.
- Include selected custom programs in Oculus Games through the Streamer helper, independently of Venture.

## 0.3.1-alpha — 2026-11-24

- Show an orange status bar when Virtual Desktop integration is not installed.

## 0.3.0-alpha — 2026-11-13

- Add standalone Streamer Setup with install location detection and a file picker.
- Show integration status and an install link in the main window.
- Expand Fovea Size to 0.05–0.40 and show a restart notice after saving a change.

## 0.2.9 — 2026-11-13

- Adjust the high-detail region for foveated streaming in Settings. The control starts at Virtual Desktop's 0.25 default.

## 0.2.8 — 2026-11-13

- Save separate Wi-Fi and Ethernet bitrate settings per headset and codec. Select the active profile in Bitrate Profiles.
- Use existing bitrate settings as the starting point for both connection profiles.

## 0.2.7 — 2026-11-13

- Enable experimental bitrate overrides for the verified Streamer 1.34.25.0 x64 binary.
- Improve high-DPI sizing in the main window and bitrate profile editor.
- Set Quest 3 defaults to 800 Mbps for H.264 and 222 Mbps each for H.265 and AV1, and explain why the client's bitrate display can differ from the stream.

## 0.2.6 — 2026-11-13

- Show the selected game's advertised and last observed VR APIs in Scan details, with API and runtime versions when available.

## 0.2.5 — 2026-11-13

- Add per-game VDXR button swaps for face buttons, stick clicks, grips, and triggers.
- Preserve analog pressure in grip and trigger swaps.

## 0.2.4 — 2026-11-11

- Scan Venture's default games folder alongside its configured libraries, with one tile per game.
- Add desktop application logging to help diagnose errors.
- Verify that the replacement Streamer loaded the library integration and retry if it exits during restart.

## 0.2.3 — 2026-11-09

- Add optional Venture integration under Oculus Games on verified Streamer 1.34.25.0. It is off by default and applies after a Streamer restart.
- Display original Venture covers, launch completed installations through Venture, and close the game using the tile's X button.

## 0.2.2 — 2026-11-08

- Add optional per-game VDXR render resolution (50–200%) and Additional sharpening (5–100% strength).
- Apply new settings before launch and recover their original values after exit, preserving manual changes independently.
- Keep existing presets unchanged by default and read earlier preset/recovery formats; use format 3 when new overrides are present.
- Enable Additional sharpening directly through its override checkbox, with no separate On/Off checkbox.
- Make the preset editor scroll while keeping Save and Cancel available; localize the new controls in all supported languages.
- Add editor, validation, native forwarding and advanced recovery checks. Forefront launch-and-exit tests confirmed preset application and restoration; VDXR reported 0.500 supersampling with a 50% override.
- Update the app and helper to 0.2.2.

## 0.2.1 — 2026-11-08

- Add optional horizontal and vertical FOV tangent launch presets, from 40% to 100%, disabled by default.
- Apply FOV through Streamer settings before launch and restore each original axis on exit while preserving manual changes.
- Read existing presets and recovery records; use format version 2 when FOV overrides are present.
- Add FOV validation, editor, native forwarding and recovery checks. The user confirmed the Forefront FOV preset works at 70% on both axes with the updated helper.
- Add “by ShadowManXR” to Settings and mark higher bitrate limits as Experimental.
- Update the app and helper to 0.2.1.

## 0.2.0 — 2026-11-08

- Restore the previous FPS and graphics-quality selections after a preset-controlled game exits, preserving manual changes and pending recovery across Streamer restarts or headset reconnects.
- Track game and launcher processes, recover failed launches, and unwind overlapping preset sessions without overwriting manual selections.
- Update the companion app and startup helper to version 0.2.0.

## 0.1.8 — 2026-11-08

- Highlight cached games in blue only when Steam's original metadata identifies them as VR titles; keep custom additions in the normal text color.
- Highlight selected games absent from VD's cache in orange and update their colors automatically as the cache changes.
- Read Steam's local app metadata independently of the helper's forced OpenXR flags, with parser and UI regression checks.
- Add a headset Games panel screenshot to the README.

- Add automatic per-game FPS and graphics-quality launch presets for the verified Streamer 1.34.25.0 / Quest 3 setup.
- Add the selected-game Launch Preset editor with discrete quality and FPS sliders. New presets start disabled; existing saved presets are preserved.
- Remove the Undo and Launch selected buttons.
- Update the companion app and startup helper to version 0.1.8.

## 0.1.7 — 2026-10-23

- Localize the desktop UI into English, Russian, French, German, Spanish, Simplified Chinese, Japanese, Korean, Hindi and Arabic.
- Automatically select the supported Windows display language on first launch, falling back to English, and persist the user's preference separately from other settings.
- Enable the Settings language picker with immediate main-window and dialog updates.
- Translate tray items, tooltips, statuses, counts and application error messages; preserve game titles and codec names.
- Mirror layout for Arabic and size translated action buttons and status columns to fit their captions.
- Add catalog completeness, formatting, detection, persistence, live-picker, direction and layout tests with renders of every language.

## 0.1.6 — 2026-10-23

- Add game-library integration for the verified Streamer 1.34.25.0 binary, retaining support for 1.34.23.0.
- Validate exact executable hashes and use the inspected per-version test-directory fields.
- Apply library selections independently of bitrate support. On 1.34.25.0, report bitrate overrides as unavailable without repeatedly requesting a restart for that limitation.
- Extend installer manifest compatibility and test both Streamer versions. Keep the native bitrate patch restricted to 1.34.23.0.

## 0.1.5 — 2026-10-23

- Fix startup crashes when Windows denies process synchronization access to an already-running Streamer after reboot.
- Detect Streamer through process enumeration and remove unnecessary `HasExited` calls from library and bitrate acknowledgement checks.
- Keep the existing helper 0.1.4.0 and bitrate behavior; upgrading the desktop app does not require reinstalling that helper.

## 0.1.4 — 2026-10-22

- Add main-screen Remove/Restore bitrate limits controls and a functional Settings checkbox.
- Place the bitrate toggle and profile buttons in the top row beside Refresh.
- Add independent headset/codec profiles with the Quest 3 preset: H.264/H.264+ 1000, HEVC/HEVC10 300, AV1/AV110 250 Mbps.
- Extend the x64 startup helper with a verified in-memory bitrate-ceiling redirect, live configuration updates, acknowledgement, and stock fallback on disable or invalid configuration.
- Preserve bitrate slider scaling, automatic network limiting, unconfigured headset limits and original per-view allocation.
- Add isolated server tests for real Streamer calculations and encoder-wrapper forwarding; client-side stream validation remains pending.
- Refresh existing encoder wrappers through the original Streamer forwarding routine when profiles change.
- Add read-only live diagnostics for calculation inputs, encoder targets and NVENC average/maximum bitrate. A 222 Mbps AV1 budget reached native configuration, but actual video traffic above 200 Mbps remains unverified and the headset overlay still showed 200.

## 0.1.3 — 2026-10-22

- Add red (Streamer stopped) and orange (library not loaded) lock variants; switch window and tray icons automatically and show status in the tray tooltip.
- Replace the application and tray artwork with the extracted Streamer monitor icon plus an open-padlock badge.
- Add a system tray icon with Open, Settings, and Exit actions; double-click restores the window.
- Add a persisted Show in system tray setting, enabled by default. Closing the window hides it to the tray while enabled; disabling the setting restores normal close-to-exit behavior.
- Restore the window before removing its tray icon when the setting is disabled.

## 0.1.2 — 2026-10-22

- Add a gear button next to the application title and a Settings window.
- Add an optional current-user Windows startup setting; changes save immediately without administrator permission.
- Show disabled language selection and streaming bitrate-limit removal options for future updates.
- Rename the application to Virtual Desktop Unlock and the right panel to VD cache games; show live Streamer and library status.

## 0.1.1 — 2026-10-22

- Show a clickable restart message only while the saved selection is pending. Restart Streamer with elevation when clicked and verify the live helper before clearing the message; allow retry after failure or cancellation.
- Connect custom additions in the desktop app to the actual Streamer startup helper through a shared XML configuration.
- Preserve RE3 and existing manually added selections, including Gothic 1 Classic.
- Sync Add, Remove, and Undo; show the required Streamer restart/reconnect step in the interface.
- Export all selected games and bypass built-in mod-file checks for explicit selections; preserve unselected exceptions and native detection. Reject invalid XML without changing the original table.
- Add regression coverage for Gothic + RE3, empty selections, unsafe XML, and UI-to-helper synchronization.

## 0.1.0 — 2026-10-21

- First public release of Virtual Desktop Unlock.
- Optional RE3 integration adds Steam app 952060 to Virtual Desktop Streamer 1.34.23's actual Games list through an in-memory OpenXR override.
- Preserves the original signed Streamer executable and its existing game exceptions.
- Includes install and uninstall scripts with version/hash checks, conflict detection, and startup-failure rollback.
- Includes the separate Steam VR companion library with two lists, multi-selection, automatic saving, search, Undo, and Steam launching.
- Restores hidden, minimized, or off-screen companion windows when launched again.
- Adds an original monitor, headset, and open-lock icon in SVG, PNG, and multi-size ICO formats.
