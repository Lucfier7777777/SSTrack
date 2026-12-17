using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

// Tiny test-only input injector used by the end-to-end tests.
//   WinInput keys ctrl+alt+v | enter | esc | up | down | ...
//   WinInput type "some text"
//   WinInput move x y
//   WinInput click [left|right]
//   WinInput wheel delta
public static class WinInput
{
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; [FieldOffset(8)] public MOUSEINPUT mi; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int n);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int n);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    const uint KEYUP = 0x0002, UNICODE = 0x0004, SCANCODE = 0x0008;
    const uint MOVE = 0x0001, LEFTDOWN = 0x0002, LEFTUP = 0x0004, RIGHTDOWN = 0x0008, RIGHTUP = 0x0010, WHEEL = 0x0800;
    const uint MOVE_ABSOLUTE = 0x8001;

    static INPUT Key(ushort vk, bool up)
    {
        INPUT i = new INPUT(); i.type = INPUT_KEYBOARD; i.ki.wVk = vk; i.ki.wScan = (ushort)MapVirtualKey(vk, 0);
        i.ki.dwFlags = up ? KEYUP : 0; return i;
    }
    static INPUT UnicodeChar(char c, bool up)
    {
        INPUT i = new INPUT(); i.type = INPUT_KEYBOARD; i.ki.wScan = c; i.ki.dwFlags = UNICODE | (up ? KEYUP : 0); return i;
    }
    static INPUT Mouse(int dx, int dy, uint data, uint flags)
    {
        INPUT i = new INPUT(); i.type = INPUT_MOUSE; i.mi.dx = dx; i.mi.dy = dy; i.mi.mouseData = data; i.mi.dwFlags = flags; return i;
    }
    static INPUT MouseAbs(int x, int y, uint flags, int sw, int sh)
    {
        INPUT i = new INPUT(); i.type = INPUT_MOUSE;
        i.mi.dx = (int)Math.Round(x * 65535.0 / Math.Max(1, sw - 1));
        i.mi.dy = (int)Math.Round(y * 65535.0 / Math.Max(1, sh - 1));
        i.mi.dwFlags = MOVE_ABSOLUTE | flags; return i;
    }
    static void Send(INPUT[] inputs) { uint r = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT))); if (r != inputs.Length) throw new Exception("SendInput failed: " + Marshal.GetLastWin32Error()); }

    static ushort VkFor(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "ctrl": return 0xA2; case "alt": return 0xA4; case "shift": return 0xA0; case "win": return 0x5B;
            case "enter": return 0x0D; case "esc": case "escape": return 0x1B; case "tab": return 0x09; case "space": return 0x20;
            case "backspace": return 0x08; case "delete": case "del": return 0x2E; case "insert": return 0x2D;
            case "up": return 0x26; case "down": return 0x28; case "left": return 0x25; case "right": return 0x27;
            case "home": return 0x24; case "end": return 0x23; case "pageup": return 0x21; case "pagedown": return 0x22;
            case "f1": return 0x70; case "f2": return 0x71; case "f3": return 0x72; case "f4": return 0x73; case "f5": return 0x74;
        }
        if (name.StartsWith("vk=")) return Convert.ToUInt16(name.Substring(3), 16);
        if (name.Length == 1)
        {
            char c = char.ToUpperInvariant(name[0]);
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return (ushort)c;
        }
        throw new ArgumentException("Unknown key: " + name);
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0) return 1;
            string cmd = args[0].ToLowerInvariant();
            if (cmd == "dragphys")
            {
                // DPI-aware physical-coordinate drag: dragphys x1 y1 x2 y2 [steps] [holdMs]
                SetProcessDPIAware();
                int x1 = int.Parse(args[1]), y1 = int.Parse(args[2]), x2 = int.Parse(args[3]), y2 = int.Parse(args[4]);
                int steps = args.Length > 5 ? int.Parse(args[5]) : 24;
                int hold = args.Length > 6 ? int.Parse(args[6]) : 180;
                int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
                Send(new INPUT[] { MouseAbs(x1, y1, 0, sw, sh) });
                Thread.Sleep(140);
                Send(new INPUT[] { MouseAbs(x1, y1, LEFTDOWN, sw, sh) });
                Thread.Sleep(160);
                for (int i = 1; i <= steps; i++)
                {
                    int xi = x1 + (int)Math.Round((x2 - x1) * (i / (double)steps));
                    int yi = y1 + (int)Math.Round((y2 - y1) * (i / (double)steps));
                    Send(new INPUT[] { MouseAbs(xi, yi, 0, sw, sh) });
                    Thread.Sleep(20);
                }
                Thread.Sleep(hold);
                Send(new INPUT[] { MouseAbs(x2, y2, LEFTUP, sw, sh) });
                return 0;
            }
            if (cmd == "movephys")
            {
                // DPI-aware physical-coordinate cursor move (for elements whose bounds come from UI Automation).
                SetProcessDPIAware();
                SetCursorPos(int.Parse(args[1]), int.Parse(args[2]));
                return 0;
            }
            if (cmd == "keys" || cmd == "key")
            {
                string[] parts = args[1].Split('+');
                List<ushort> vks = new List<ushort>();
                foreach (string p in parts) vks.Add(VkFor(p));
                List<INPUT> seq = new List<INPUT>();
                foreach (ushort vk in vks) seq.Add(Key(vk, false));
                for (int i = vks.Count - 1; i >= 0; i--) seq.Add(Key(vks[i], true));
                Send(seq.ToArray());
            }
            else if (cmd == "type")
            {
                string text = args[1];
                List<INPUT> seq = new List<INPUT>();
                foreach (char c in text)
                {
                    if (c == '\n') { seq.Add(Key(0x0D, false)); seq.Add(Key(0x0D, true)); }
                    else if (c == '\r') { }
                    else { seq.Add(UnicodeChar(c, false)); seq.Add(UnicodeChar(c, true)); }
                }
                if (seq.Count > 0) Send(seq.ToArray());
            }
            else if (cmd == "move")
            {
                SetCursorPos(int.Parse(args[1]), int.Parse(args[2]));
            }
            else if (cmd == "where")
            {
                POINT p; GetCursorPos(out p);
                Console.WriteLine(p.X + "," + p.Y);
            }
            else if (cmd == "click")
            {
                string button = args.Length > 1 ? args[1].ToLowerInvariant() : "left";
                uint down = button == "right" ? RIGHTDOWN : LEFTDOWN;
                uint up = button == "right" ? RIGHTUP : LEFTUP;
                Send(new INPUT[] { Mouse(0, 0, 0, down), Mouse(0, 0, 0, up) });
            }
            else if (cmd == "wheel")
            {
                int delta = int.Parse(args[1]);
                Send(new INPUT[] { Mouse(0, 0, unchecked((uint)delta), WHEEL) });
            }
            else if (cmd == "fg")
            {
                IntPtr h = GetForegroundWindow();
                System.Text.StringBuilder sb = new System.Text.StringBuilder(256);
                GetWindowText(h, sb, 256);
                Console.WriteLine("0x" + h.ToInt64().ToString("X") + " " + sb.ToString());
            }
            else if (cmd == "sleep")
            {
                Thread.Sleep(int.Parse(args[1]));
            }
            else return 2;
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
