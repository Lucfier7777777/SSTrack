using System;
using System.Runtime.InteropServices;

// Test helper: puts text on the clipboard together with one of the privacy opt-out formats
// used by password managers, so the E2E test can verify SSTrack ignores it.
//   ClipMarked.exe <text> exclude   -> sets ExcludeClipboardContentFromMonitorProcessing
//   ClipMarked.exe <text> caninclude0 -> sets CanIncludeInClipboardHistory = 0
internal static class ClipMarked
{
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetClipboardData(uint format, IntPtr mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalLock(IntPtr mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalUnlock(IntPtr mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalFree(IntPtr mem);

    private static void SetBytes(uint format, byte[] data)
    {
        IntPtr mem = GlobalAlloc(0x0002, (UIntPtr)data.Length);
        if (mem == IntPtr.Zero) throw new Exception("GlobalAlloc failed");
        IntPtr ptr = GlobalLock(mem);
        Marshal.Copy(data, 0, ptr, data.Length);
        GlobalUnlock(mem);
        if (SetClipboardData(format, mem) == IntPtr.Zero) { GlobalFree(mem); throw new Exception("SetClipboardData failed: " + Marshal.GetLastWin32Error()); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 2) return 2;
        string text = args[0];
        string mode = args[1].ToLowerInvariant();
        for (int attempt = 0; attempt < 20; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero)) break;
            System.Threading.Thread.Sleep(40);
        }
        try
        {
            EmptyClipboard();
            SetBytes(13, System.Text.Encoding.Unicode.GetBytes(text + "\0")); // CF_UNICODETEXT
            if (mode == "exclude")
            {
                uint fmt = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
                SetBytes(fmt, new byte[] { 0, 0, 0, 0 });
            }
            else if (mode == "caninclude0")
            {
                uint fmt = RegisterClipboardFormat("CanIncludeInClipboardHistory");
                SetBytes(fmt, new byte[] { 0, 0, 0, 0 });
            }
            else return 3;
        }
        finally
        {
            CloseClipboard();
        }
        return 0;
    }
}
