using VirtualDesktop.Unlock;

namespace SteamVRLibrary;

internal static class ScreenshotSettingsTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var path = Path.Combine(root, "ScreenshotSettings", "enabled");
        var preferences = new ScreenshotPreferences(path);
        using var settings = new SettingsForm(new Startup(), false, screenshotPreferences: preferences);
        IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Children(c)));
        var controls = Children(settings).ToArray();
        var option = controls.OfType<CheckBox>().Single(c => c.AccessibleName == "Use game names for screenshots");
        var crop = controls.OfType<CheckBox>().Single(c => c.AccessibleName == "Crop screenshot edges");
        check(crop.Checked && crop.Enabled, "Screenshot cropping is enabled by default");
        crop.Checked = false;
        check(!new ScreenshotPreferences(path).CropEnabled && preferences.Enabled, "Screenshot cropping opt-out is independent of naming");
        check(option.Checked && option.Enabled && !File.Exists(path), "Screenshot setting is enabled by default without writing preferences");
        check(!controls.Any(c => c.AccessibleName == "Fovea Size" || c.Text == "Fovea Size"), "Settings no longer contains a Fovea Size control");
        option.Checked = false;
        check(!new ScreenshotPreferences(path).Enabled && !File.Exists(path), "Explicit screenshot opt-out persists and disables older helpers");
        option.Checked = true;
        check(new ScreenshotPreferences(path).Enabled, "Screenshot naming option saves immediately");
        using var reopened = new SettingsForm(new Startup(), false, screenshotPreferences: new ScreenshotPreferences(path));
        check(Children(reopened).OfType<CheckBox>().Single(c => c.AccessibleName == "Use game names for screenshots").Checked,
            "Screenshot naming option survives reopening Settings");
        check(!Children(reopened).OfType<CheckBox>().Single(c => c.AccessibleName == "Crop screenshot edges").Checked,
            "Screenshot cropping opt-out survives reopening Settings");
        crop.Checked = true;
        check(preferences.CropEnabled, "Screenshot cropping can be enabled again");
        option.Checked = false;
        check(!preferences.Enabled, "Screenshot naming option can be disabled again");
    }
    private sealed class Startup : IStartupRegistration { public bool Enabled => false; public void SetEnabled(bool enabled) { } }
}
