using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SteamVRLibrary;

internal sealed class WindowCaptureSession : IDisposable
{
    private readonly object gate = new();
    private readonly byte[] pixels = new byte[OverlayHost.Width * OverlayHost.Height * 4];
    private readonly Bitmap bitmap = new(OverlayHost.Width, OverlayHost.Height, PixelFormat.Format32bppArgb);
    private ulong handle;
    private bool disposed;
    private string? failure;
    internal bool Failed { get { lock (gate) return failure != null; } }

    internal WindowCaptureSession(nint window, int process)
    {
        // WinRT starts in the worker's MTA, never blocking the desktop UI on setup.
        _ = Task.Run(() =>
        {
            ulong created = 0;
            try
            {
                int result = Native.Api.Value.Start(window, process, out created);
                if (result < 0) Marshal.ThrowExceptionForHR(result);
                lock (gate)
                {
                    if (!disposed) { handle = created; created = 0; }
                }
            }
            catch (Exception error)
            {
                AppLog.Current.Error("Windows Graphics Capture could not start", error);
                lock (gate) failure = "Windows window capture could not start: " + error.Message;
            }
            finally { if (created != 0) Native.Api.Value.Stop(created); }
        });
    }

    internal bool Draw(Graphics graphics, Rectangle target, out string status)
    {
        ulong current;
        lock (gate)
        {
            status = failure ?? "Waiting for the selected window's first capture frame…";
            if (disposed || handle == 0 || failure != null) return false;
            current = handle;
        }
        int result = Native.Api.Value.Read(current, pixels, pixels.Length, bitmap.Width, bitmap.Height);
        if (result == 1) return false;
        if (result < 0)
        {
            status = $"Window capture stopped (0x{result:X8}). Reselect the window and click Apply.";
            lock (gate) failure = status;
            AppLog.Current.Warning(status);
            return false;
        }
        var data = bitmap.LockBits(new(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
        finally { bitmap.UnlockBits(data); }
        graphics.DrawImage(bitmap, target);
        status = "Windows Graphics Capture is active.";
        return true;
    }

    public void Dispose()
    {
        ulong previous;
        lock (gate) { if (disposed) return; disposed = true; previous = handle; handle = 0; }
        bitmap.Dispose();
        if (previous != 0) _ = Task.Run(() => Native.Api.Value.Stop(previous));
    }

    private sealed class Native
    {
        internal static readonly Lazy<Native> Api = new(() => new Native());
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int StartCall(nint window, int process, out ulong handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ReadCall(ulong handle, [Out] byte[] pixels, int capacity, int width, int height);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void StopCall(ulong handle);
        internal readonly StartCall Start;
        internal readonly ReadCall Read;
        internal readonly StopCall Stop;
        private Native()
        {
            nint module = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "openxr-layer", "VDUnlock.Capture.dll"));
            Start = Marshal.GetDelegateForFunctionPointer<StartCall>(NativeLibrary.GetExport(module, "VDUnlockCaptureStart"));
            Read = Marshal.GetDelegateForFunctionPointer<ReadCall>(NativeLibrary.GetExport(module, "VDUnlockCaptureRead"));
            Stop = Marshal.GetDelegateForFunctionPointer<StopCall>(NativeLibrary.GetExport(module, "VDUnlockCaptureStop"));
        }
    }
}
