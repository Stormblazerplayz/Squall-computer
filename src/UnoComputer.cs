// Squall Uno: Computer Use. Uno (Lightning) looks at a screen and uses it with a mouse and keyboard, through ONE custom tool called
// "computer" that Squall runs on this PC. Two screens exist:
//   starx   - Squall's own computer (the Orbit PC, a virtual machine). Isolated: nothing in it touches Storm's desktop. On by default.
//   desktop - Storm's own screen. OFF until he turns it on (a switch with two states, Off and On). On, it NEVER asks: no question for the first look, for any action, or
//             for a sign-in page or a risky key (Storm, 4 Nov 2026). What still refuses is in UnoGuard and UnoComputerUse.Run: clicking or typing into Squall's own window
//             (Squall steps aside by itself when it is in the way: StepAside), password managers and security prompts, typing secrets or on a sign-in/payment page, the caps, and
//             Stop. A moved mouse is only a note in the result (Storm uses the same mouse), never a pause.
// This file is the part that does not depend on Windows: the rules (UnoGuard), the action runner (UnoComputerUse) and a fake screen for tests.
// C# 5 only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Squall
{
    // One screen Uno can use.
    interface IComputerTarget
    {
        string Id { get; }                       // "starx" or "desktop"
        string Label { get; }                    // what Storm reads: "the Starx PC", "your screen"
        bool Usable(out string why);             // is it there right now?
        Size NativeSize();
        Bitmap Capture();                        // the whole screen at its own pixel size; the caller disposes it
        Point Cursor();
        void Move(int x, int y);
        void Click(int x, int y, string button, int count);
        // Storm, 4 Nov 2026: "Make computer use have mouse drags." A drag presses the left button on the first point, moves through the others
        // in small steps (some apps only see a drag when the pointer moves a little at a time) and lets go on the last. modifiers ("shift",
        // "ctrl+alt") are held for the whole drag, "" = none. MouseDown and MouseUp are the same thing in two actions, for a path the agent
        // wants to steer itself (mouse_move in between); the runner lets go of a held button on Stop, at the end of a task and after 25 s.
        void Drag(List<Point> path, string modifiers);
        void MouseDown(string button);
        void MouseUp(string button);
        bool CanHoldKeys { get; }                // can modifier keys be held during a drag (his own screen yes, the Starx PC not yet)
        void Scroll(int x, int y, int dx, int dy);   // wheel notches, positive = down / right
        void Type(string text);
        void Key(string keys);                   // "ctrl+l", "Return", "alt+F4" (xdotool names)
        // Storm, 2026-11-05: "hold keys too". KeyDown presses a key (a "ctrl+", "shift+" or "alt+" before it goes down first) and leaves it down;
        // KeyUp lets it go and then the modifiers. The runner always calls KeyUp, even after an error or a Stop. CanHoldKey is false where the
        // screen has no key-hold operation (the Starx PC for now).
        bool CanHoldKey { get; }
        void KeyDown(string keys);
        void KeyUp(string keys);
        string Foreground();                     // "process|window title" of what is in front, or "" when that is not known
        string WindowAt(int x, int y);           // "process|window title" of the top-level window under that screen point, or "" when that is not known
        void Settle(int ms);                     // wait for the picture to stop changing, at most ms
        void Begin();                            // Uno starts using this screen (claim it, show the "in use" bar)
        void End();                              // Uno is done (release it, hide the bar)
    }

    class ToolOutcome
    {
        public string Text = "";
        public byte[] Image;                     // a screenshot for the model, or null
        public string Mime = "image/jpeg";
        public bool IsError;
        public string Line = "";                 // what the activity feed should say once it is done ("Read C:\...\notes.txt (3.1 KB)"), or "" to leave the line as it was
        public static ToolOutcome Ok(string text) { return new ToolOutcome { Text = text }; }
        public static ToolOutcome Fail(string text) { return new ToolOutcome { Text = text, IsError = true }; }
    }

    // The rules that keep Uno inside what Storm allowed. All pure, all tested.
    static class UnoGuard
    {
        public const int Clear = 0, Sensitive = 1, Blocked = 2;

        // programs whose windows Uno never looks at or touches: password managers, Windows security prompts, the antivirus
        static readonly string[] BlockedProcesses = { "keepass", "1password", "bitwarden", "lastpass", "dashlane", "enpass", "roboform", "nordpass",
            "consent", "logonui", "credwiz", "credentialuibroker", "securityhealthui", "securityhealthsystray", "windowsdefender", "nortonui", "norton", "nsbu" };
        static readonly string[] BlockedTitles = { "windows security", "user account control", "credential manager", "keepass", "bitwarden", "1password", "lastpass", "dashlane" };
        // pages where one wrong click or key costs money or a login: Uno never TYPES there (a hard refusal). Since 4 Nov 2026 it no longer asks before a click there either
        // (Storm: switched on, the screen never asks); the persona tells Lightning itself to stop at such a page and leave that part to him
        static readonly string[] SensitiveTitles = { "sign in", "sign-in", "signin", "log in", "log-in", "login", "password", "passcode", "passkey", "2-step", "two-factor",
            "verification code", "one-time code", "payment", "checkout", "credit card", "debit card", "billing", "bank", "paypal", "wallet", "recovery key", "api key", "secret key", "gift card" };

        // fg is "process|title"
        public static int Classify(string fg)
        {
            if (string.IsNullOrEmpty(fg)) return Clear;
            int bar = fg.IndexOf('|');
            string proc = (bar < 0 ? fg : fg.Substring(0, bar)).ToLowerInvariant(), title = (bar < 0 ? "" : fg.Substring(bar + 1)).ToLowerInvariant();
            foreach (string p in BlockedProcesses) if (proc.Contains(p)) return Blocked;
            foreach (string t in BlockedTitles) if (title.Contains(t)) return Blocked;
            foreach (string t in SensitiveTitles) if (title.Contains(t)) return Sensitive;
            return Clear;
        }

        // Squall's own windows: Uno must never click its own approval cards
        public static bool IsSquall(string fg)
        {
            if (string.IsNullOrEmpty(fg)) return false;
            int bar = fg.IndexOf('|');
            string proc = (bar < 0 ? fg : fg.Substring(0, bar)).ToLowerInvariant();
            return proc == "squall" || proc == "squall.exe" || proc == "tempest";
        }

        // (There used to be a DangerousKeys list here: keys that close, lock or open system tools, which asked even in "auto" mode. Switched on, the screen asks for nothing,
        // so nothing uses it and it is gone.)

        static readonly Regex KeyLike = new Regex(@"(sk-[A-Za-z0-9_\-]{16,}|ghp_[A-Za-z0-9]{20,}|AKIA[0-9A-Z]{12,}|xox[abprs]-[A-Za-z0-9\-]{10,}|AIza[0-9A-Za-z_\-]{25,}|-----BEGIN [A-Z ]*PRIVATE KEY)", RegexOptions.Compiled);
        static readonly Regex Digits = new Regex(@"\d(?:[ \-]?\d){12,18}", RegexOptions.Compiled);
        static readonly Regex Ssn = new Regex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.Compiled);

        // text that looks like a secret: an API key, a private key, a card number, a social security number
        public static bool SecretLike(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (KeyLike.IsMatch(text) || Ssn.IsMatch(text)) return true;
            foreach (Match m in Digits.Matches(text))
            {
                string d = new string(m.Value.Where(char.IsDigit).ToArray());
                if (d.Length >= 13 && d.Length <= 19 && Luhn(d)) return true;
            }
            return false;
        }

        static bool Luhn(string d)
        {
            int sum = 0; bool dbl = false;
            for (int i = d.Length - 1; i >= 0; i--)
            {
                int n = d[i] - '0';
                if (dbl) { n *= 2; if (n > 9) n -= 9; }
                sum += n; dbl = !dbl;
            }
            return sum % 10 == 0;
        }

        // The size the model sees: no side over 1280 and no more than about 1.15 million pixels (the sizes Claude reads best).
        public static Size ModelSize(Size native)
        {
            double s = Math.Min(1.0, Math.Min(1280.0 / Math.Max(native.Width, native.Height), Math.Sqrt(1150000.0 / ((double)native.Width * native.Height))));
            return new Size(Math.Max(1, (int)Math.Round(native.Width * s)), Math.Max(1, (int)Math.Round(native.Height * s)));
        }

        // a point in the screenshot the model saw -> a point on the real screen, or false when it is outside the picture
        public static bool ToNative(int mx, int my, Size shot, Size native, out Point p)
        {
            p = Point.Empty;
            if (mx < 0 || my < 0 || mx >= shot.Width || my >= shot.Height) return false;
            int nx = (int)Math.Round((mx + 0.5) * native.Width / shot.Width - 0.5), ny = (int)Math.Round((my + 0.5) * native.Height / shot.Height - 0.5);
            p = new Point(Math.Max(0, Math.Min(native.Width - 1, nx)), Math.Max(0, Math.Min(native.Height - 1, ny)));
            return true;
        }

        public static byte[] Jpeg(Bitmap src, Size size, long quality)
        {
            using (var scaled = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.SmoothingMode = SmoothingMode.HighQuality; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, size.Width, size.Height), new Rectangle(0, 0, src.Width, src.Height), GraphicsUnit.Pixel);
                }
                return JpegBytes(scaled, quality);
            }
        }

        public static byte[] JpegBytes(Bitmap bmp, long quality)
        {
            ImageCodecInfo codec = null;
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") codec = c;
            using (var ms = new MemoryStream())
            using (var ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                bmp.Save(ms, codec, ep);
                return ms.ToArray();
            }
        }
    }

    // The runner for the "computer" tool. One action at a time; every action is checked, limited, shown to Storm and (on his screen) asked about.
    class UnoComputerUse
    {
        public static readonly string[] Actions = { "screenshot", "zoom", "cursor_position", "mouse_move", "left_click", "right_click", "middle_click", "double_click",
            "triple_click", "left_click_drag", "left_mouse_down", "left_mouse_up", "scroll", "type", "key", "hold_key", "wait" };

        public Func<string, IComputerTarget> Targets;             // by id; null when that screen does not exist
        public Func<UnoSettings> Settings;
        // Storm, 4 Nov 2026, 14:56: "Make it so if computer use is toggled on it never asks for permission for any computer use actions". Switched on, his screen is used
        // with NO question: not for the first look, not for a click, not for a sign-in or payment page, not for a key like alt+F4. This hook is not called by the screen tool
        // any more and nothing in the program sets it (the engine does not); the checks set it to prove that it is never called, and a mutation that puts a question back is caught by them.
        // What still refuses, and is not a question: Squall's own window, password managers and security prompts (in front or under a click), typing a secret, typing on a sign-in or
        // payment page, the caps below, Stop (the bar and Ctrl+Alt+X), and the switch being off.
        public Func<Dictionary<string, object>, string> Ask;
        public Action<Dictionary<string, object>> Emit;           // the live view and the activity line
        public Action<string> Log;
        // Storm, 4 Nov 2026, 16:35 ("Stop fooling around and fix that fact that it just doesn't wanna click stuff"): Squall is the window in front every time he types a message to
        // Lightning, so every action on his screen was refused ("Squall is in front again, so I can't click the Games folder"). Lightning never clicks or types into Squall, and
        // it never asks him to move it either: Squall steps aside by itself. This asks the host to get Squall's own main window out of the way (it minimizes it, on its own thread);
        // the runner then waits (up to StepAsideWaitMs) until Squall is really not in front of, or under, what it needs, and looks again. Null = nothing can step aside (then the
        // old refusal stands). Squall is not brought back afterwards: Storm does that from the taskbar.
        public Action StepAside;
        public int StepAsideWaitMs = 1500, StepAsidePollMs = 100, StepAsideSettleMs = 300;
        // Storm uses the same mouse: moving it between two actions is normal. More than this many pixels (as the sum of the two distances) since the last action is "moved" (the
        // note below, and a held mouse button is let go); it is never a failure and never a pause.
        public const int MovedPixels = 16;
        public Func<DateTime> Clock = () => DateTime.UtcNow;
        public Action<int> Sleep = ms => Thread.Sleep(ms);
        public int MinGapMs = 150;
        public int PerMinuteStarx = 60, PerMinuteDesktop = 30;
        public int PerTaskStarx = 80, PerTaskDesktop = 40;

        readonly object gate = new object();
        volatile bool halt;
        int taskActions;
        readonly List<DateTime> recent = new List<DateTime>();
        DateTime lastEnd = DateTime.MinValue;
        readonly Dictionary<string, Size> lastShot = new Dictionary<string, Size>();
        readonly Dictionary<string, Point> lastCursor = new Dictionary<string, Point>();
        readonly HashSet<string> begun = new HashSet<string>();
        readonly HashSet<string> heldOn = new HashSet<string>();  // screens where the left mouse button is held down right now (left_mouse_down)
        public int HeldMs = 25000;                                // a held button is let go after this long without another action
        Timer heldTimer;

        public bool Halted { get { return halt; } }

        // Storm sent a new message: a fresh task, so the limits start over
        public void NewTask() { lock (gate) { taskActions = 0; halt = false; ReleaseHeld(); } }

        // Stop button / hotkey: nothing more happens until the next task starts
        public void Stop()
        {
            halt = true;
            EndAll();
        }

        // ---- a held mouse button: never left down. Stop, a new task, the end of a turn, Storm moving the mouse and a watchdog all let go ----
        bool IsHeld(string id) { lock (heldOn) return heldOn.Contains(id); }
        void SetHeld(string id) { lock (heldOn) heldOn.Add(id); ArmHeld(); }
        void ClearHeld(string id)
        {
            bool any;
            lock (heldOn) { heldOn.Remove(id); any = heldOn.Count > 0; }
            if (!any) DisarmHeld();
        }
        void DisarmHeld() { var h = heldTimer; heldTimer = null; if (h != null) { try { h.Dispose(); } catch (Exception) { } } }
        void ArmHeld()
        {
            var h = heldTimer;
            if (h != null) { try { h.Change(HeldMs, Timeout.Infinite); return; } catch (Exception) { } }
            heldTimer = new Timer(delegate
            {
                bool any; lock (heldOn) any = heldOn.Count > 0;
                if (!any) return;
                Say("computer: the held mouse button was let go after " + (HeldMs / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s without another action");
                ReleaseHeld();
            }, null, HeldMs, Timeout.Infinite);
        }
        void ReleaseHeld()
        {
            string[] ids;
            lock (heldOn) { ids = heldOn.ToArray(); heldOn.Clear(); }
            DisarmHeld();
            foreach (string id in ids) { try { var t = Targets == null ? null : Targets(id); if (t != null) t.MouseUp("left"); } catch (Exception ex) { Say("computer: could not let go of the mouse button on " + id + ": " + ex.Message); } }
        }

        // the turn is over: let go of the screens
        public void EndAll()
        {
            ReleaseHeld();
            string[] ids;
            lock (begun) { ids = begun.ToArray(); begun.Clear(); }
            foreach (string id in ids) { try { var t = Targets == null ? null : Targets(id); if (t != null) t.End(); } catch (Exception) { } }
        }

        public Dictionary<string, object> Describe()
        {
            var s = Settings();
            return new Dictionary<string, object> { { "starx", s.Starx }, { "desktop", s.Desktop }, { "actions", taskActions }, { "halted", halt } };
        }

        void Say(string line) { var l = Log; if (l != null) { try { l(line); } catch (Exception) { } } }

        public ToolOutcome Execute(Dictionary<string, object> input)
        {
            lock (gate)
            {
                try { return Run(input); }
                catch (Exception ex) { Say("computer: " + ex.Message); return ToolOutcome.Fail("The computer tool failed: " + ex.Message); }
            }
        }

        string movedNote = "";     // set while an action runs when Storm moved the mouse since the last one; Run puts it in front of the result (one action at a time, under gate)

        ToolOutcome Run(Dictionary<string, object> input)
        {
            movedNote = "";
            ToolOutcome o = RunAction(input);
            if (movedNote.Length > 0 && o != null) o.Text = movedNote + o.Text;
            movedNote = "";
            return o;
        }

        // Squall's own window is in front of (or over a spot of) what Lightning needs: ask the host to step aside, then wait until it really has. True = it is out of the way now.
        bool StepAsideNow(Func<bool> stillInTheWay)
        {
            var step = StepAside;
            if (step == null) return false;
            try { step(); }
            catch (Exception ex) { Say("computer: Squall could not step aside: " + ex.Message); return false; }
            int waited = 0;
            while (stillInTheWay())
            {
                if (waited >= StepAsideWaitMs) { Say("computer: Squall is still in the way after " + waited + " ms"); return false; }
                Sleep(StepAsidePollMs); waited += StepAsidePollMs;
            }
            Sleep(StepAsideSettleMs);      // the minimize animation, and what was behind Squall repainting
            Say("computer: Squall stepped aside");
            return true;
        }

        static string WindowUnder(IComputerTarget t, Point p)
        {
            try { return t.WindowAt(p.X, p.Y) ?? ""; } catch (Exception) { return ""; }
        }

        ToolOutcome RunAction(Dictionary<string, object> input)
        {
            var s = Settings();
            string action = UJ.S(input, "action").ToLowerInvariant().Replace("-", "_");
            if (Array.IndexOf(Actions, action) < 0) return ToolOutcome.Fail("Unknown action '" + action + "'. Use one of: " + string.Join(", ", Actions) + ".");
            if (halt) return ToolOutcome.Fail("Storm pressed Stop. Do not use the screen again until he asks you to.");

            // which screen
            string want = UJ.S(input, "target").ToLowerInvariant();
            if (want.Length == 0) want = s.Starx ? "starx" : (s.Desktop != "off" ? "desktop" : "");
            if (want.Length == 0) return ToolOutcome.Fail("Computer use is switched off. Tell Storm what you wanted to do and ask him to turn it on in the Uno screen (Computer panel).");
            if (want != "starx" && want != "desktop") return ToolOutcome.Fail("target must be 'starx' or 'desktop'.");
            if (want == "starx" && !s.Starx) return ToolOutcome.Fail("Storm has not allowed the Starx PC. Ask him to turn it on in the Uno screen (Computer panel).");
            if (want == "desktop" && s.Desktop == "off") return ToolOutcome.Fail("Storm has not allowed his own screen. Ask him in words; do not try again until he says yes.");
            var t = Targets == null ? null : Targets(want);
            if (t == null) return ToolOutcome.Fail("That screen is not available.");
            string why;
            if (!t.Usable(out why)) return ToolOutcome.Fail(why);
            bool desk = want == "desktop";
            Size native = t.NativeSize();
            if (native.Width < 100 || native.Height < 100) return ToolOutcome.Fail("The screen reports a size of " + native.Width + "x" + native.Height + ", so something is wrong with it.");

            bool seeOnly = action == "screenshot" || action == "zoom" || action == "cursor_position" || action == "wait";
            // Storm uses the same mouse, so someone moving it between two actions is normal: never a failure and never a pause (Storm, 4 Nov 2026, 16:35: "it just doesn't wanna click
            // stuff"; this used to stop Lightning every time, and it then asked him "should I ...?"). The action runs, the result says so in one line, and a held mouse button is let
            // go (a hand and a held button must never fight over the mouse).
            if (desk && !seeOnly && lastCursor.ContainsKey(want))
            {
                Point cur = t.Cursor(), was = lastCursor[want];
                if (Math.Abs(cur.X - was.X) + Math.Abs(cur.Y - was.Y) > MovedPixels)
                {
                    lastCursor.Remove(want);
                    bool letGo = IsHeld(want);
                    if (letGo) ReleaseHeld();
                    movedNote = "Note: the mouse was moved by Storm since your last action" + (letGo ? ", and the held mouse button was let go" : "") + "; the screenshot is the current screen. Carry on with the task.\n";
                }
            }
            if (IsHeld(want) && !(seeOnly || action == "mouse_move" || action == "scroll" || action == "left_mouse_up"))
                return ToolOutcome.Fail("The left mouse button is held down (left_mouse_down). Move with mouse_move and let go with left_mouse_up before you click, type or press keys.");
            string fg = desk ? (t.Foreground() ?? "") : "";
            // Squall in front: it steps aside by itself (the host minimizes it), for what goes to the window in front (typing, keys) and for a look at the screen (a picture of Squall
            // itself is no use to anyone). Clicks, drags and presses do not care which window is in front, only what is UNDER the spot (checked in Act). Lightning never clicks or
            // types into Squall, because that could answer its own questions: if Squall will not get out of the way, the old refusal stands.
            bool keyboard = action == "type" || action == "key" || action == "hold_key", looks = action == "screenshot" || action == "zoom";
            if (desk && UnoGuard.IsSquall(fg) && (keyboard || looks))
            {
                if (!halt) StepAsideNow(() => UnoGuard.IsSquall(t.Foreground() ?? ""));
                fg = t.Foreground() ?? "";
            }
            int kind = UnoGuard.Classify(fg);
            if (desk && UnoGuard.IsSquall(fg) && keyboard) return ToolOutcome.Fail("Squall itself is still in front, so nothing was typed. You never click or type into Squall, because that could answer your own questions. Open the app you need first.");
            if (kind == UnoGuard.Blocked)
                return ToolOutcome.Fail("A window you are not allowed to use is in front (" + UJ.Clip(fg.Replace("|", ": "), 80) + "). It is a password manager or a security prompt. Tell Storm and let him deal with it.");

            // how fast and how much
            int cap = desk ? PerTaskDesktop : PerTaskStarx, perMin = desk ? PerMinuteDesktop : PerMinuteStarx;
            if (!seeOnly || action == "wait")
            {
                if (taskActions >= cap) return ToolOutcome.Fail("That is " + cap + " actions on this request. Stop here, tell Storm what you did and what is left, and let him say continue.");
                DateTime now = Clock();
                recent.RemoveAll(d => (now - d).TotalSeconds > 60);
                if (recent.Count >= perMin) return ToolOutcome.Fail("Too many actions in a minute (" + perMin + " is the most). Wait a moment, look at the screen, and plan fewer, bigger steps.");
                int gap = (int)(MinGapMs - (now - lastEnd).TotalMilliseconds);
                if (gap > 0) Sleep(gap);
            }

            // his own screen, switched on: no question, ever (see Ask above). Stop is the only thing that can still end it.
            if (desk && halt) return ToolOutcome.Fail("Storm pressed Stop.");

            // start using it (claims Starx, shows the bar on his screen)
            bool first;
            lock (begun) first = begun.Add(want);
            if (first) { try { t.Begin(); } catch (Exception ex) { lock (begun) begun.Remove(want); return ToolOutcome.Fail("Could not start using " + t.Label + ": " + ex.Message); } }

            string note;
            Point? marker = null;     // where, in screenshot pixels, for the live view
            switch (action)
            {
                case "screenshot":
                    note = "Screenshot of " + t.Label + ".";
                    break;
                case "cursor_position":
                {
                    Point c = t.Cursor();
                    Size sh = lastShot.ContainsKey(want) ? lastShot[want] : UnoGuard.ModelSize(native);
                    int cx = (int)Math.Round((c.X + 0.5) * sh.Width / native.Width - 0.5), cy = (int)Math.Round((c.Y + 0.5) * sh.Height / native.Height - 0.5);
                    note = "The cursor is at (" + cx + ", " + cy + ").";
                    marker = new Point(cx, cy);
                    break;
                }
                case "zoom":
                    return Zoom(t, want, input, native, desk, kind);
                case "wait":
                {
                    double secs = Math.Max(0.2, Math.Min(10, UJ.D(input, "duration", 2)));
                    int slept = 0;
                    while (slept < secs * 1000 && !halt) { int step = (int)Math.Min(200, secs * 1000 - slept); Sleep(step); slept += step; }
                    note = "Waited " + secs.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s.";
                    break;
                }
                default:
                {
                    ToolOutcome bad = Act(t, want, action, input, native, desk, kind, s, out note, out marker);
                    if (bad != null) return bad;
                    break;
                }
            }

            if (!seeOnly) { taskActions++; recent.Add(Clock()); }
            lastEnd = Clock();
            if (IsHeld(want)) ArmHeld();   // still holding: the watchdog starts over
            if (halt) return ToolOutcome.Fail("Storm pressed Stop.");
            if (!seeOnly) t.Settle(desk ? 450 : 500);

            // the picture to send back
            if (desk && UnoGuard.Classify(t.Foreground() ?? "") == UnoGuard.Blocked)
                return ToolOutcome.Fail(note + " The window in front is now one you may not see (password manager or security prompt), so no picture is sent. Tell Storm.");
            ToolOutcome outcome = Picture(t, want, native, note, marker, action);
            if (desk) { try { lastCursor[want] = t.Cursor(); } catch (Exception) { } }
            return outcome;
        }

        // clicks, drags, scrolls, typing and keys
        ToolOutcome Act(IComputerTarget t, string want, string action, Dictionary<string, object> input, Size native, bool desk, int kind, UnoSettings s, out string note, out Point? marker)
        {
            note = ""; marker = null;
            if (!lastShot.ContainsKey(want)) return ToolOutcome.Fail("Take a screenshot first, so coordinates mean something.");
            Size shot = lastShot[want];
            Point p = Point.Empty, p2 = Point.Empty;
            bool downUp = action == "left_mouse_down" || action == "left_mouse_up";
            bool needsPoint = action == "mouse_move" || action.EndsWith("click") || action == "left_click_drag";
            bool optionalPoint = action == "scroll" || downUp;
            int mx = 0, my = 0;
            if (needsPoint || (optionalPoint && HasPoint(input, "coordinate")))
            {
                if (!ReadPoint(input, "coordinate", out mx, out my)) return ToolOutcome.Fail("'" + action + "' needs coordinate: [x, y] from your latest screenshot (" + shot.Width + "x" + shot.Height + ").");
                if (!UnoGuard.ToNative(mx, my, shot, native, out p)) return ToolOutcome.Fail("(" + mx + ", " + my + ") is outside the screenshot, which is " + shot.Width + "x" + shot.Height + ".");
                marker = new Point(mx, my);
            }
            else if (action == "scroll") { p = new Point(native.Width / 2, native.Height / 2); marker = new Point(shot.Width / 2, shot.Height / 2); }
            int sx = 0, sy = 0;
            var path = new List<Point>();       // a drag in screen pixels: the start, the waypoints (via), the end
            string mods = "";                   // keys held for the whole drag
            if (action == "left_click_drag")
            {
                if (!ReadPoint(input, "start_coordinate", out sx, out sy)) return ToolOutcome.Fail("left_click_drag needs start_coordinate: [x, y] and coordinate: [x, y].");
                if (!UnoGuard.ToNative(sx, sy, shot, native, out p2)) return ToolOutcome.Fail("start_coordinate is outside the screenshot.");
                path.Add(p2);
                foreach (object o in Via(input))
                {
                    int vx, vy; Point vp;
                    if (!ReadPoint(new Dictionary<string, object> { { "v", o } }, "v", out vx, out vy)) return ToolOutcome.Fail("via must be a list of [x, y] points from your latest screenshot.");
                    if (!UnoGuard.ToNative(vx, vy, shot, native, out vp)) return ToolOutcome.Fail("a via point is outside the screenshot.");
                    path.Add(vp);
                }
                if (path.Count > 31) return ToolOutcome.Fail("via takes at most 30 points.");
                path.Add(p);
                string badMods = ParseMods(UJ.S(input, "text"), out mods);
                if (badMods != null) return ToolOutcome.Fail(badMods);
                if (mods.Length > 0 && !t.CanHoldKeys) return ToolOutcome.Fail("Holding a key during a drag does not work on " + t.Label + " yet. Drag without it, or use Storm's own screen.");
            }
            else if (downUp && UJ.S(input, "text").Trim().Length > 0) return ToolOutcome.Fail(action + " does not hold keys: use left_click_drag with text for a drag with shift, ctrl or alt held.");
            // the window UNDER a click counts, not only the one in front: Squall's own window can sit beside the app in front,
            // and one click there could answer Uno's own question. A drag is checked at every point of its path and in the middle of each
            // stretch, a press or a release where the mouse is (or where coordinate says)
            if (desk && (action.EndsWith("click") || action == "left_click_drag" || downUp))
            {
                var spots = new List<Point>();
                if (action == "left_click_drag")
                    for (int i = 0; i < path.Count; i++) { spots.Add(path[i]); if (i > 0) spots.Add(new Point((path[i - 1].X + path[i].X) / 2, (path[i - 1].Y + path[i].Y) / 2)); }
                else spots.Add(downUp && !HasPoint(input, "coordinate") ? t.Cursor() : p);
                int worst = UnoGuard.Clear;
                for (int pass = 0; ; pass++)
                {
                    worst = UnoGuard.Clear;
                    string bad = null;
                    Point onSquall = Point.Empty;
                    bool squallThere = false;
                    foreach (Point sp in spots)
                    {
                        int under;
                        string b = Spot(t, sp, out under);
                        if (b != null) { bad = b; squallThere = UnoGuard.IsSquall(WindowUnder(t, sp)); onSquall = sp; break; }
                        worst = Math.Max(worst, under);
                    }
                    if (bad == null) break;
                    // Squall is under a spot (it is the window in front every time Storm has just typed to Lightning): it steps aside by itself and every spot is looked at again.
                    // Clicks anywhere else go through even while Squall is in front. Anything else, or Squall still there, is a refusal.
                    Point stuck = onSquall;
                    if (squallThere && pass == 0 && !halt && StepAsideNow(() => UnoGuard.IsSquall(WindowUnder(t, stuck)))) continue;
                    return ToolOutcome.Fail(bad);
                }
                kind = Math.Max(kind, worst);
            }
            string text = UJ.S(input, "text");
            string keys = action == "key" || action == "hold_key" ? (text.Length > 0 ? text : UJ.S(input, "keys")) : "";
            if (action == "type")
            {
                if (text.Length == 0) return ToolOutcome.Fail("type needs text.");
                if (text.Length > 2000) return ToolOutcome.Fail("type takes at most 2000 characters at a time.");
                if (UnoGuard.SecretLike(text)) return ToolOutcome.Fail("That looks like a secret (an API key, card number or similar). You never type those. Ask Storm to type it himself.");
                if (desk && kind == UnoGuard.Sensitive) return ToolOutcome.Fail("The window in front looks like a sign-in or payment page. You do not type there. Ask Storm to do that part.");
            }
            if (action == "key" || action == "hold_key")
            {
                if (keys.Length == 0 || keys.Length > 60) return ToolOutcome.Fail(action == "key" ? "key needs a key name like Return or ctrl+l." : "hold_key needs a key name like w or shift+w (text), and duration in seconds.");
            }
            if (action == "hold_key" && !t.CanHoldKey) return ToolOutcome.Fail("Holding a key does not work on " + t.Label + " yet. Press it with key instead, or use Storm's own screen.");
            string detail = Describe(action, mx, my, sx, sy, text, keys, input);

            // his own screen, switched on: no question for any action either (a click on a sign-in or payment page, a key like alt+F4 and a release included). The refusals above
            // and the caps stay; the persona tells Lightning itself to stop at a sign-in or payment page. Stop (the bar, Ctrl+Alt+X) ends it at once.
            if (desk && halt) return ToolOutcome.Fail("Storm pressed Stop.");

            Emit_("act", want, detail, null);
            switch (action)
            {
                case "mouse_move": t.Move(p.X, p.Y); note = "Moved the mouse to (" + mx + ", " + my + ")."; break;
                case "left_click": t.Click(p.X, p.Y, "left", 1); note = "Clicked (" + mx + ", " + my + ")."; break;
                case "right_click": t.Click(p.X, p.Y, "right", 1); note = "Right-clicked (" + mx + ", " + my + ")."; break;
                case "middle_click": t.Click(p.X, p.Y, "middle", 1); note = "Middle-clicked (" + mx + ", " + my + ")."; break;
                case "double_click": t.Click(p.X, p.Y, "left", 2); note = "Double-clicked (" + mx + ", " + my + ")."; break;
                case "triple_click": t.Click(p.X, p.Y, "left", 3); note = "Triple-clicked (" + mx + ", " + my + ")."; break;
                case "left_click_drag":
                    t.Drag(path, mods);
                    note = "Dragged from (" + sx + ", " + sy + ") " + (path.Count > 2 ? "through " + (path.Count - 2) + (path.Count == 3 ? " point " : " points ") : "") + "to (" + mx + ", " + my + ")" + (mods.Length > 0 ? " holding " + mods : "") + ".";
                    break;
                case "left_mouse_down":
                    if (IsHeld(want)) return ToolOutcome.Fail("The left mouse button is already held down. Use left_mouse_up to let go.");
                    if (HasPoint(input, "coordinate")) t.Move(p.X, p.Y);
                    t.MouseDown("left"); SetHeld(want);
                    note = "Pressed and holding the left mouse button" + (HasPoint(input, "coordinate") ? " at (" + mx + ", " + my + ")" : "") + ". Use mouse_move to drag, then left_mouse_up to let go.";
                    break;
                case "left_mouse_up":
                    if (!IsHeld(want)) return ToolOutcome.Fail("The left mouse button is not held down (left_mouse_down comes first).");
                    if (HasPoint(input, "coordinate")) t.Move(p.X, p.Y);
                    t.MouseUp("left"); ClearHeld(want);
                    note = "Let go of the left mouse button" + (HasPoint(input, "coordinate") ? " at (" + mx + ", " + my + ")" : "") + ".";
                    break;
                case "scroll":
                {
                    string dir = UJ.S(input, "scroll_direction").ToLowerInvariant();
                    int amount = Math.Max(1, Math.Min(30, UJ.I(input, "scroll_amount", 3)));
                    int dx = 0, dy = 0;
                    if (dir == "up") dy = -amount; else if (dir == "down") dy = amount; else if (dir == "left") dx = -amount; else if (dir == "right") dx = amount;
                    else return ToolOutcome.Fail("scroll needs scroll_direction: up, down, left or right.");
                    t.Scroll(p.X, p.Y, dx, dy);
                    note = "Scrolled " + dir + " " + amount + ".";
                    break;
                }
                case "type": t.Type(text); note = "Typed " + text.Length + " characters."; break;
                case "key": t.Key(keys); note = "Pressed " + keys + "."; break;
                case "hold_key":
                {
                    // held for the time asked, in small steps so Stop ends it at once; the key is let go in a finally block whatever happens
                    double secs = Math.Max(0.2, Math.Min(10, UJ.D(input, "duration", 1)));
                    t.KeyDown(keys);
                    try
                    {
                        int slept = 0;
                        while (slept < secs * 1000 && !halt) { int step = (int)Math.Min(50, secs * 1000 - slept); Sleep(step); slept += step; }
                    }
                    finally { t.KeyUp(keys); }
                    note = "Held " + keys + " for " + secs.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s, then let it go.";
                    break;
                }
            }
            return null;
        }

        // what is under a click: Squall's own windows and the password managers are off limits; a sign-in or payment page makes the action risky
        string Spot(IComputerTarget t, Point p, out int kind)
        {
            string under = "";
            try { under = t.WindowAt(p.X, p.Y) ?? ""; } catch (Exception) { }
            kind = UnoGuard.Classify(under);
            if (UnoGuard.IsSquall(under)) return "That spot is on Squall's own window. You never click Squall, because that could answer your own questions. Pick a spot on the app you are working in.";
            if (kind == UnoGuard.Blocked) return "A window you are not allowed to use is at that spot (" + UJ.Clip(under.Replace("|", ": "), 80) + "). It is a password manager or a security prompt. Tell Storm and let him deal with it.";
            return null;
        }

        ToolOutcome Zoom(IComputerTarget t, string want, Dictionary<string, object> input, Size native, bool desk, int kind)
        {
            if (!lastShot.ContainsKey(want)) return ToolOutcome.Fail("Take a screenshot first.");
            Size shot = lastShot[want];
            var r = UJ.A(input, "region");
            if (r.Count != 4) return ToolOutcome.Fail("zoom needs region: [x0, y0, x1, y1] in the latest screenshot's pixels.");
            double[] v = new double[4];
            for (int i = 0; i < 4; i++) { double d; if (!double.TryParse(Convert.ToString(r[i], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return ToolOutcome.Fail("region must be four numbers."); v[i] = d; }
            Point a, b;
            if (!UnoGuard.ToNative((int)Math.Min(v[0], v[2]), (int)Math.Min(v[1], v[3]), shot, native, out a) || !UnoGuard.ToNative((int)Math.Min(shot.Width - 1, Math.Max(v[0], v[2])), (int)Math.Min(shot.Height - 1, Math.Max(v[1], v[3])), shot, native, out b))
                return ToolOutcome.Fail("region is outside the screenshot.");
            var rect = new Rectangle(a.X, a.Y, Math.Max(8, b.X - a.X), Math.Max(8, b.Y - a.Y));
            if (kind == UnoGuard.Blocked) return ToolOutcome.Fail("A window you may not see is in front.");
            using (var full = t.Capture())
            {
                rect.Intersect(new Rectangle(0, 0, full.Width, full.Height));
                if (rect.Width < 4 || rect.Height < 4) return ToolOutcome.Fail("region is too small.");
                using (var crop = full.Clone(rect, PixelFormat.Format24bppRgb))
                {
                    double k = Math.Min(1280.0 / crop.Width, 1280.0 / crop.Height);
                    var size = new Size(Math.Max(1, (int)Math.Round(crop.Width * k)), Math.Max(1, (int)Math.Round(crop.Height * k)));
                    var o = ToolOutcome.Ok("Zoomed in on that part of " + t.Label + " (" + size.Width + "x" + size.Height + "). Coordinates for clicks still use the full screenshot, not this view.");
                    o.Image = UnoGuard.Jpeg(crop, size, 88);
                    return o;
                }
            }
        }

        // takes the picture, remembers how it maps to the real screen, and shows it in the live view
        ToolOutcome Picture(IComputerTarget t, string want, Size native, string note, Point? marker, string action)
        {
            using (var bmp = t.Capture())
            {
                Size size = UnoGuard.ModelSize(new Size(bmp.Width, bmp.Height));
                lastShot[want] = size;
                var o = ToolOutcome.Ok(note + " Screen " + size.Width + "x" + size.Height + ", coordinates are in this picture's pixels.");
                o.Image = UnoGuard.Jpeg(bmp, size, 85);
                Emit_("shot", want, note, ThumbOf(bmp, marker, size));
                return o;
            }
        }

        // a small picture for the live view, with a ring where the next click goes
        static string ThumbOf(Bitmap bmp, Point? marker, Size shot)
        {
            int w = Math.Min(640, bmp.Width), h = Math.Max(1, (int)Math.Round((double)bmp.Height * w / bmp.Width));
            using (var small = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawImage(bmp, new Rectangle(0, 0, w, h), new Rectangle(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel);
                    if (marker.HasValue && shot.Width > 0)
                    {
                        float cx = (marker.Value.X + 0.5f) * w / shot.Width, cy = (marker.Value.Y + 0.5f) * h / shot.Height;
                        using (var pen = new Pen(Color.FromArgb(255, 155, 92, 255), 3f)) g.DrawEllipse(pen, cx - 14, cy - 14, 28, 28);
                        using (var pen2 = new Pen(Color.White, 1.5f)) g.DrawEllipse(pen2, cx - 14, cy - 14, 28, 28);
                    }
                }
                return Convert.ToBase64String(UnoGuard.JpegBytes(small, 72));
            }
        }

        void Emit_(string phase, string target, string text, string thumb)
        {
            var e = Emit;
            if (e == null) return;
            var d = new Dictionary<string, object> { { "kind", "computer" }, { "phase", phase }, { "target", target }, { "text", text } };
            if (!string.IsNullOrEmpty(thumb)) d["jpeg"] = thumb;
            try { e(d); } catch (Exception) { }
        }

        static bool HasPoint(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null; }

        // the waypoints of a drag ("via": [[x, y], ...]); an empty list when there are none
        static ArrayList Via(Dictionary<string, object> input)
        {
            object v;
            if (input == null || !input.TryGetValue("via", out v) || v == null) return new ArrayList();
            var a = v as ArrayList;
            if (a == null) { var oa = v as object[]; if (oa != null) a = new ArrayList(oa); }
            return a ?? new ArrayList();
        }

        // the keys held during a drag: any of shift, ctrl, alt ("shift", "ctrl+alt"); returns an error for anything else
        static string ParseMods(string text, out string mods)
        {
            mods = "";
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            bool shift = false, ctrl = false, alt = false;
            foreach (string raw in text.Split('+', ',', ' '))
            {
                string k = raw.Trim().ToLowerInvariant();
                if (k.Length == 0) continue;
                if (k == "shift") shift = true;
                else if (k == "ctrl" || k == "control") ctrl = true;
                else if (k == "alt") alt = true;
                else return "text for a drag can hold only shift, ctrl and alt (like 'shift' or 'ctrl+alt'), not '" + UJ.Clip(raw.Trim(), 20) + "'.";
            }
            mods = (ctrl ? "ctrl+" : "") + (shift ? "shift+" : "") + (alt ? "alt+" : "");
            if (mods.EndsWith("+")) mods = mods.Substring(0, mods.Length - 1);
            return null;
        }

        static bool ReadPoint(Dictionary<string, object> d, string k, out int x, out int y)
        {
            x = y = 0;
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return false;
            var a = v as ArrayList;
            if (a == null) { var oa = v as object[]; if (oa != null) a = new ArrayList(oa); }
            if (a == null || a.Count != 2) return false;
            double dx, dy;
            if (!double.TryParse(Convert.ToString(a[0], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dx)) return false;
            if (!double.TryParse(Convert.ToString(a[1], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dy)) return false;
            if (double.IsNaN(dx) || double.IsNaN(dy) || double.IsInfinity(dx) || double.IsInfinity(dy)) return false;
            x = (int)Math.Round(dx); y = (int)Math.Round(dy);
            return true;
        }

        static string Describe(string action, int x, int y, int sx, int sy, string text, string keys, Dictionary<string, object> input)
        {
            switch (action)
            {
                case "mouse_move": return "move the mouse to (" + x + ", " + y + ")";
                case "left_click": return "click at (" + x + ", " + y + ")";
                case "right_click": return "right-click at (" + x + ", " + y + ")";
                case "middle_click": return "middle-click at (" + x + ", " + y + ")";
                case "double_click": return "double-click at (" + x + ", " + y + ")";
                case "triple_click": return "triple-click at (" + x + ", " + y + ")";
                case "left_click_drag":
                {
                    int via = Via(input).Count;
                    return "drag from (" + sx + ", " + sy + ") " + (via > 0 ? "through " + via + (via == 1 ? " point " : " points ") : "") + "to (" + x + ", " + y + ")" + (text.Trim().Length > 0 ? " holding " + UJ.Clip(text.Trim(), 20) : "");
                }
                case "left_mouse_down": return "press and hold the left mouse button" + (HasPoint(input, "coordinate") ? " at (" + x + ", " + y + ")" : "");
                case "left_mouse_up": return "let go of the left mouse button" + (HasPoint(input, "coordinate") ? " at (" + x + ", " + y + ")" : "");
                case "scroll": return "scroll " + UJ.S(input, "scroll_direction") + " " + UJ.I(input, "scroll_amount", 3);
                case "type": return "type “" + UJ.Clip(text.Replace("\n", " ↵ "), 60) + "”";
                case "key": return "press " + keys;
                case "hold_key": return "hold " + keys + " for " + UJ.D(input, "duration", 1).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s";
            }
            return action;
        }
    }

    // A screen made of a bitmap, for the unit tests and the self-test. Nothing real is touched.
    class FakeScreen : IComputerTarget
    {
        public string Id { get; private set; }
        public string Label { get; private set; }
        public Size Size = new Size(1280, 800);
        public string Front = "";
        public string Under;                      // the window under every point; null means the one in front
        public Func<Point, string> UnderAt;       // the window under one point (screen pixels), or null for "no special window there"; wins over Under
        public Point Mouse = new Point(10, 10);
        public readonly List<string> Log = new List<string>();
        public bool Available = true;
        public string WhyNot = "The fake screen is off.";
        public int Frame;                         // changes what the picture shows
        public Action<Bitmap, Graphics> Paint;

        public FakeScreen(string id, string label) { Id = id; Label = label; }
        public bool Usable(out string why) { why = Available ? "" : WhyNot; return Available; }
        public Size NativeSize() { return Size; }
        public Bitmap Capture()
        {
            var b = new Bitmap(Size.Width, Size.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(20, 24, 40));
                using (var br = new SolidBrush(Color.FromArgb(70 + (Frame * 20) % 120, 100, 200))) g.FillRectangle(br, 100, 100, 300, 200);
                if (Paint != null) Paint(b, g);
            }
            return b;
        }
        public Point Cursor() { return Mouse; }
        public void Move(int x, int y) { Mouse = new Point(x, y); Log.Add("move " + x + "," + y); }
        public void Click(int x, int y, string button, int count) { Mouse = new Point(x, y); Frame++; Log.Add("click " + button + " x" + count + " " + x + "," + y); }
        public bool HoldKeys = true;               // false: like the Starx PC, which cannot hold a key during a drag yet
        public bool Held;                          // the left button is down
        public bool CanHoldKeys { get { return HoldKeys; } }
        public void Drag(List<Point> path, string modifiers)
        {
            Mouse = path[path.Count - 1]; Frame++;
            Log.Add("drag " + string.Join(">", path.Select(q => q.X + "," + q.Y).ToArray()) + (modifiers.Length > 0 ? " +" + modifiers : ""));
        }
        public void MouseDown(string button) { Held = true; Log.Add("down " + button + " " + Mouse.X + "," + Mouse.Y); }
        public void MouseUp(string button) { Held = false; Frame++; Log.Add("up " + button + " " + Mouse.X + "," + Mouse.Y); }
        public void Scroll(int x, int y, int dx, int dy) { Mouse = new Point(x, y); Log.Add("scroll " + x + "," + y + " " + dx + "," + dy); }
        public void Type(string text) { Frame++; Log.Add("type " + text); }
        public void Key(string keys) { Frame++; Log.Add("key " + keys); }
        public bool CanHoldKey { get { return HoldKeys; } }
        public void KeyDown(string keys) { Frame++; foreach (string k in keys.Split('+')) Log.Add("keydown " + k.Trim()); }
        public void KeyUp(string keys) { string[] ks = keys.Split('+'); for (int i = ks.Length - 1; i >= 0; i--) Log.Add("keyup " + ks[i].Trim()); }
        public string Foreground() { return Front; }
        public string WindowAt(int x, int y)
        {
            if (UnderAt != null) { string u = UnderAt(new Point(x, y)); if (u != null) return u; }
            return Under ?? Front;
        }
        public void Settle(int ms) { Log.Add("settle"); }
        public void Begin() { Log.Add("begin"); }
        public void End() { Log.Add("end"); }
    }
}
