using System.Text.Json;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Diagnostics;

namespace SteamVRLibrary;

internal enum OverlaySource { Display, Window, Monitoring }
internal enum OverlayAnchor { Headset, LeftHand, RightHand, PlayArea }

internal sealed record OverlayPlacement(float X = 0, float Y = 0, float Z = -1, float Pitch = 0, float Yaw = 0, float Roll = 0, float Width = 1)
{
    internal void Validate()
    {
        if (new[] { X, Y, Z }.Any(v => !float.IsFinite(v) || Math.Abs(v) > 5) ||
            new[] { Pitch, Yaw, Roll }.Any(v => !float.IsFinite(v) || Math.Abs(v) > 180) ||
            !float.IsFinite(Width) || Width < 0.1f || Width > 3) throw new InvalidDataException("Invalid overlay placement.");
    }
}

internal sealed record OverlaySettings
{
    public bool Enabled { get; set; }
    public OverlaySource Source { get; set; }
    public string Display { get; set; } = "";
    public long Window { get; set; }
    public int WindowProcess { get; set; }
    public OverlayAnchor Anchor { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; } = -1;
    public float Pitch { get; set; }
    public float Yaw { get; set; }
    public float Roll { get; set; }
    public float Width { get; set; } = 1;
    public OverlayPlacement? HeadsetPlacement { get; set; }
    public OverlayPlacement? LeftHandPlacement { get; set; }
    public OverlayPlacement? RightHandPlacement { get; set; }
    public OverlayPlacement? PlayAreaPlacement { get; set; }
    public int CaptureFps { get; set; } = 1;
    public bool LookToShow { get; set; }
    public int LookAngleDegrees { get; set; } = 15;
    public float Fade { get; set; } = 1;
    internal static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Virtual Desktop Unlock", "Overlays.json");

    internal static OverlayPlacement DefaultsFor(OverlayAnchor anchor) => anchor switch
    {
        OverlayAnchor.Headset => new(),
        OverlayAnchor.LeftHand => new(Z: 0, Yaw: -90, Roll: -120, Width: .4f),
        OverlayAnchor.RightHand => new(Z: 0, Yaw: 90, Roll: 120, Width: .4f),
        OverlayAnchor.PlayArea => new(Y: 1.5f),
        _ => throw new ArgumentOutOfRangeException(nameof(anchor))
    };

    internal OverlayPlacement PlacementFor(OverlayAnchor anchor)
    {
        if (anchor == Anchor) return new(X, Y, Z, Pitch, Yaw, Roll, Width);
        return (anchor switch
        {
            OverlayAnchor.Headset => HeadsetPlacement,
            OverlayAnchor.LeftHand => LeftHandPlacement,
            OverlayAnchor.RightHand => RightHandPlacement,
            OverlayAnchor.PlayArea => PlayAreaPlacement,
            _ => throw new ArgumentOutOfRangeException(nameof(anchor))
        }) ?? DefaultsFor(anchor);
    }

    internal OverlaySettings StorePlacement(OverlayAnchor anchor, OverlayPlacement value)
    {
        value.Validate();
        return anchor switch
        {
            OverlayAnchor.Headset => this with { HeadsetPlacement = value },
            OverlayAnchor.LeftHand => this with { LeftHandPlacement = value },
            OverlayAnchor.RightHand => this with { RightHandPlacement = value },
            OverlayAnchor.PlayArea => this with { PlayAreaPlacement = value },
            _ => throw new ArgumentOutOfRangeException(nameof(anchor))
        };
    }

    internal OverlaySettings SelectAnchor(OverlayAnchor anchor)
    {
        var saved = StorePlacement(Anchor, PlacementFor(Anchor));
        var placement = saved.PlacementFor(anchor);
        return saved with { Anchor = anchor, X = placement.X, Y = placement.Y, Z = placement.Z,
            Pitch = placement.Pitch, Yaw = placement.Yaw, Roll = placement.Roll, Width = placement.Width };
    }

