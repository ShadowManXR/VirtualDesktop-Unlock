using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SteamVRLibrary;

internal sealed record OverlayWindow(nint Handle, int Process, string Title)
{
    public override string ToString() => Title;
}

internal sealed class OverlayCapture : IDisposable
{
    private WindowCaptureSession? capture;
    private long window;
    private int process;
    internal string Status { get; private set; } = "The selected source is unavailable.";
    internal bool Failed => capture?.Failed == true;
    internal static OverlayWindow[] Windows()
    {
        var result = new List<OverlayWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindowTextLength(hwnd) == 0) return true;
            if (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            GetWindowThreadProcessId(hwnd, out int pid);
            if (pid == Environment.ProcessId) return true;
            var title = new System.Text.StringBuilder(1024);
            GetWindowText(hwnd, title, title.Capacity);
            result.Add(new(hwnd, pid, title.ToString()));
            return true;
        }, 0);
        return result.OrderBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal bool Draw(Graphics graphics, Rectangle target, OverlaySettings settings)
    {
        graphics.Clear(Color.Black);
        if (settings.Source == OverlaySource.Display)
        {
            ResetWindow();
            var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.Display);
            if (screen == null) { Status = "The selected display is unavailable. Refresh sources and select it again."; return false; }
            using var image = new Bitmap(screen.Bounds.Width, screen.Bounds.Height, PixelFormat.Format32bppArgb);
            using (var capture = Graphics.FromImage(image)) capture.CopyFromScreen(screen.Bounds.Location, Point.Empty, screen.Bounds.Size);
            graphics.DrawImage(image, Fit(screen.Bounds.Size, target));
            return true;
        }
        nint window = (nint)settings.Window;
        GetWindowThreadProcessId(window, out int pid);
        if (pid == 0 || pid != settings.WindowProcess)
        {
            ResetWindow(); Status = "The selected window is closed or unavailable. Refresh sources and select it again."; return false;
        }
        if (IsIconic(window)) { Status = "Restore the selected window to capture it."; return false; }
        if (!IsWindowVisible(window) || !GetClientRect(window, out var rect) || rect.Right <= 0 || rect.Bottom <= 0)
        { ResetWindow(); Status = "The selected window has no visible content. Restore it or select another window."; return false; }
        if (GetWindowDisplayAffinity(window, out uint affinity) && affinity != 0)
        { ResetWindow(); Status = "The selected window blocks capture. Choose another window or display."; return false; }
        if (capture == null || this.window != settings.Window || process != settings.WindowProcess)
        {
            ResetWindow(); this.window = settings.Window; process = settings.WindowProcess;
            capture = new WindowCaptureSession(window, process);
        }
        bool available = capture.Draw(graphics, target, out string status);
        Status = status;
        return available;
    }

    internal void ResetWindow() { capture?.Dispose(); capture = null; window = 0; process = 0; }
    public void Dispose() => ResetWindow();

    internal static Rectangle Fit(Size source, Rectangle target)
    {
        double scale = Math.Min((double)target.Width / source.Width, (double)target.Height / source.Height);
        var size = new Size(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
        return new(target.X + (target.Width - size.Width) / 2, target.Y + (target.Height - size.Height) / 2, size.Width, size.Height);
    }

    private delegate bool EnumCallback(nint window, nint param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, nint param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out RECT rect);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
}
