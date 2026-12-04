# Virtual Desktop Unlock 0.4.4-alpha validation guide

## Screenshot cropping

- Confirm **Settings → Crop screenshot bars and low-quality edges** is enabled on a clean profile. Turn it off and reopen Settings; verify persistence independently of screenshot naming.
- Update Streamer integration, then capture Forefront with FOV Tangent below 100 and Gothic 3 with smeared peripheral regions. Check that detected borders are removed, that the image is not stretched, and that the exact uncropped bytes are present in the screenshot folder’s Originals subfolder. Existing screenshots stay untouched.
- Detection is conservative and scene-dependent. Only nearly uniform black border runs with a brighter content boundary, or strongly directional smearing across most of an edge with a sustained transition to useful detail, qualify. Low-detail backgrounds and ambiguous blur are not automatically trimmed; the requested fixed 5% left margin still applies. Unsupported/transparent images are retained. The detector cannot reliably identify every foveated region, distinguish every dark wall from a black bar, or restore missing pixels. The original copy allows reversal.
- Verify an additional left trim of 5% of the original width after automatic detection (192 px for a 3840 px screenshot), including FOV tangent 100%. Images without detectable bars still get that margin; disabling cropping removes it too.
- Review faces, HUD elements and text near each edge; cropping intentionally removes content and may change aspect ratio. Test dark scenes, menus, natural depth of field, asymmetric borders, JPEG and PNG. JPEG crops are re-encoded at quality 95; PNG crops retain original pixels. Limits: 64 MiB compressed input, 24 million decoded pixels; small or oversized images stay unchanged.
- Capture repeatedly within the same timestamp and check unique output and Originals filenames. Turn cropping off: new screenshot bytes and dimensions must remain unchanged. Test with game-name naming both on and off.
- Screenshot processing runs only in the screenshot-save callback, with image processing serialized to bound memory use. It does not alter live game rendering, FOV, streaming quality or existing screenshot files. Check crop rectangles and backup paths in LibraryOverrides.log. Test failures saving the Originals folder: the normal full image must be retained.
- Automated fixtures cover all four black borders, one-sided/rotated smearing, natural smooth/dark scenes, malformed files, transparency, output formats, backups and the actual Streamer callback. Forefront and Gothic 3 sample previews were generated under ignored artifacts; real source images were left unchanged. Live Quest capture remains to be checked after integration update.

## Game names for screenshots

- Confirm **Settings → Use game names for screenshots** is on on a clean profile. Disable it, close and reopen Settings, and verify the explicit opt-out persists. Re-enable it for naming tests. Confirm there is no Fovea Size control and an old `FoveaSize.txt` does not produce a restart notice or affect Streamer.
- Update Streamer integration, enable the option and launch Forefront from VD’s Games tab. Capture a VD screenshot: the configured folder should receive `forefront-<original date/time>.jpg` (or the original image extension). Disable screenshot cropping for this check, then compare bytes and dimensions; naming alone changes only the filename.
- Close Forefront, launch another game, and transfer a previously captured screenshot. Its capture timestamp must select Forefront from persisted session history rather than the currently running game. Restart Streamer and repeat. Headset timestamps use the PC’s local time zone; mismatched clocks, ambiguous DST timestamps and unknown/overlapping sessions retain the original name.
- Verify Steam games, custom VR programs and Venture dashboard tiles. Custom/Venture games require their tile catalog to have loaded. Other Oculus games without a resolved title stay unchanged. Games launched outside VD are not assigned a guessed name.
- Capture while outside a tracked game, disable the option, or use a non-VD file: original behavior must remain. Existing screenshots are never renamed. Creating the same game/timestamp filename twice must produce a numbered suffix without overwriting image bytes.
- Test titles containing punctuation, slashes, Unicode or reserved Windows device names. All output files must stay in Streamer’s configured screenshot folder. Session history is bounded to 90 days and 2,000 records.
- Automated screenshot tests discover the installed Streamer screenshot receiver and intercept its actual file-write delegate, using owned fixture files. They do not change a running Streamer or real screenshots. Live Quest capture/transfer validation remains necessary.

## Controller offsets (experimental Streamer backend)

