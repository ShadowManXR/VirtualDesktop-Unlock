using System.Drawing.Imaging;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using VirtualDesktop.Unlock;

namespace SteamVRLibrary;

// Versioned, bounded local transport; the game thread never waits for capture.
internal sealed class OverlayHost : IDisposable
{
    internal const int Width = 1280, Height = 720, HeaderSize = 256;
    internal const string MappingName = @"Local\VDUnlock.Overlay.Frame.v1";
    internal const string MutexName = @"Local\VDUnlock.Overlay.Lock.v1";
    private readonly MemoryMappedFile mapping;
    private readonly MemoryMappedViewAccessor view;
    private readonly Mutex gate;
    private readonly Bitmap frame = new(Width, Height, PixelFormat.Format32bppArgb);
    private readonly OverlayCapture capture = new();
    private readonly byte[] pixels = new byte[Width * Height * 4];
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    private readonly MonitoringHistory history;
    private IDisposable? monitoring;
    private readonly Action<bool>? registration;
    private readonly string settingsPath;
    internal OverlaySettings Settings { get; private set; } = new();
    internal event EventHandler? Changed;
    internal string CaptureStatus { get; private set; } = "Overlays are disabled.";
    private int sequence;
    private long nextCapture;
    private bool frameAvailable;
    private bool pendingFrame;
    private bool disposed;

    internal OverlayHost(MonitoringHistory history, bool start = true, string? transport = null,
        string? settingsPath = null, Action<bool>? registration = null)
    {
        this.history = history;
        this.registration = registration;
        this.settingsPath = settingsPath ?? OverlaySettings.DefaultPath;
        mapping = MemoryMappedFile.CreateOrOpen(transport == null ? MappingName : transport + ".Frame", HeaderSize + Width * Height * 4);
        gate = new Mutex(false, transport == null ? MutexName : transport + ".Lock");
        view = mapping.CreateViewAccessor();
        timer.Tick += (_, _) => Publish(captureNow: false);
        if (start)
        {
            try { Apply(OverlaySettings.Load(this.settingsPath), save: false); }
            catch (Exception e) { AppLog.Current.Error("Could not start overlays", e); CaptureStatus = e.Message; }
        }
    }

