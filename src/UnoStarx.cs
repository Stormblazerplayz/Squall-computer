// Squall Uno: the Starx PC (Squall's own virtual machine, the Orbit PC) as a screen Uno can use. It reads the machine's shared-memory picture and
// sends input over its control pipe, the same way the Starx tab does for Storm. Input goes in as the bot "Uno", so a desktop another bot
// holds stays theirs. C# 5 only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace Squall
{
    // the Starx tab's code, extended (OrbitPcView is partial)
    static partial class OrbitPcView
    {
        internal static bool UnoState(out int w, out int h, out string state, out int desk)
        {
            var s = Status(false, "");
            state = (s["state"] as string) ?? "off";
            w = s.ContainsKey("w") ? Convert.ToInt32(s["w"]) : 1280;
            h = s.ContainsKey("h") ? Convert.ToInt32(s["h"]) : 800;
            desk = s.ContainsKey("desk") ? Convert.ToInt32(s["desk"]) : 0;
            return state == "running";
        }

        // the guest's whole screen as a bitmap, or null when Starx is off
        internal static Bitmap UnoFrame()
        {
            MemoryMappedFile mmf;
            try { mmf = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read); } catch (Exception) { return null; }
            try
            {
                using (var head = mmf.CreateViewAccessor(0, HeaderBytes, MemoryMappedFileAccess.Read))
                {
                    if (head.ReadInt32(0) != Magic || head.ReadInt32(4) != 1 || head.ReadInt32(20) != 1) return null;
                    int w = head.ReadInt32(8), h = head.ReadInt32(12), stride = head.ReadInt32(16), state = head.ReadInt32(32);
                    if (state != 2 || w <= 0 || h <= 0 || w > 8192 || h > 8192 || stride < w * 4) return null;
                    var pixels = new byte[stride * h];
                    using (var view = mmf.CreateViewAccessor(PixelsAt, pixels.Length, MemoryMappedFileAccess.Read))
                        view.ReadArray<byte>(0, pixels, 0, pixels.Length);
                    var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                    BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                    try { for (int y = 0; y < h; y++) Marshal.Copy(pixels, y * stride, IntPtr.Add(data.Scan0, y * data.Stride), w * 4); }
                    finally { bmp.UnlockBits(data); }
                    return bmp;
                }
            }
            catch (Exception) { return null; }
            finally { mmf.Dispose(); }
        }

        // one request on the control pipe; throws with Starx's own words when it refuses
        internal static void UnoOp(string json, int waitMs, string what)
        {
            var r = Call(json, waitMs, what);
            if (!(r.ContainsKey("ok") && r["ok"] is bool && (bool)r["ok"]))
                throw new InvalidOperationException(r.ContainsKey("error") ? Convert.ToString(r["error"]) : "Starx did not answer " + what + ".");
        }

        internal static string UnoJson(string s) { return Json(s); }
    }

    class StarxTarget : IComputerTarget
    {
        int w = 1280, h = 800, deskNo = 1;
        Point cursor = new Point(0, 0);

        public string Id { get { return "starx"; } }
        public string Label { get { return "the Starx PC"; } }

        public bool Usable(out string why)
        {
            int ww, hh, desk; string st;
            if (!OrbitPcView.UnoState(out ww, out hh, out st, out desk))
            {
                why = "The Starx PC is " + (st == "booting" ? "still starting" : "off") + ". Ask Storm to press Start on the Starx tab, then try again.";
                return false;
            }
            w = ww; h = hh; if (desk > 0) deskNo = desk;
            why = "";
            return true;
        }

        public Size NativeSize() { return new Size(w, h); }

        public Bitmap Capture()
        {
            var b = OrbitPcView.UnoFrame();
            if (b == null) throw new InvalidOperationException("The Starx screen is not available.");
            return b;
        }

        public Point Cursor() { return cursor; }

        static string Req(string op, string rest)
        {
            return "{\"id\":1,\"op\":\"" + op + "\",\"bot\":\"Lightning\"" + (rest.Length > 0 ? "," + rest : "") + "}";
        }

        static string Pt(int x, int y) { return "\"x\":" + x + ",\"y\":" + y; }

        public void Move(int x, int y) { OrbitPcView.UnoOp(Req("input.move", Pt(x, y)), 2000, "the mouse move"); cursor = new Point(x, y); }

        public void Click(int x, int y, string button, int count)
        {
            foreach (Point w in DesktopTarget.WigglePoints(x, y)) { Move(w.X, w.Y); System.Threading.Thread.Sleep(DesktopTarget.WiggleStepMs); }
            OrbitPcView.UnoOp(Req("input.click", Pt(x, y) + ",\"button\":\"" + button + "\",\"count\":" + count), 2500, "the click");
            cursor = new Point(x, y);
        }

        // The Starx guest has no operation that holds a key, so a drag here cannot hold shift, ctrl or alt (CanHoldKeys is false and the runner
        // refuses before it gets here). The button goes down on the first point, the pointer walks the path (a few moves per stretch: each
        // move is one round trip on the control pipe) and the button comes up on the last point; a failure half way still lets go.
        public bool CanHoldKeys { get { return false; } }

        static string ButtonJson(string button) { return "\"button\":\"" + (button == "right" || button == "middle" ? button : "left") + "\""; }

        public void Drag(List<Point> path, string modifiers)
        {
            if (!string.IsNullOrEmpty(modifiers)) throw new InvalidOperationException("The Starx PC cannot hold a key during a drag yet.");
            if (path == null || path.Count < 2) throw new InvalidOperationException("A drag needs a start and an end.");
            bool down = false;
            try
            {
                OrbitPcView.UnoOp(Req("input.move", Pt(path[0].X, path[0].Y)), 2000, "the drag start");
                cursor = path[0];
                OrbitPcView.UnoOp(Req("input.down", ButtonJson("left")), 2000, "the drag start");
                down = true;
                for (int s = 1; s < path.Count; s++)
                {
                    Point a = path[s - 1], b = path[s];
                    double dx = b.X - a.X, dy = b.Y - a.Y;
                    int n = Math.Max(2, Math.Min(8, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / 100.0)));
                    for (int i = 1; i <= n; i++)
                    {
                        var q = new Point(a.X + (int)Math.Round(dx * i / n), a.Y + (int)Math.Round(dy * i / n));
                        OrbitPcView.UnoOp(Req("input.move", Pt(q.X, q.Y)), 2000, "the drag");
                        cursor = q;
                    }
                }
                OrbitPcView.UnoOp(Req("input.up", ButtonJson("left")), 2000, "the drag end");
                down = false;
            }
            finally
            {
                if (down) { try { OrbitPcView.UnoOp(Req("input.up", ButtonJson("left")), 2000, "the drag end"); } catch (Exception) { } }
            }
        }

        // a press and a release of their own, for a path the agent steers itself (mouse_move in between)
        public void MouseDown(string button) { OrbitPcView.UnoOp(Req("input.down", ButtonJson(button)), 2000, "the mouse press"); }
        public void MouseUp(string button) { OrbitPcView.UnoOp(Req("input.up", ButtonJson(button)), 2000, "the mouse release"); }

        public void Scroll(int x, int y, int dx, int dy)
        {
            OrbitPcView.UnoOp(Req("input.scroll", Pt(x, y) + ",\"dy\":" + dy + ",\"dx\":" + dx), 2000, "the scroll");
            cursor = new Point(x, y);
        }

        public void Type(string text)
        {
            for (int i = 0; i < text.Length; i += 400)
            {
                string part = text.Substring(i, Math.Min(400, text.Length - i));
                OrbitPcView.UnoOp(Req("input.type", "\"text\":" + OrbitPcView.UnoJson(part)), 6000 + part.Length * 40, "the typing");
            }
        }

        // xdotool key names; a few common spellings are translated
        public static string KeyName(string keys)
        {
            var parts = new List<string>();
            foreach (string raw in (keys ?? "").Split('+'))
            {
                string k = raw.Trim();
                string l = k.ToLowerInvariant().Replace("_", "").Replace("-", "");
                string m;
                switch (l)
                {
                    case "enter": case "return": m = "Return"; break;
                    case "esc": case "escape": m = "Escape"; break;
                    case "backspace": m = "BackSpace"; break;
                    case "del": case "delete": m = "Delete"; break;
                    case "pageup": case "prior": m = "Page_Up"; break;
                    case "pagedown": case "next": m = "Page_Down"; break;
                    case "control": case "ctrl": case "controll": m = "ctrl"; break;
                    case "win": case "windows": case "meta": case "cmd": case "command": case "super": m = "super"; break;
                    case "option": case "alt": m = "alt"; break;
                    case "up": m = "Up"; break;
                    case "down": m = "Down"; break;
                    case "left": m = "Left"; break;
                    case "right": m = "Right"; break;
                    case "tab": m = "Tab"; break;
                    case "space": m = "space"; break;
                    case "home": m = "Home"; break;
                    case "end": m = "End"; break;
                    default: m = k; break;
                }
                parts.Add(m);
            }
            return string.Join("+", parts.ToArray());
        }

        public void Key(string keys) { OrbitPcView.UnoOp(Req("input.key", "\"keys\":" + OrbitPcView.UnoJson(KeyName(keys))), 3000, "the key"); }

        // The Starx guest has no operation that holds a key down (its input ops are press-and-release only), so a hold is refused here and nothing is sent.
        // Pressing a key (Key) still works. Holding a key on the Starx PC needs the Starx runner to gain key-down and key-up operations first.
        public bool CanHoldKey { get { return false; } }
        public void KeyDown(string keys) { throw new System.InvalidOperationException("Holding a key does not work on the Starx PC yet."); }
        public void KeyUp(string keys) { }

        public string Foreground() { return ""; }
        public string WindowAt(int x, int y) { return ""; }

        public void Settle(int ms)
        {
            try { OrbitPcView.UnoOp(Req("screen.wait", "\"quiet_ms\":300,\"timeout_ms\":" + Math.Max(500, ms)), Math.Max(500, ms) + 1500, "the screen to settle"); }
            catch (Exception) { System.Threading.Thread.Sleep(Math.Min(ms, 500)); }
        }

        public void Begin()
        {
            int ww, hh, desk; string st;
            OrbitPcView.UnoState(out ww, out hh, out st, out desk);
            if (desk > 0) deskNo = desk;
            try { OrbitPcView.UnoOp(Req("claim", "\"desktop\":" + deskNo + ",\"lease_s\":300"), 2500, "the claim"); }
            catch (InvalidOperationException ex) { throw new InvalidOperationException("Starx is being used by another bot right now (" + ex.Message + ")."); }
        }

        public void End()
        {
            try { OrbitPcView.UnoOp(Req("release", ""), 2000, "the release"); } catch (Exception) { }
        }
    }
}