- Update Streamer integration from this build and restart Streamer while the headset is disconnected. Keep offsets disabled by default. Configure one game in **VD cache games → Controllers**, save and launch it from VD’s Games tab. Existing layer-based presets can be reopened and saved to migrate; legacy profiles are not applied by the new helper.
- Test the same small correction separately in an OpenVR game through SteamVR, an OpenXR game through SteamVR, and an OpenXR game through VDXR. Verify with overlays disabled and enabled; no OpenXR controller layer is required.
- Set left X to 0.05 m. Only the left hand should move 5 cm along the controller’s local right axis. Turn the controller to check that translation follows its orientation. Test right-hand offsets and each rotation axis independently, including pointing, gripping and avatar hands.
- Log `Controller tracking hook validated`, `Controller offsets armed before launch` and the adjusted-frame totals on exit in `LibraryOverrides.log`. No per-frame disk writes or tracking-thread profile reads are performed. The frame counter confirms publication, not that a particular game has rendered the correction.
- Quit the game: the profile clears after its process is absent for 2 seconds. Failed launches clear the profile; a launch that never starts a process expires after 45 seconds. Repeat with another game, an unconfigured game, a disabled preset, and a custom executable. Steam profiles include executable children under the install directory; custom profiles track the exact selected executable.
- Check tracking loss/reconnection, SteamVR recentering, fast rotations and throwing. World-space velocity is corrected with omega × offset and linear acceleration includes the known centripetal term. The raw schema has no angular-acceleration field; acceleration caused by changing angular velocity is not reconstructed. This prototype needs live validation during rapid motion.
- The hook modifies a by-value copy immediately before `VirtualDesktop.Oculus.DriverData` publication. Network input, head pose, flags, button values, and the separate body/skeleton forwarding channel stay intact. Games using separate skeleton/hand-tracking data can behave differently.
- New profiles use magic `0x56444332`. Older experimental OpenXR layers only understand `0x56444331`, preventing double correction. This build’s layer is overlay-only. Saving during a running session takes effect at the next launch through VD.
- Automated tests validate the actual installed Streamer schema, dynamic publisher and detour against owned buffers; they do not change a running Streamer, headset settings or game.

## Experimental overlays

The main toolbar contains **Overlays**, **Bitrate profiles** and **Monitoring**. Each uses green while its feature is enabled or monitoring is active, and its normal dark color otherwise. Open **Bitrate profiles** to remove or restore bitrate limits; saving profile edits must preserve the current enabled state. Verify Monitoring returns to its normal color when closed, unless a Monitoring overlay is still collecting. Minimized Monitoring remains active.

The unified installer includes the x64 OpenXR layer. Open **Overlays** to the left of **Bitrate profiles**. The feature is disabled by default. Enable it, select **Display**, **Window**, or **Monitoring**, choose an available capture source if needed, then click **Apply**. First activation or a native-layer update requires administrator approval to write the 64-bit machine registration and protected DLL. Restart the OpenXR game after first enabling the feature. No Streamer restart is required for the overlay itself. Leave VD Unlock running, including in the system tray.