    internal void Apply(OverlaySettings settings, bool save = true)
    {
        settings.Validate();
        var previous = Settings;
        try
        {
            if (registration != null) registration(settings.Enabled);
            else OverlayRegistration.SetEnabled(settings.Enabled, installAllowed: save);
            if (save) settings.Save(settingsPath);
        }
        catch
        {
            try
            {
                if (registration != null) registration(previous.Enabled);
                else OverlayRegistration.SetEnabled(previous.Enabled, installAllowed: false);
            }
            catch (Exception e) { AppLog.Current.Error("Could not restore overlay registration", e); }
            throw;
        }
        Settings = settings with { };
        if (!Settings.Enabled || Settings.Source != OverlaySource.Window || previous.Source != Settings.Source ||
            previous.Window != Settings.Window || previous.WindowProcess != Settings.WindowProcess || capture.Failed) capture.ResetWindow();
        timer.Interval = Math.Min(100, (int)Math.Ceiling(1000.0 / Settings.CaptureFps));
        if (Settings.Enabled && Settings.Source == OverlaySource.Monitoring) monitoring ??= history.Collect();
        else { monitoring?.Dispose(); monitoring = null; }
        if (Settings.Enabled) timer.Start(); else timer.Stop();
        Publish();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal string RuntimeStatus()
    {
        if (!Settings.Enabled) return "Overlays are disabled.";
        if (unchecked((ulong)Environment.TickCount64) - view.ReadUInt64(72) > 3000) return "Restart the OpenXR game to load the overlay layer.";
        return view.ReadInt32(64) switch
        {
            1 => "OpenXR layer connected; waiting for frames.",
            2 => "This graphics API is unsupported. Use Direct3D 11 or 12.",
            3 => "Overlay is rendering.",
            4 => "Waiting for controller tracking. Try the headset anchor.",
            5 => "The runtime has no spare composition layers.",
            6 => "Overlay rendering failed. See overlay-layer.log in Show logs.",
            7 => $"Overlay hidden: look within {Settings.LookAngleDegrees}° of its center to show it.",
            8 => "Play-area center is unavailable. Set up the play area in the headset or choose another anchor.",
            _ => "Waiting for an OpenXR session."
        };
    }

    internal void Publish(bool captureNow = true)
    {
        if (disposed) return;
        long now = Environment.TickCount64;
        bool captured = captureNow || now >= nextCapture;
        if (!Settings.Enabled) { frameAvailable = false; pendingFrame = false; }
        else if (captured)
        {
            nextCapture = now + (long)Math.Ceiling(1000.0 / Settings.CaptureFps);
            frameAvailable = false;
            pendingFrame = false;
            try
            {
                using var graphics = Graphics.FromImage(frame);
                if (Settings.Source == OverlaySource.Monitoring) { DrawMonitoring(graphics); frameAvailable = true; }
                else frameAvailable = capture.Draw(graphics, new(0, 0, Width, Height), Settings);
                CaptureStatus = frameAvailable ? "" : capture.Status;
            }
            catch (Exception e) when (e is ExternalException or ArgumentException or InvalidOperationException)
            { CaptureStatus = "Capture failed: " + e.Message; }
        }
        if (!Settings.Enabled) CaptureStatus = "Overlays are disabled.";
        if (captured && frameAvailable)
        {
            var data = frame.LockBits(new(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
            finally { frame.UnlockBits(data); }
            // Straight alpha: leave source colors intact and let the OpenXR
            // compositor blend them over the game using this uniform opacity.
            byte alpha = (byte)MathF.Round(Settings.Fade * 255, MidpointRounding.AwayFromZero);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = alpha;
            pendingFrame = true;
        }
        bool held;
        try { held = gate.WaitOne(0); } catch (AbandonedMutexException) { held = true; }
        if (!held) return;
        try
        {
            view.Write(0, 0x56444F31);
            view.Write(4, frameAvailable ? 1 : 0);
            view.Write(8, (int)Settings.Anchor);
            view.Write(12, Width); view.Write(16, Height);
            view.Write(24, unchecked((ulong)Environment.TickCount64));
            view.Write(32, Settings.X); view.Write(36, Settings.Y); view.Write(40, Settings.Z);
            view.Write(44, Settings.Pitch); view.Write(48, Settings.Yaw); view.Write(52, Settings.Roll); view.Write(56, Settings.Width);
            view.Write(60, Settings.Enabled ? 1 : 0);
            view.Write(80, Settings.LookToShow ? 1 : 0);
            view.Write(84, (float)Settings.LookAngleDegrees);
            if (pendingFrame && frameAvailable)
            {
                view.WriteArray(HeaderSize, pixels, 0, pixels.Length);
                ++sequence;
                pendingFrame = false;
            }
            view.Write(20, sequence);
        }
        finally { gate.ReleaseMutex(); }
    }

    private void DrawMonitoring(Graphics g)
    {
        g.Clear(Color.FromArgb(14, 20, 31));
        using var titleFont = new Font("Segoe UI", 26, FontStyle.Bold);
        using var numberFont = new Font("Segoe UI", 24);
        using var smallFont = new Font("Segoe UI", 16);
        g.DrawString("Virtual Desktop — Monitoring", titleFont, Brushes.White, 30, 20);
        var samples = history.Read(DateTime.UtcNow).Where(s => s.TimestampUtc > DateTime.UtcNow.AddMinutes(-1)).ToArray();
        var last = samples.LastOrDefault();
        bool fresh = last is { Connected: true } && DateTime.UtcNow - last.TimestampUtc < TimeSpan.FromSeconds(3);
        (string Name, string Unit, Func<MonitoringSample, double?> Get)[] metrics =
        [ ("FPS", "", s => s.Fps), ("Bitrate", " Mbps", s => s.BitrateMbps),
          ("Battery", "%", s => s.BatteryPercent), ("Total latency", " ms", s => s.TotalLatencyMs) ];
        for (int index = 0; index < metrics.Length; index++)
        {
            var metric = metrics[index];
            int left = 30 + index % 2 * 625, top = 100 + index / 2 * 280;
            double? current = fresh ? metric.Get(last!) : null;
            g.DrawString(metric.Name + ": " + (current?.ToString("0.0") ?? "—") + metric.Unit, numberFont, Brushes.White, left, top);
            var values = samples.Select(metric.Get).Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            double maximum = values.Length > 0 ? Math.Max(1, values.Max() * 1.15) : 1;
            using var pen = new Pen(Color.FromArgb(108, 218, 188), 3);
            PointF? previous = null;
            foreach (var sample in samples)
            {
                var value = metric.Get(sample);
                if (value == null) { previous = null; continue; }
                var point = new PointF(left + (float)(1 - (DateTime.UtcNow - sample.TimestampUtc).TotalSeconds / 60) * 560,
                    top + 220 - (float)(value.Value / maximum) * 150);
                if (previous != null) g.DrawLine(pen, previous.Value, point);
                previous = point;
            }
        }
        g.DrawString(fresh ? "Last minute • refreshed every second" : "Waiting for Virtual Desktop telemetry…", smallFont, Brushes.LightGray, 30, 675);
    }

    public void Dispose()
    {
        if (disposed) return;
        timer.Stop();
        Settings = Settings with { Enabled = false };
        Publish();
        disposed = true;
        monitoring?.Dispose(); capture.Dispose(); timer.Dispose(); frame.Dispose(); view.Dispose(); mapping.Dispose(); gate.Dispose();
    }
}
