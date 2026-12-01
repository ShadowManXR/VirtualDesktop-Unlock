namespace SteamVRLibrary;

// Opt-in live desktop check: VD_UNLOCK_TEST_WINDOW_CAPTURE=1. Uses only owned fixtures.
internal static class WindowCaptureSessionTests
{
    private sealed class Fixture : Form { protected override bool ShowWithoutActivation => true; }
    internal static void Run(Action<bool, string> check)
    {
        if (Environment.GetEnvironmentVariable("VD_UNLOCK_TEST_WINDOW_CAPTURE") != "1") return;
        using var red = new Fixture { Text = "VD Unlock capture test", BackColor = Color.Red, ShowInTaskbar = false, Size = new(360, 280), StartPosition = FormStartPosition.Manual };
        using var green = new Fixture { Text = "VD Unlock capture switch test", BackColor = Color.Lime, ShowInTaskbar = false, Size = new(360, 280), StartPosition = FormStartPosition.Manual };
        red.Location = green.Location = new Point(Screen.PrimaryScreen!.WorkingArea.Left + 40, Screen.PrimaryScreen.WorkingArea.Top + 40);
        red.Show(); green.Show(); Application.DoEvents();
        using var capture = new OverlayCapture();
        using var image = new Bitmap(1280, 720);
        using var graphics = Graphics.FromImage(image);
        var settings = new OverlaySettings { Enabled = true, Source = OverlaySource.Window, Window = red.Handle.ToInt64(), WindowProcess = Environment.ProcessId };
        bool Read(Func<Color, bool> expected)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            do
            {
                Application.DoEvents();
                if (capture.Draw(graphics, new(0, 0, 1280, 720), settings) && expected(image.GetPixel(640, 360))) return true;
                Thread.Sleep(20);
            } while (DateTime.UtcNow < deadline);
            return false;
        }
        check(Read(c => c.R > 160 && c.G < 80), "Managed window capture reads its occluded source through the native backend");
        settings = settings with { Window = green.Handle.ToInt64() };
        check(Read(c => c.G > 160 && c.R < 80), "Changing the managed capture source replaces the previous window's pixels");
        green.WindowState = FormWindowState.Minimized; Application.DoEvents();
        check(!capture.Draw(graphics, new(0, 0, 1280, 720), settings) && capture.Status.Contains("Restore"), "Minimized source hides the panel and explains how to restore capture");
        green.WindowState = FormWindowState.Normal; Application.DoEvents();
        check(Read(c => c.G > 160 && c.R < 80), "Restoring a minimized window resumes capture");
        green.Close(); Application.DoEvents();
        check(!capture.Draw(graphics, new(0, 0, 1280, 720), settings) && capture.Status.Contains("closed"), "Closed source is reported instead of publishing an old frame");
        settings = settings with { Window = red.Handle.ToInt64() };
        check(Read(c => c.R > 160 && c.G < 80), "Selecting an available window recovers after the previous source closes");
        red.Close();
    }
}