- Test an OpenXR game using VDXR and Direct3D 11, then Direct3D 12. SteamVR/OpenVR-only games, Vulkan and OpenGL rendering are not supported by this initial layer.
- Start with the **Headset** anchor, X/Y = 0 m, Z = −1 m, rotations = 0°, width = 1 m. The panel should appear in front of your eyes. Positive X is right, positive Y is up, and negative Z is forward in the selected anchor's coordinates.
- Switch among anchors and confirm each retains its own offsets and width after Apply and reopening. New **Left hand** placement defaults to yaw −90°, roll −120° and width 0.4 m; **Right hand** defaults to yaw 90°, roll 120° and width 0.4 m. Other hand offsets start at zero. Existing custom placement for the previously selected anchor is retained.
- Select **Play area center**: its origin follows the runtime's floor-center STAGE space, independently of head or controller movement. The default panel is 1.5 m above the floor and 1 m forward, with a 1 m width; adjust Y for height. Check look-to-show while walking/turning. If STAGE is unavailable, the panel must hide and the settings status must explain the missing play area without preventing the game from rendering.
- Test **Left hand (controller)** and **Right hand (controller)** with smaller widths and suitable offsets. These follow controller grip poses, not bare-hand joint tracking. Tracking loss hides the panel; headset mode remains available in games without usable controller actions.
- Set **Capture rate (FPS)** to 1 (the default), then a higher value up to 30. Source image updates should follow that target rate while tracking stays smooth. Old preferences without a capture rate must load as 1 FPS. A low capture rate must not produce repeated disconnects or stale-frame hiding.
- Adjust **Fade** and Apply: 1.00 is fully visible, 0.50 blends the panel with the game, and 0.00 is transparent. Verify Display, Window and Monitoring sources on Direct3D 11 and 12. Reopen settings to confirm persistence. Existing preferences without Fade must remain fully visible. Updating the native integration and restarting the game is required when upgrading from the opaque-only layer.
- Enable **Only show when looking**. A hand-anchored panel should appear when its center is within the selected angle (15° by default) of headset forward and disappear outside that cone, including behind the headset. This uses head direction, not eye tracking. Move your head or hand between captures at 1 FPS: visibility must still update each game frame. Disable the option to restore unrestricted visibility. A headset anchor has a fixed angle relative to your view, so its offsets determine whether it stays inside the cone.
- Compare face buttons, sticks, triggers, grips and game bindings with the feature on and off. The layer adds pose actions and does not rewrite game inputs. Check compatibility with other enabled API layers separately.
- Test multiple displays, a portrait window, resizing, closing and minimizing a selected window. Missing/minimized sources hide the overlay. Window capture uses Windows Graphics Capture (Windows 10 1903+), including accelerated and occluded windows. Protected content remains excluded by Windows. Panels are view-only and do not forward clicks.
- Change offsets while the game runs, click Apply, and verify placement updates. Disable and Apply: the panel disappears and capture stops. The installed layer remains registered, but future game instances pass through without overlay action sets or graphics resources while the feature is disabled. Closing VD Unlock also hides the panel, but preserves the enabled preference for the next app start.
- Check 32-bit OpenXR instance creation with the layer installed: the 32-bit loader must not discover the x64 machine registration. The obsolete HKCU registration is removed because Windows shares that key between 32-bit and 64-bit programs. Verify OpenXR 1.0 and 1.1 loader negotiation and inspect the game-process entries in overlay-layer.log, rather than equating enumeration with activation.
- Select Monitoring: values and a last-minute trace should update once per second. Closing the desktop Monitoring window must leave the active overlay updating. Disable the overlay and close Monitoring to stop collection. Opening both must still use one collector and preserve the two-hour retention limit.
- The settings window reports capture and runtime status. **Settings → Show logs** includes `overlay-layer.log` from game processes. Its rotation limit is approximately 1 MiB plus one archive.

Automated validation uses a mock OpenXR runtime with real D3D11/D3D12 WARP devices, plus app settings, transport and dialog checks. These checks do not replace a live headset test. Build from source with the Visual Studio C++ desktop workload installed; official OpenXR SDK 1.1.54 headers and their license are vendored under `src/Overlays/include`.

Live window-capture checks are opt-in because they need an interactive Windows desktop. Run `scripts/BuildOverlays.ps1 -Destination artifacts/capture-check/openxr-layer -TestWindowCapture` to check owned occluded and accelerated windows, resize, source switching and stale process identity. To exercise the managed app path, place the built `openxr-layer` folder beside the app, set `VD_UNLOCK_TEST_WINDOW_CAPTURE=1` for its test process, and run `--self-test`. The controlled window fixtures test switching, minimizing/restoring, closing and recovering capture. The desktop capture DLL is packaged with the app and is not loaded into games.

This build adds experimental VDXR render resolution and Additional sharpening launch presets for the verified Virtual Desktop Streamer 1.34.25.0 x64 / Quest 3 setup. The user confirmed that the Forefront preset works at 70% horizontal / 70% vertical with the 0.2.1 helper. In 0.2.2, monitored Forefront tests also confirmed Additional sharpening and 50% VDXR render-scale application and exit recovery; the user reported everything working. Other games and runtimes still need individual verification.

## Install or upgrade

1. Close games and exit the previous Virtual Desktop Unlock app from its tray menu.
2. Extract the ZIP into a new writable folder. Copy your previous app's `Data` folder into it to retain library selections. Shared launch presets are already stored in `%APPDATA%\Virtual Desktop Unlock`.
3. Run **Install Streamer Helper.exe**, approve the Windows prompt, and confirm the detected Streamer installation. Choose **No** to browse to a different installation. Setup restarts Streamer and can upgrade a helper whose files match its existing installation record. To remove the helper from a custom location, run the setup executable with `--uninstall`.
4. Open **Virtual Desktop Unlock.exe** from this build and reconnect VD to the PC. The app requires .NET Desktop Runtime 10. The advanced launch presets require helper 0.2.2 or later.

