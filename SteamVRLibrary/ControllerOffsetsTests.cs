namespace SteamVRLibrary;

internal static class ControllerOffsetsTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        string directory = Path.Combine(root, "ControllerOffsets");
        var game = new Game("controller-test", "Controller test", Path.Combine(root, "Game"));
        var other = game with { Id = "other", InstallDirectory = Path.Combine(root, "Other") };
        check(!ControllerOffsets.Load(game, directory).Enabled, "Controller offsets disabled for a new game");
        var preset = new ControllerOffsets(true, new(0.05f, -0.1f, 0.2f, 15, 30, -45), new(-0.03f, 0.02f, 0, 0, -90, 0));
        preset.Save(game, directory);
        check(ControllerOffsets.Load(game, directory) == preset && !ControllerOffsets.Load(other, directory).Enabled,
            "Independent per-game left and right controller offsets survive reload");
        var shared = VirtualDesktop.Unlock.ControllerOffsetProfile.Read(ControllerOffsets.ProfilePath(game, directory), false);
        check(shared.Enabled && shared.Left.X == preset.Left!.X && shared.Target.EndsWith("\\", StringComparison.Ordinal),
            "Streamer backend reads app profiles with the same offsets and game scope");
        string legacyPath = ControllerOffsets.ProfilePath(game, directory);
        var legacyBytes = File.ReadAllBytes(legacyPath); Array.Copy(BitConverter.GetBytes(0x56444331u), legacyBytes, 4); File.WriteAllBytes(legacyPath, legacyBytes);
        check(ControllerOffsets.Load(game, directory) == preset, "Previous OpenXR controller settings can be reopened for migration");
        bool legacyRejected = false;
        try { VirtualDesktop.Unlock.ControllerOffsetProfile.Read(legacyPath, false); } catch (InvalidDataException) { legacyRejected = true; }
        check(legacyRejected, "Streamer rejects legacy layer profiles to prevent double correction");
        preset.Save(game, directory);
        bool rejected = false;
        try { (preset with { Left = new(float.NaN) }).Save(game, directory); } catch (InvalidDataException) { rejected = true; }
        check(rejected && ControllerOffsets.Load(game, directory) == preset, "Invalid controller transforms leave saved profile intact");
        bool registered = false;
        using var form = new ControllersForm(game, directory, () => registered = true);
        form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000, -20000); form.Show();
        IEnumerable<Control> Children(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(Children(x)));
        var controls = Children(form).ToArray();
        check(controls.OfType<NumericUpDown>().Count() == 12, "Controllers window has separate position and rotation fields for both hands");
        using (var image = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size)); image.Save(Path.Combine(root, "controllers.png")); }
        controls.OfType<Button>().Single(b => b.Text == Localizer.T("Reset offsets")).PerformClick();
        controls.OfType<Button>().Single(b => b.Text == Localizer.T("Save preset")).PerformClick();
        var reset = ControllerOffsets.Load(game, directory);
        check(registered && form.DialogResult == DialogResult.OK && reset.Left == new ControllerOffset() && reset.Right == new ControllerOffset(),
            "Controllers reset and save persist zero offsets");
        (preset with { Enabled = false }).Save(game, directory);
        check(!ControllerOffsets.Load(game, directory).Enabled && ControllerOffsets.Load(game, directory).Left == preset.Left,
            "Disabling controller adjustments preserves configured offsets");
    }
}
