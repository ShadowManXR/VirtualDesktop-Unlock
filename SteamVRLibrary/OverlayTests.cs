using System.IO.MemoryMappedFiles;
using VirtualDesktop.Unlock;

namespace SteamVRLibrary;

internal static class OverlayTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        string directory = Path.Combine(root, "Overlays");
        string path = Path.Combine(directory, "settings.json");
        check(!OverlaySettings.Load(path).Enabled, "Overlays are disabled by default");
        check(OverlaySettings.Load(path).CaptureFps == 1 && !OverlaySettings.Load(path).LookToShow,
            "Capture defaults to one FPS and look-to-show is optional and off by default");
        check(OverlaySettings.Load(path).LookAngleDegrees == 15, "Allowable viewing deviation defaults to fifteen degrees");
        check(OverlaySettings.Load(path).Fade == 1, "Overlay fade defaults to fully visible");
        var defaults = new OverlaySettings();
        check(defaults.Z == -1 && defaults.Width == 1, "Headset defaults to one meter forward with one-meter panel width");
        var leftDefaults = defaults.SelectAnchor(OverlayAnchor.LeftHand);
        var rightDefaults = leftDefaults.SelectAnchor(OverlayAnchor.RightHand);
        check(leftDefaults.Yaw == -90 && leftDefaults.Roll == -120 && leftDefaults.Width == .4f &&
            rightDefaults.Yaw == 90 && rightDefaults.Roll == 120 && rightDefaults.Width == .4f,
            "Each controller anchor has its requested rotation and 0.4-meter panel defaults");
        var customized = defaults with { X = .25f };
        customized = customized.SelectAnchor(OverlayAnchor.LeftHand) with { Y = .15f };
        customized = customized.SelectAnchor(OverlayAnchor.Headset);
        customized.Save(path);
        var restoredAnchors = OverlaySettings.Load(path);
        check(restoredAnchors.X == .25f && restoredAnchors.SelectAnchor(OverlayAnchor.LeftHand).Y == .15f,
            "Independent anchor placements survive switching and saving");
        Directory.CreateDirectory(directory); File.WriteAllText(path, "{\"Enabled\":false,\"Source\":2}");
        check(OverlaySettings.Load(path).CaptureFps == 1 && !OverlaySettings.Load(path).LookToShow,
            "Older preferences inherit the new one-FPS default without enabling visibility filtering");
        check(OverlaySettings.Load(path).LookAngleDegrees == 15, "Older preferences inherit the fifteen-degree viewing default");
        check(OverlaySettings.Load(path).Fade == 1, "Older preferences keep the overlay fully visible");
        var settings = new OverlaySettings { Enabled = true, Source = OverlaySource.Monitoring, Anchor = OverlayAnchor.RightHand,
            X = .12f, Y = -.03f, Z = -.5f, Pitch = 15, Yaw = -20, Roll = 25, Width = .45f, CaptureFps = 7, LookToShow = true, LookAngleDegrees = 25 };
        settings.Save(path);
        check(OverlaySettings.Load(path) == settings, "Overlay source, anchor and every offset survive reopening");
        bool rejected = false;
        try { (settings with { Width = float.NaN }).Save(path); } catch (InvalidDataException) { rejected = true; }
        check(rejected && OverlaySettings.Load(path) == settings, "Invalid placement cannot overwrite saved settings");
        rejected = false;
        try { (settings with { CaptureFps = 0 }).Save(path); } catch (InvalidDataException) { rejected = true; }
        check(rejected && OverlaySettings.Load(path) == settings, "Out-of-range capture rate cannot overwrite saved settings");
        rejected = false;
        try { (settings with { LookAngleDegrees = 91 }).Save(path); } catch (InvalidDataException) { rejected = true; }
        check(rejected && OverlaySettings.Load(path) == settings, "Invalid viewing angle cannot overwrite saved settings");
        rejected = false;
        try { (settings with { Fade = float.NaN }).Save(path); } catch (InvalidDataException) { rejected = true; }
        check(rejected && OverlaySettings.Load(path) == settings, "Invalid fade cannot overwrite saved settings");
        check(!OverlayRegistration.IsOwnedManifest(Path.Combine(directory, "another-layer.json")), "Overlay registration does not claim unrelated layers");
        check(OverlayCapture.Fit(new(900, 1600), new(0, 0, 1280, 720)) == new Rectangle(437, 0, 405, 720), "Portrait sources retain aspect ratio and are centered");
        string transport = @"Local\VDUnlock.Overlay.Tests." + Guid.NewGuid().ToString("N");
        bool registered = false, registrationFails = false;
        using var host = new OverlayHost(new MonitoringHistory(), start: false, transport: transport, settingsPath: path,
            registration: value => { if (registrationFails && value) throw new IOException("Test registration failure"); registered = value; });
        using var mapping = MemoryMappedFile.OpenExisting(transport + ".Frame");
        using var view = mapping.CreateViewAccessor();
        host.Apply(settings with { CaptureFps = 1 });
        check(registered && view.ReadInt32(4) == 1 && view.ReadInt32(8) == 2 && view.ReadSingle(56) == .45f,
            "Enabling Monitoring publishes a frame and selected controller placement");
        check(view.ReadByte(OverlayHost.HeaderSize + 3) == 255, "Captured panel pixels have opaque alpha");
        int capturedSequence = view.ReadInt32(20);
        view.Write(24, (ulong)0);
        host.Publish(captureNow: false);
        check(view.ReadInt32(20) == capturedSequence && view.ReadUInt64(24) != 0 && view.ReadInt32(80) == 1 && view.ReadSingle(84) == 25,
            "One-FPS capture retains its image while independently refreshing heartbeat and visibility settings");
        check(host.CaptureStatus.Length == 0, "Successful capture does not display the removed active-FPS message");
        byte[] sourceColor = [view.ReadByte(OverlayHost.HeaderSize), view.ReadByte(OverlayHost.HeaderSize + 1), view.ReadByte(OverlayHost.HeaderSize + 2)];
        host.Apply(settings with { Fade = .5f });
        check(view.ReadByte(OverlayHost.HeaderSize + 3) == 128 && OverlaySettings.Load(path).Fade == .5f,
            "Half-opacity fade writes straight alpha and persists its value");
        check(Enumerable.Range(0, 3).All(i => view.ReadByte(OverlayHost.HeaderSize + i) == sourceColor[i]),
            "Fade preserves source colors for unpremultiplied compositor blending");
        host.Apply(settings with { Fade = 0 });
        check(view.ReadByte(OverlayHost.HeaderSize + 3) == 0, "Zero fade publishes a fully transparent panel");
        host.Apply(settings);
        check(view.ReadByte(OverlayHost.HeaderSize + 3) == 255, "Fade one restores a fully opaque panel");
        host.Apply(settings with { Enabled = false });
        check(!registered && view.ReadInt32(4) == 0 && view.ReadInt32(60) == 0, "Disabling overlays immediately hides its frame and makes future sessions passive");
        registrationFails = true;
        try { host.Apply(settings); } catch (IOException) { }
        check(!host.Settings.Enabled && !OverlaySettings.Load(path).Enabled && !registered, "Failed registration leaves the disabled setting and registration intact");
        using (var form = new OverlaysForm(host))
        {
            form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000, -20000);
            form.Show(); Application.DoEvents();
            IEnumerable<Control> Children(Control control) => control.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Children(c)));
            var controls = Children(form).ToArray();
            check(controls.OfType<CheckBox>().Single(c => c.Name == "enableOverlays").Checked == false && controls.OfType<NumericUpDown>().Count() == 10,
                "Overlay dialog provides capture rate, position, rotation and size controls");
            check(controls.OfType<NumericUpDown>().Single(c => c.Name == "captureFps").Value == 7 &&
                controls.OfType<CheckBox>().Single(c => c.Name == "lookToShow").Checked,
                "Capture rate and look-to-show values reopen correctly in the dialog");
            check(controls.OfType<NumericUpDown>().Single(c => c.Name == "lookAngle").Value == 25,
                "Allowable viewing deviation reopens with its saved value");
            check(controls.OfType<NumericUpDown>().Single(c => c.Name == "fade").Value == 1,
                "Overlay dialog exposes the fade parameter with its saved value");
            var sources = controls.OfType<ComboBox>().Single(c => c.Items.Contains("Monitoring"));
            sources.SelectedItem = "Display";
            check(controls.OfType<ComboBox>().Any(c => c.Items.Cast<object>().Any(item => item is string text && text.StartsWith(@"\\.\DISPLAY"))),
                "Display selection enumerates connected monitors");
            sources.SelectedItem = "Window";
            var anchorBox = controls.OfType<ComboBox>().Single(c => c.Items.Contains("Headset"));
            check(anchorBox.Items.Count == 4 && anchorBox.Items.Contains("Play area center"), "Overlay placement offers headset, both controllers and play-area center");
            var position = Enumerable.Range(0, 7).Select(i => controls.OfType<NumericUpDown>().Single(c => c.Name == "placement" + i)).ToArray();
            anchorBox.SelectedIndex = 0;
            check(position[2].Value == -1 && position[6].Value == 1, "Switching to Headset loads the new defaults");
            position[0].Value = .25m;
            anchorBox.SelectedIndex = 1;
            check(position[4].Value == -90 && position[5].Value == -120 && position[6].Value == .4m, "Switching to Left hand loads its own default rotation and size");
            anchorBox.SelectedIndex = 2;
            check(position[4].Value == -20 && position[5].Value == 25 && position[6].Value == .45m, "Switching back to Right hand preserves the existing custom placement");
            anchorBox.SelectedIndex = 3;
            check(position[1].Value == 1.5m && position[6].Value == 1, "Play-area panel starts above its floor origin");
            anchorBox.SelectedIndex = 0;
            check(position[0].Value == .25m, "Unsaved placement edits are retained when switching anchors");
            using var image = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(image, new(Point.Empty, form.Size)); image.Save(Path.Combine(directory, "overlays-dialog.png"));
            form.Close();
        }
        host.Dispose();
        check(view.ReadInt32(4) == 0, "Closing VD Unlock invalidates the overlay frame");
    }
}