## Gamma launch presets (0.3.6-alpha)

Update the integration to helper 0.3.6. Enable **Use preset** and **Override gamma** for a selected game. Gamma defaults to neutral **1.00**, supports **0.50–2.00** in **0.01** steps, and is left unchanged when its override is disabled. Save, reopen the editor, and confirm the value is retained. Launch from VD and compare the gamma selection in its Streaming settings. Exit the game and verify the previous gamma returns. Repeat with a manual gamma change during the game, a failed launch, overlapping games, and a disconnect/reconnect; recovery must preserve manual values and retry pending restoration after reconnect.

## Monitoring

Install helper 0.3.4-alpha with verified Streamer 1.34.25.0 and open **Monitoring** beside the bitrate controls or from the system tray menu. The three graphs show encoded-stream FPS, sent video payload Mbps, and headset battery percentage. Select **1 minute**, **5 minutes**, **30 minutes**, or **2 hours** to change the displayed range. Collection runs once per second only while the Monitoring window is open, including when minimized. Closing it stops collection; reopening resumes collection and leaves a gap for the closed period. History is held in memory and limited to two hours or 7200 samples.

During a live check, confirm FPS and bitrate appear after starting a VR game, and check battery percentage and charging against the headset. Try spacewarp, different codecs, and foveated streaming. FPS describes unique encoded frame IDs, so spacewarp can produce a different reading from the headset's FPS display. Disconnect and reconnect to verify gaps replace stale readings. Reopen Monitoring and confirm recent history is preserved. Application exit ends the collection session.

For the latency chart, update the integration to helper assembly revision **0.3.4.1** (included in 0.3.4-alpha). Compare Total, Game render time, and Encoding time against VD's overlay during a VR game. Total comes from headset latency feedback in seconds, converted to milliseconds; Game and Encoding show averages of unique encoded frames during each sampling interval, so their smoothing can differ from VD's overlay. Verify each series has its own average and red hover reading, and disconnected or stale feedback leaves gaps. Verify collection stops when Monitoring closes and resumes when reopened.

## Venture Oculus Games

Use the **0.3.2-alpha** app and helper with verified Streamer **1.34.25.0** and the Venture launcher installed in its default Windows location. VD Unlock scans Venture's default game folder, its configured primary folder, and any additional library folders. Confirm **Show Venture games in Oculus Games** starts unchecked. Enable it and restart Streamer after Venture shows the game as playable. To verify disabling, clear the checkbox, restart Streamer, and confirm the Venture tiles are gone and regular Oculus tiles remain.

## Custom VR programs

1. Install the 0.4.4-alpha helper and keep Venture integration disabled.
2. Click **Add VR program** below Steam games. Choose a VR executable, its display name, and optionally a PNG or JPEG cover. Check that **Launch via** defaults to **VDXR** and also offers **SteamVR**. VDXR requires OpenXR support; use any game-specific launch arguments required by the game.
3. Confirm the entry appears in dark green. Refresh the library and reopen the app to check persistence.
4. Select it and use **Add to VR →**, restart Streamer, reconnect the headset, and check Oculus Games for the title and cover. A program added without artwork should show its executable icon centered above its name.
5. Launch the program from the headset, check its VR runtime, and close it using the headset's close button. Repeat with both saved runtime choices, including a Streamer global preference that differs from the saved choice. Check LibraryOverrides.log for the selected runtime. Repeat with a game that uses a child executable.
6. Move the entry back to Steam games, select it, and click **Delete**. Confirm the entry disappears and the executable remains on disk. Selecting an ordinary Steam game should hide Delete.

Launch presets and button remaps currently use Steam app IDs and are available for Steam games. Custom programs use separate dashboard IDs.

Select **VDXR** as the OpenXR runtime in Streamer and reconnect the headset. Open **Games → Oculus Games**, check the original artwork, and select Play. Once the game is running, reopen Games and use **X** on its tile. Check that the game closes and the tile returns to Play. If it fails, check Venture's logs and `%ProgramData%\Virtual Desktop\LibraryOverrides.log` for the game list and supervisor messages.