    internal void Validate()
    {
        if (!Enum.IsDefined(Source) || !Enum.IsDefined(Anchor) ||
            new[] { X, Y, Z }.Any(v => !float.IsFinite(v) || Math.Abs(v) > 5) ||
            new[] { Pitch, Yaw, Roll }.Any(v => !float.IsFinite(v) || Math.Abs(v) > 180) ||
            !float.IsFinite(Width) || Width < 0.1f || Width > 3 || CaptureFps < 1 || CaptureFps > 30 || LookAngleDegrees < 1 || LookAngleDegrees > 90 ||
            !float.IsFinite(Fade) || Fade < 0 || Fade > 1)
            throw new InvalidDataException("Invalid overlay placement.");
        foreach (var placement in new[] { HeadsetPlacement, LeftHandPlacement, RightHandPlacement, PlayAreaPlacement }) placement?.Validate();
    }

    internal static OverlaySettings Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new();
        var result = JsonSerializer.Deserialize<OverlaySettings>(File.ReadAllText(path)) ?? throw new InvalidDataException("Invalid overlay settings.");
        result.Validate();
        return result;
    }

    internal void Save(string? path = null)
    {
        Validate();
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}

internal static class OverlayRegistration
{
    private const string Key = @"SOFTWARE\Khronos\OpenXR\1\ApiLayers\Implicit";
    internal static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Virtual Desktop Unlock", "Overlays");
    internal static string InstalledDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Virtual Desktop Unlock", "OpenXRLayer");
    internal static string InstalledManifest => Path.Combine(InstalledDirectory, "VDUnlock.Overlays.json");

    internal static void SetEnabled(bool enabled, bool installAllowed = true)
    {
        // HKCU\Software is shared between WOW64 and native processes. A per-user
        // x64 manifest there breaks 32-bit OpenXR startup with ERROR_BAD_EXE_FORMAT.
        // Only the installer writes HKLM's redirected 64-bit view, from Program Files.
        using (var legacy = Registry.CurrentUser.OpenSubKey(Key, true))
            if (legacy != null)
                foreach (string name in legacy.GetValueNames())
                    if (IsOwnedManifest(name)) legacy.DeleteValue(name, false);
        if (!enabled) return;
        string source = Path.Combine(AppContext.BaseDirectory, "openxr-layer", "VDUnlock.Overlays.dll");
        if (!File.Exists(source)) throw new FileNotFoundException("The OpenXR overlay renderer is missing. Reinstall VD Unlock.", source);
        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))).ToLowerInvariant();
        if (IsInstalled(hash)) return;
        if (!installAllowed) throw new IOException("Overlay integration needs an update. Open Overlays, enable it, and click Apply. Windows administrator approval is required once.");
        string installer = Path.Combine(AppContext.BaseDirectory, "Virtual Desktop Unlock Installer.exe");
        if (!File.Exists(installer)) throw new FileNotFoundException("The overlay installer is missing. Reinstall VD Unlock.", installer);
        using (var process = Process.Start(new ProcessStartInfo(installer, "--install-overlays") { UseShellExecute = true, Verb = "runas" }))
        {
            if (process == null) throw new IOException("Could not start the overlay installer.");
            process.WaitForExit();
            if (process.ExitCode != 0) throw new IOException("Overlay integration was not installed. Check installer-bootstrap.log in Show logs.");
        }
        if (!IsInstalled(hash)) throw new IOException("The installed overlay renderer does not match this build. Use the installer supplied with this build.");
    }

    internal static bool IsInstalled(string hash)
    {
        string dll = Path.Combine(InstalledDirectory, "VDUnlock.Overlays-" + hash + ".dll");
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.OpenSubKey(Key);
        return key?.GetValue(InstalledManifest) is int value && value == 0 && File.Exists(InstalledManifest) && File.Exists(dll) &&
            File.ReadAllText(InstalledManifest).Contains(Path.GetFileName(dll), StringComparison.Ordinal) &&
            string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll))), hash, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsOwnedManifest(string path) => string.Equals(path,
        Path.Combine(DirectoryPath, "VDUnlock.Overlays.json"), StringComparison.OrdinalIgnoreCase);
}
