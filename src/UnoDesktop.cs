// Squall Uno: Storm's own screen as a screen Uno can use. OFF until Storm turns it on in Uno; every use needs his yes (UnoComputerUse),
// a bar on the screen says Uno is using it and has a Stop button, and Ctrl+Alt+X stops it too. The primary monitor only.
// Not exercised by tests with real input (a test must never move his mouse); the tests use FakeScreen. C# 5 only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Squall
{
    class DesktopTarget : IComputerTarget
    {
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }

        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern short VkKeyScan(char ch);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        const uint MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4, MOUSEEVENTF_RIGHTDOWN = 0x8, MOUSEEVENTF_RIGHTUP = 0x10,
            MOUSEEVENTF_MIDDLEDOWN = 0x20, MOUSEEVENTF_MIDDLEUP = 0x40, MOUSEEVENTF_WHEEL = 0x800, MOUSEEVENTF_HWHEEL = 0x1000;
        const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;

        readonly Action<bool> bar;       // shows or hides the "Uno is using your screen" bar (the host builds it on the window thread)

        public DesktopTarget(Action<bool> bar) { this.bar = bar; }

        public string Id { get { return "desktop"; } }
        public string Label { get { return "your screen"; } }
        public bool Usable(out string why) { why = ""; return Screen.PrimaryScreen != null; }
        public Size NativeSize() { return Screen.PrimaryScreen.Bounds.Size; }

        public Bitmap Capture()
        {
            Rectangle b = Screen.PrimaryScreen.Bounds;
            var bmp = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size, CopyPixelOperation.SourceCopy);
            return bmp;
        }

        public Point Cursor() { POINT p; GetCursorPos(out p); return new Point(p.x, p.y); }

        static string Describe(IntPtr h)
        {
            try
            {
                if (h == IntPtr.Zero) return "";
                uint pid; GetWindowThreadProcessId(h, out pid);
                string proc = "";
                try { proc = Process.GetProcessById((int)pid).ProcessName; } catch (Exception) { }
                var sb = new StringBuilder(300);
                GetWindowText(h, sb, 300);
                return proc + "|" + sb;
            }
            catch (Exception) { return ""; }
        }

        public string Foreground() { return Describe(GetForegroundWindow()); }

        // the top-level window under a screen point (a page inside a window counts as the window), the Uno bar included: it is Squall's too
        public string WindowAt(int x, int y)
        {
            try
            {
                IntPtr h = WindowFromPoint(new POINT { x = x, y = y });
                if (h == IntPtr.Zero) return "";
                IntPtr root = GetAncestor(h, 2);   // GA_ROOT
                return Describe(root == IntPtr.Zero ? h : root);
            }
            catch (Exception) { return ""; }
        }

        public void Settle(int ms) { Thread.Sleep(Math.Max(100, Math.Min(ms, 1500))); }
        public void Begin() { var b = bar; if (b != null) b(true); }
        public void End() { var b = bar; if (b != null) b(false); }

        public void Move(int x, int y) { SetCursorPos(x, y); Thread.Sleep(30); }

        public void Click(int x, int y, string button, int count)
        {
            ClickLog(button + " x" + count + " aimed at " + x + "," + y + " | under it: " + WindowAt(x, y) + " | in front: " + Foreground());
            Focus(x, y);
            Wiggle(x, y);
            uint down = button == "right" ? MOUSEEVENTF_RIGHTDOWN : button == "middle" ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_LEFTDOWN;
            uint up = button == "right" ? MOUSEEVENTF_RIGHTUP : button == "middle" ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_LEFTUP;
            for (int i = 0; i < count; i++)
            {
                Mouse(down, 0); Thread.Sleep(300); Mouse(up, 0);
                if (i + 1 < count) Thread.Sleep(60);
            }
            ClickLog("released at " + x + "," + y + " | in front now: " + Foreground());
        }

        // Diagnostic (2026-11-05): every desktop click is written to %LOCALAPPDATA%\Squall\uno-clicks.log, with the spot, the window under it and the
        // window in front, before the press and after the release. Nothing in the click itself depends on it; a failed write is ignored.
        static void ClickLog(string line)
        {
            try
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squall");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "uno-clicks.log"), DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line + Environment.NewLine);
            }
            catch (Exception) { }
        }

        // Storm, 2026-11-05: "it should wiggle the mouse a lil before every click. Just so it clicks a button correctly everytime." Apps such as Roblox act on
        // the pointer arriving (hover) and on a press that is held a moment, so every click is: bring the window under the spot forward, wiggle the pointer
        // a few pixels over the spot and back, press for 300 ms, let go. The pointer's path for that wiggle, ending on the spot:
        public static Point[] WigglePoints(int x, int y)
        {
            var pts = new Point[WiggleSteps];
            for (int i = 0; i < WiggleSteps; i++) pts[i] = new Point(x + (int)Math.Round(WiggleAmplitude * Math.Sin(2 * Math.PI * (i + 1) / WiggleSteps)), y);
            return pts;
        }

        // Storm, 2026-11-05: "Make it wiggle 15 px over 700ms". 14 steps of 50 ms = 700 ms: one full swing of 15 px either side of the spot, and the
        // last step is back on the spot, where the press comes.
        public const int WiggleSteps = 14, WiggleAmplitude = 15, WiggleStepMs = 50;

        // the pointer's swing for one click goes through SetCursor. In use it is the real cursor; a hidden test swaps in a recorder, so no mouse moves
        // on Storm's screen while the swing is captured.
        public static Action<int, int> SetCursor = (x, y) => SetCursorPos(x, y);

        public static void Wiggle(int x, int y)
        {
            // each step is due at its own time (50, 100 ... 700 ms) and the wait is for what is left of that, so the sleep overshoot of Windows does not add up
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Point[] pts = WigglePoints(x, y);
            for (int i = 0; i < pts.Length; i++)
            {
                SetCursor(pts[i].X, pts[i].Y);
                long due = (long)(i + 1) * WiggleStepMs;
                while (clock.ElapsedMilliseconds < due) Thread.Sleep(1);
            }
        }

        // the window under the spot comes to the front, so the keys that follow reach it (Roblox takes its keys only from the window in front). Never
        // Squall's own window, never a password manager or a security prompt; nothing is done when that window is already in front.
        void Focus(int x, int y)
        {
            try
            {
                IntPtr h = WindowFromPoint(new POINT { x = x, y = y });
                if (h == IntPtr.Zero) return;
                IntPtr root = GetAncestor(h, 2);
                if (root == IntPtr.Zero) root = h;
                IntPtr front = GetForegroundWindow();
                if (root == front) return;
                string d = Describe(root);
                if (UnoGuard.IsSquall(d) || UnoGuard.Classify(d) == UnoGuard.Blocked) return;
                if (IsIconic(root)) ShowWindow(root, 9);
                uint pid;
                uint frontThread = front == IntPtr.Zero ? 0 : GetWindowThreadProcessId(front, out pid);
                uint me = GetCurrentThreadId();
                bool attached = frontThread != 0 && frontThread != me && AttachThreadInput(me, frontThread, true);
                try { SetForegroundWindow(root); }
                finally { if (attached) AttachThreadInput(me, frontThread, false); }
                Thread.Sleep(40);
            }
            catch (Exception) { }
        }

        // Storm, 4 Nov 2026: "Make computer use have mouse drags." The left button goes down on the first point, the pointer walks through the
        // others in small steps (about 20 px each, 12 ms apart: some apps only see a drag when the pointer moves a little at a time) and the
        // button comes up on the last point. Modifier keys ("shift", "ctrl+alt") are held for the whole drag. The button and the keys are let
        // go in a finally block, so an error half way never leaves either of them pressed.
        public bool CanHoldKeys { get { return true; } }

        public static ushort[] ModifierKeys(string modifiers)
        {
            var keys = new List<ushort>();
            foreach (string raw in (modifiers ?? "").Split('+', ',', ' '))
            {
                string k = raw.Trim().ToLowerInvariant();
                if (k.Length == 0) continue;
                ushort vk = k == "ctrl" || k == "control" ? (ushort)0x11 : k == "shift" ? (ushort)0x10 : k == "alt" ? (ushort)0x12 : (ushort)0;
                if (vk == 0) throw new InvalidOperationException("Only shift, ctrl and alt can be held during a drag, not '" + k + "'.");
                if (!keys.Contains(vk)) keys.Add(vk);
            }
            return keys.ToArray();
        }

        // how many small moves each stretch of a drag gets: one every ~20 px, 6 to 60 for a plain drag, and never more than 500 in all
        public static int[] DragSteps(List<Point> path)
        {
            var steps = new int[Math.Max(0, path.Count - 1)];
            int total = 0;
            for (int i = 1; i < path.Count; i++)
            {
                double dx = path[i].X - path[i - 1].X, dy = path[i].Y - path[i - 1].Y;
                int n = (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / 20.0);
                steps[i - 1] = Math.Max(path.Count == 2 ? 6 : 3, Math.Min(60, n));
                total += steps[i - 1];
            }
            if (total > 500) for (int i = 0; i < steps.Length; i++) steps[i] = Math.Max(2, steps[i] * 500 / total);
            return steps;
        }

        public void Drag(List<Point> path, string modifiers)
        {
            if (path == null || path.Count < 2) throw new InvalidOperationException("A drag needs a start and an end.");
            ushort[] mods = ModifierKeys(modifiers);
            int[] steps = DragSteps(path);
            var held = new List<ushort>();
            bool down = false;
            try
            {
                foreach (ushort m in mods) { KeyEvent(m, 0, 0); held.Add(m); }
                if (held.Count > 0) Thread.Sleep(30);
                Move(path[0].X, path[0].Y);
                Mouse(MOUSEEVENTF_LEFTDOWN, 0); down = true;
                Thread.Sleep(90);
                for (int s = 1; s < path.Count; s++)
                {
                    Point a = path[s - 1], b = path[s];
                    int n = steps[s - 1];
                    for (int i = 1; i <= n; i++)
                    {
                        SetCursorPos(a.X + (int)Math.Round((b.X - a.X) * (double)i / n), a.Y + (int)Math.Round((b.Y - a.Y) * (double)i / n));
                        Thread.Sleep(12);
                    }
                }
                Thread.Sleep(70);
                Mouse(MOUSEEVENTF_LEFTUP, 0); down = false;
            }
            finally
            {
                if (down) { try { Mouse(MOUSEEVENTF_LEFTUP, 0); } catch (Exception) { } }
                for (int i = held.Count - 1; i >= 0; i--) { try { KeyEvent(held[i], 0, KEYEVENTF_KEYUP); } catch (Exception) { } }
            }
        }

        // a press and a release of their own, for a path the agent steers itself (mouse_move in between)
        public void MouseDown(string button)
        {
            Mouse(button == "right" ? MOUSEEVENTF_RIGHTDOWN : button == "middle" ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_LEFTDOWN, 0);
        }

        public void MouseUp(string button)
        {
            Mouse(button == "right" ? MOUSEEVENTF_RIGHTUP : button == "middle" ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_LEFTUP, 0);
        }

        public void Scroll(int x, int y, int dx, int dy)
        {
            Move(x, y);
            if (dy != 0) Mouse(MOUSEEVENTF_WHEEL, unchecked((uint)(-dy * 120)));
            if (dx != 0) Mouse(MOUSEEVENTF_HWHEEL, unchecked((uint)(dx * 120)));
        }

        static void Mouse(uint flags, uint data)
        {
            var i = new INPUT { type = 0 };
            i.u.mi = new MOUSEINPUT { dwFlags = flags, mouseData = data };
            SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
        }

        static void KeyEvent(ushort vk, ushort scan, uint flags)
        {
            var i = new INPUT { type = 1 };
            i.u.ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags };
            SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
        }

        // text goes in as Unicode characters, so any language and symbol works; a new line is Enter and a tab is Tab
        public void Type(string text)
        {
            foreach (char c in text)
            {
                if (c == '\r') continue;
                if (c == '\n') { Tap(0x0D, false); Thread.Sleep(8); continue; }
                if (c == '\t') { Tap(0x09, false); Thread.Sleep(8); continue; }
                KeyEvent(0, c, KEYEVENTF_UNICODE);
                KeyEvent(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP);
                Thread.Sleep(4);
            }
        }

        static void Tap(ushort vk, bool ext)
        {
            KeyEvent(vk, 0, ext ? KEYEVENTF_EXTENDEDKEY : 0);
            KeyEvent(vk, 0, (ext ? KEYEVENTF_EXTENDEDKEY : 0) | KEYEVENTF_KEYUP);
        }

        // Storm, 2026-11-05: "hold keys too". A key goes down and stays down until KeyUp; modifiers before it ("shift+w") go down first and come up last.
        // UnoComputer always calls KeyUp (a finally block), so a hold never leaves a key pressed.
        public bool CanHoldKey { get { return true; } }

        public void KeyDown(string keys) { KeyChord(keys, true); }
        public void KeyUp(string keys) { KeyChord(keys, false); }

        static void KeyChord(string keys, bool down)
        {
            var mods = new List<ushort>();
            ushort last = 0; bool lastExt = false, shiftNeeded = false;
            string[] parts = (keys ?? "").Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                ushort vk; bool ext, shift;
                if (!KeyCode(parts[i].Trim(), out vk, out ext, out shift)) throw new InvalidOperationException("I don't know the key '" + parts[i].Trim() + "'.");
                if (i < parts.Length - 1)
                {
                    if (!(vk == 0x11 || vk == 0x12 || vk == 0x10 || vk == 0x5B)) throw new InvalidOperationException("'" + parts[i].Trim() + "' cannot come before another key.");
                    mods.Add(vk);
                }
                else { last = vk; lastExt = ext; shiftNeeded = shift; }
            }
            if (last == 0) throw new InvalidOperationException("hold_key needs one key that is not a modifier.");
            if (shiftNeeded && !mods.Contains(0x10)) mods.Add(0x10);
            if (down)
            {
                foreach (ushort m in mods) KeyEvent(m, 0, m == 0x5B ? KEYEVENTF_EXTENDEDKEY : 0);
                KeyEvent(last, 0, lastExt ? KEYEVENTF_EXTENDEDKEY : 0);
            }
            else
            {
                KeyEvent(last, 0, (lastExt ? KEYEVENTF_EXTENDEDKEY : 0) | KEYEVENTF_KEYUP);
                for (int i = mods.Count - 1; i >= 0; i--) KeyEvent(mods[i], 0, KEYEVENTF_KEYUP | (mods[i] == 0x5B ? KEYEVENTF_EXTENDEDKEY : 0));
            }
        }

                // "ctrl+shift+t", "Return", "alt+F4": modifiers go down, the last key is tapped, the modifiers come up again
        public void Key(string keys)
        {
            var mods = new List<ushort>();
            ushort last = 0; bool lastExt = false, shiftNeeded = false;
            string[] parts = (keys ?? "").Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                ushort vk; bool ext, shift;
                if (!KeyCode(parts[i].Trim(), out vk, out ext, out shift)) throw new InvalidOperationException("I don't know the key '" + parts[i].Trim() + "'.");
                if (i < parts.Length - 1)
                {
                    if (!(vk == 0x11 || vk == 0x12 || vk == 0x10 || vk == 0x5B)) throw new InvalidOperationException("'" + parts[i].Trim() + "' cannot come before another key.");
                    mods.Add(vk);
                }
                else { last = vk; lastExt = ext; shiftNeeded = shift; }
            }
            if (shiftNeeded && !mods.Contains(0x10)) mods.Add(0x10);
            foreach (ushort m in mods) KeyEvent(m, 0, m == 0x5B ? KEYEVENTF_EXTENDEDKEY : 0);
            Thread.Sleep(20);
            if (last != 0) Tap(last, lastExt);
            Thread.Sleep(20);
            for (int i = mods.Count - 1; i >= 0; i--) KeyEvent(mods[i], 0, KEYEVENTF_KEYUP | (mods[i] == 0x5B ? KEYEVENTF_EXTENDEDKEY : 0));
        }

        // a key name (xdotool or plain English) -> a virtual-key code
        public static bool KeyCode(string name, out ushort vk, out bool ext, out bool shift)
        {
            vk = 0; ext = false; shift = false;
            string l = (name ?? "").ToLowerInvariant().Replace("_", "").Replace("-", "");
            switch (l)
            {
                case "ctrl": case "control": case "controll": case "controlr": vk = 0x11; return true;
                case "alt": case "option": case "altl": case "altr": vk = 0x12; return true;
                case "shift": case "shiftl": case "shiftr": vk = 0x10; return true;
                case "win": case "windows": case "super": case "meta": case "cmd": case "command": vk = 0x5B; ext = true; return true;
                case "return": case "enter": vk = 0x0D; return true;
                case "tab": vk = 0x09; return true;
                case "esc": case "escape": vk = 0x1B; return true;
                case "backspace": vk = 0x08; return true;
                case "delete": case "del": vk = 0x2E; ext = true; return true;
                case "insert": vk = 0x2D; ext = true; return true;
                case "home": vk = 0x24; ext = true; return true;
                case "end": vk = 0x23; ext = true; return true;
                case "pageup": case "prior": vk = 0x21; ext = true; return true;
                case "pagedown": case "next": vk = 0x22; ext = true; return true;
                case "up": vk = 0x26; ext = true; return true;
                case "down": vk = 0x28; ext = true; return true;
                case "left": vk = 0x25; ext = true; return true;
                case "right": vk = 0x27; ext = true; return true;
                case "space": vk = 0x20; return true;
            }
            if (l.Length >= 2 && l[0] == 'f')
            {
                int n;
                if (int.TryParse(l.Substring(1), out n) && n >= 1 && n <= 24) { vk = (ushort)(0x6F + n); return true; }
            }
            if (name != null && name.Length == 1)
            {
                short r = VkKeyScan(name[0]);
                if (r == -1) return false;
                vk = (ushort)(r & 0xFF);
                shift = (r & 0x100) != 0;
                return true;
            }
            return false;
        }
    }

    // The bar on Storm's screen while Uno uses it: a purple strip at the bottom with a Stop button. It never takes the keyboard focus,
    // it is left out of screenshots (so Uno does not see it), and Ctrl+Alt+X presses Stop from anywhere.
    class UnoBar : Form
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        const int WM_HOTKEY = 0x0312, HotId = 0x554F;
        public Action OnStop;
        bool hot;
        readonly Label label;

        public UnoBar()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(46, 26, 92); Size = new Size(490, 38);
            label = new Label { Text = "Lightning is using your screen", ForeColor = Color.White, Font = new Font("Segoe UI", 10f, FontStyle.Bold), AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Location = new Point(14, 0), Size = new Size(290, 38) };
            var stop = new Button { Text = "Stop  (Ctrl+Alt+X)", FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(155, 92, 255), Location = new Point(310, 5), Size = new Size(170, 28), TabStop = false };
            stop.FlatAppearance.BorderSize = 0;
            stop.Click += (s, e) => { var a = OnStop; if (a != null) a(); };
            Controls.Add(label); Controls.Add(stop);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - 10);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8; return cp; } }   // no-activate, tool window, topmost

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { SetWindowDisplayAffinity(Handle, 0x11); } catch (Exception) { }   // WDA_EXCLUDEFROMCAPTURE
            try { hot = RegisterHotKey(Handle, HotId, 0x2 | 0x1 | 0x4000, (uint)'X'); } catch (Exception) { hot = false; }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (hot) { try { UnregisterHotKey(Handle, HotId); } catch (Exception) { } hot = false; }
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotId) { var a = OnStop; if (a != null) a(); return; }
            base.WndProc(ref m);
        }
    }
}