## Per-game button remaps

Install the helper included with the remap test build and select **VDXR** explicitly in Streamer. On Quest 3, select a Steam title in **VD cache games**, open **Remap Buttons**, and use **+** to add a pair such as **A ↔ B**. Save and launch it from Virtual Desktop's **Games** tab. Verify both directions of the swap, then quit and launch another title to verify that it uses its own mapping. Use **−** and save to remove a pair.

Swap the left and right triggers and verify partial pressure on each side. Repeat for the grips. Swap the stick clicks and verify that stick movement stays on its original side.

## Test a launch and exit

1. Keep Forefront closed. In VD's Advanced settings, note your original horizontal and vertical FOV tangent values; also note the current FPS and quality.
2. Select **Forefront** in **VD cache games**, then open **Launch Preset**.
3. Enable **Use preset**, select your FPS and quality (for example, 144 FPS / Low), and enable **Override FOV tangent (experimental)**. Start with **90% horizontal / 90% vertical** and save.
4. Launch Forefront from VD's **Games** tab. Check FPS, quality and FOV selections, and whether the visible rendering changes. FOV values are tangent multipliers: 90% means 0.90, not 90 degrees.
5. Quit the game and wait a few seconds. Verify that FPS, quality and both FOV axes return to their original selections. Values changed manually during play should be preserved instead of restored.
6. Disable **Override FOV tangent** and save to return to an FPS/quality-only preset. Opening or saving the editor does not immediately change VD settings; presets apply at the next launch through VD.

The helper uses the original Streamer FOV setters before entering its launcher. Automated tests verify values reaching an isolated native configuration block, rather than a running headset. Actual rendering changes and compatibility with each game's VR runtime need this manual test.

## Test VDXR render resolution and Additional sharpening

1. Keep Forefront closed. Note the original **VDXR Render Resolution**, **Additional sharpening** On/Off state and sharpening strength in the PC Streamer Advanced tab. Keep FPS, quality and FOV fixed while comparing.
2. In Forefront's Launch Preset, enable **Override VDXR render resolution (experimental)** and select a distinct value, for example **125%**. Scroll down to enable **Override additional sharpening (experimental)**, select **50%**, and save.
3. Launch Forefront through VD's Games tab using VDXR. Verify the PC Advanced-tab selections. Compare runtime render recommendations or swapchain dimensions if available, and compare sharpening visually with a separate Off launch. The encoded stream dimensions need not change with VDXR render scale.
4. Quit the game and wait a few seconds. Verify the original render scale, sharpening On/Off state and strength are restored. On another run, manually change one setting and confirm exit preserves it while restoring the others.
5. **Override additional sharpening** enables sharpening at launch using the selected strength. To leave global sharpening unchanged, clear this override. Clear the render override to leave the global render scale unchanged.

Opening or saving the editor does not apply settings immediately. Tests cover native configuration and CPU-side shader buffer forwarding, not actual GPU image output. Use a fresh game/runtime session when comparing VDXR render dimensions.

## Logs and rollback

Launch preparation and recovery are logged in `%PROGRAMDATA%\Virtual Desktop\LibraryOverrides.log`. Installer output is in `%PROGRAMDATA%\Virtual Desktop Unlock\installer.log`.

Render resolution and sharpening presets and pending recovery use XML format version 3. Before downgrading, close the game, keep VD connected until restoration completes, then disable both new overrides in every configured game and save. FOV-only records use format 2 and require helper 0.2.1 or later; disable FOV too when reverting to a pre-0.2.1 build. Confirm `%APPDATA%\Virtual Desktop Unlock\LaunchPresetRecovery.xml` has cleared. Uninstall this helper, then reinstall the previous build's helper and run its app. Older apps and helpers do not support the new format 3 records.


## 0.3.7-alpha unified installer

`build.ps1 -StreamerPath <VirtualDesktop.Streamer.exe>` generates an isolated compatibility profile and runs the existing feature tests through that mapping. Each analysis uses a separate reflection-only process, so two assemblies with the same identity cannot be confused. No Streamer installation files are changed by these tests.

Additional checks cover complete runtime revalidation of generated profiles; rejection of changed SHA-256, MVID, missing/wrong symbols, external XML entities and missing signatures; initial app deployment; upgrade with retained user data; rollback after an injected copy failure; and ZIP path traversal. Startup configuration identity must match the compiled helper identity.

Validated locally against the original signed 1.34.25 binary (SHA-256 beginning `0229A322`) and revised signed 1.34.25 binary (beginning `7534E832`). The helper resolves 79 required internal symbols for each. Older 1.34.23 retains the previous exact-hash path; its modern features remain unavailable.

The standalone installer embeds `Application.zip`, the helper/config/manifest, analyzer and immutable compatibility signatures. Its private `Analyze` method can be invoked by the developer tool's `installer-analysis` command to test the actual packaged resources without installing or restarting Streamer. The developer `payload` command extracts the application ZIP for self-contained app checks.

Live acceptance: disconnect the headset, run **Virtual Desktop Unlock Installer.exe**, verify the detected folder, install, then launch the app from the Start menu. Reconnect VD and check library additions, a launch/exit preset cycle, remaps, monitoring and bitrate profiles. Repeat installation for repair; use the same executable with `--uninstall` to remove the integration. These live installation/headset steps have not been run as part of this build task.


The 0.3.7 installer lock regression tests reproduce a real CLR-mapped DLL sharing violation. They cover native process-path lookup, empty `Process.Path` values, retaining other Streamer installations, refusing unverifiable processes, lock preflight without mutation, atomic replacement and rollback, and failures before replacement. The installer queries Restart Manager for diagnostics and never shuts down unrelated lock owners.


Installer completion/removal tests verify the default shortcut/launch selections and render the completion window, check Windows Installed apps registration values and quoting, remove a fixture's managed app/runtime files while retaining user data, reject an escaping uninstall manifest before any deletion, and retain shortcuts pointing at another installation. A windowless launch probe verified the desktop-shell launch method. Live installation and removal from Windows Installed apps remain manual acceptance steps.


Progress tests confirm that installation work runs off the UI thread while Windows Forms timers continue ticking, worker failures close the progress window and propagate, and unknown-duration stages use an animated indicator. The progress window is also rendered for layout inspection.


## Monitor bitrate override — 2026-11-28

The UI checks cover disabled defaults, independent headset/connection selections, configuration persistence and legacy files retaining stock behavior. Labels are translated in all ten catalogs; the rendered Bitrate profiles window was inspected.

Forty isolated bitrate checks passed on both signed Streamer 1.34.25 layouts. Desktop-specific checks cover the actual ceiling redirect, slider interpolation, network limiting, two monitors sharing a total 240 Mbps target, desktop-setting change notifications, global disable/restore and disabling only the monitor override while retaining VR limits. Objects, encoder wrappers and settings used by these checks are private test fixtures. No live Streamer or headset settings were changed, and no GPU/headset decoding claim is made.

Helper revision 0.3.8.0 requires the new installer-generated compatibility mapping (80 symbols); the application detects the older helper as requiring an update. Legacy 1.34.23 reports monitor overrides as unsupported while preserving its existing integration behavior.


Version 0.3.8-alpha updates the app, installer, Windows uninstall registration and helper identities together. Monitor controls default to 200 Mbps for unset Wi-Fi/Ethernet profiles; existing explicit monitor limits remain unchanged, and the override remains opt-in. These cases are covered by the profile UI persistence tests.


Integration update binding regression: launching the analyzer beside the self-contained app reproduced the System.Net.Http 4.2.0.0 binding failure. The resolver now prefers Windows .NET Framework locations; a build regression probe runs beside the published .NET runtime and asserts that HTTP metadata is loaded from the framework directory. The temporary probe is removed before packaging. Read-only analysis must still resolve all 80 symbols for both Streamer layouts. Bootstrap exceptions are logged before the maintenance script starts.


## Custom executable arguments — 0.3.9-alpha

Tests cover XML round-trip of quotes/Unicode/metacharacters, preserving arguments during VR selection changes, editing existing entries without losing their selection, rejection of NUL characters without overwriting the catalog, and add/edit dialog input. The isolated dashboard launch fixture passes quoted, Unicode and empty arguments through the actual custom-game supervisor to an owned test executable, verifies its working directory, and repeats the existing close-button/child-process lifetime checks.
