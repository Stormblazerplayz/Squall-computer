using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Squall
{
    // The Starx tab's view of an Orbit PC (OrbitPC\docs\ORBIT_PC_V1.md, section 4). It reads the VM's shared-memory header and picture and
    // the last desktop snapshots, and forwards Storm's clicks, typing and keys over the control pipe. Since 27 Oct it shows Squall's own
    // machine, "squall" (OrbitPC\orbitpc-squall.json, own data disk), and can start and stop that one; Nimbus's "orbit" is never touched
    // (Storm, 27 Oct: "Get Starx in Squall and get a Squall session running in it").
    static partial class OrbitPcView   // partial: UnoStarx.cs adds the screen and keys Squall Uno uses (Uno's Computer Use on the Starx PC)
    {
        const int Magic = 0x5342524F;                             // the bytes O R B S
        const int HeaderBytes = 1152;                             // through the desktops table: 128 + 16 x 64
        const long PixelsAt = 0x10000;
        static readonly string OrbitDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "Projects", "OrbitPC");

        // The machine's name: "squall" unless SQUALL_STARX_VM or %APPDATA%\Squall\starx-vm.txt names another
        static string vmName;
        public static string Name
        {
            get
            {
                if (vmName != null) return vmName;
                string n = Environment.GetEnvironmentVariable("SQUALL_STARX_VM");
                try
                {
                    string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Squall", "starx-vm.txt");
                    if (string.IsNullOrEmpty(n) && File.Exists(f)) n = File.ReadAllText(f).Trim();
                }
                catch (Exception) { }
                if (string.IsNullOrEmpty(n) || n.IndexOfAny(new[] { '\\', '/', ' ', '"', ':' }) >= 0) n = "squall";
                vmName = n;
                return vmName;
            }
        }
        static string MapName { get { return "Local\\orbitpc-" + Name + "-screen"; } }
        static string PipeName { get { return "orbitpc-" + Name; } }
        static string ConfigPath { get { return Path.Combine(OrbitDir, "orbitpc-" + Name + ".json"); } }

        // The Orbit PC now. The picture comes only while it runs and differs from the page's copy (have is the key the page holds).
        public static Dictionary<string, object> Read(Dictionary<string, object> a)
        {
            string have = a.ContainsKey("have") && a["have"] != null ? a["have"].ToString() : "";
            var r = Status(true, have);
            r["vm"] = Name;
            r["canStart"] = File.Exists(ConfigPath);
            return r;
        }

        // A click on the live picture, sent as Storm's own input: the bots' claims never refuse the human, and the contract says so.
        public static Dictionary<string, object> Click(Dictionary<string, object> a)
        {
            int x = IntArg(a, "x"), y = IntArg(a, "y");
            var s = Status(false, "");
            if (!"running".Equals(s["state"])) return Fail("Starx is off, so there is nothing to click.");
            int w = (int)s["w"], h = (int)s["h"];
            if (x < 0 || y < 0 || x >= w || y >= h) return Fail("That point is off the screen.");
            return Call("{\"id\":1,\"op\":\"input.click\",\"x\":" + x + ",\"y\":" + y + ",\"button\":\"left\"}", 2000, "the click");
        }

        // Text Storm types on the Starx tab (keyboard passthrough), as typed characters
        public static Dictionary<string, object> Type(Dictionary<string, object> a)
        {
            string text = a.ContainsKey("text") && a["text"] != null ? a["text"].ToString() : "";
            if (text.Length == 0) return Fail("Nothing to type.");
            if (text.Length > 2000) text = text.Substring(0, 2000);
            if (!Running()) return Fail("Starx is off, so there is nothing to type into.");
            return Call("{\"id\":1,\"op\":\"input.type\",\"text\":" + Json(text) + "}", 5000 + text.Length * 40, "the typing");
        }

        // One key or chord in xdotool names (Return, BackSpace, ctrl+c, alt+F4)
        public static Dictionary<string, object> Key(Dictionary<string, object> a)
        {
            string keys = a.ContainsKey("keys") && a["keys"] != null ? a["keys"].ToString() : "";
            if (keys.Length == 0 || keys.Length > 60) return Fail("That key has no name.");
            if (!Running()) return Fail("Starx is off, so there is nothing to type into.");
            return Call("{\"id\":1,\"op\":\"input.key\",\"keys\":" + Json(keys) + "}", 3000, "the key");
        }

        // Start Squall's machine: orbitvm run with OrbitPC\orbitpc-<name>.json, hidden, its output in OrbitPC\run\<name>\
        public static Dictionary<string, object> Start(Dictionary<string, object> a)
        {
            var s = Status(false, "");
            string st = s["state"] as string;
            if (st == "running" || st == "booting") return new Dictionary<string, object> { { "ok", true }, { "already", true } };
            if (!File.Exists(ConfigPath)) return Fail("There is no " + ConfigPath + ", so Squall can't start this machine.");
            try
            {
                string dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "dotnet.exe");
                if (!File.Exists(dotnet)) dotnet = "dotnet";
                string log = Path.Combine(OrbitDir, "run", Name);
                Directory.CreateDirectory(log);
                var psi = new ProcessStartInfo("cmd.exe", "/c \"\"" + dotnet + "\" out\\orbitvm.dll run --config \"" + ConfigPath + "\" > \"" + Path.Combine(log, "vm.out.txt") + "\" 2> \"" + Path.Combine(log, "vm.err.txt") + "\"\"")
                {
                    WorkingDirectory = OrbitDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                Process.Start(psi);
                return new Dictionary<string, object> { { "ok", true } };
            }
            catch (Exception ex) { return Fail("Could not start Starx: " + ex.Message); }
        }

        // Stop it the clean way (power.stop, graceful: the guest shuts down and the runner exits)
        public static Dictionary<string, object> Stop(Dictionary<string, object> a)
        {
            var s = Status(false, "");
            string st = s["state"] as string;
            if (st != "running" && st != "booting") return new Dictionary<string, object> { { "ok", true }, { "already", true } };
            return Call("{\"id\":1,\"op\":\"power.stop\",\"graceful\":true}", 15000, "stop");
        }

        static bool Running() { return "running".Equals(Status(false, "")["state"]); }

        static Dictionary<string, object> Fail(string why) { return new Dictionary<string, object> { { "ok", false }, { "error", why } }; }

        // One request line on the control pipe, one reply back
        static Dictionary<string, object> Call(string json, int waitMs, string what)
        {
            var r = new Dictionary<string, object> { { "ok", false } };
            try
            {
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut))
                {
                    pipe.Connect(1000);
                    var utf8 = new UTF8Encoding(false);
                    byte[] msg = utf8.GetBytes(json + "\n");
                    pipe.Write(msg, 0, msg.Length);
                    pipe.Flush();
                    var buf = new byte[8192];
                    Task<int> read = Task.Run(() => pipe.Read(buf, 0, buf.Length));
                    if (!read.Wait(waitMs)) { r["error"] = "Starx did not answer " + what + "."; return r; }
                    string reply = utf8.GetString(buf, 0, read.Result);
                    if (reply.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0) r["ok"] = true;
                    else r["error"] = "Starx refused " + what + ".";
                }
            }
            catch (Exception ex) { r["error"] = "Could not reach Starx: " + ex.Message; }
            return r;
        }

        static string Json(string s)
        {
            var b = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"') b.Append("\\\"");
                else if (c == '\\') b.Append("\\\\");
                else if (c == '\n') b.Append("\\n");
                else if (c == '\r') b.Append("\\r");
                else if (c == '\t') b.Append("\\t");
                else if (c < 0x20 || c > 0x7e) b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            return b.Append('"').ToString();
        }

        static Dictionary<string, object> Status(bool withPicture, string have)
        {
            var r = Off();
            MemoryMappedFile mmf = null;
            try { mmf = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read); }
            catch (Exception) { mmf = null; }   // no section: the VM is not running
            if (mmf != null)
            {
                try
                {
                    using (var head = mmf.CreateViewAccessor(0, HeaderBytes, MemoryMappedFileAccess.Read))
                    {
                        if (head.ReadInt32(0) == Magic && head.ReadInt32(4) == 1 && head.ReadInt32(20) == 1)
                        {
                            int w = head.ReadInt32(8), h = head.ReadInt32(12), stride = head.ReadInt32(16), state = head.ReadInt32(32);
                            long frame = head.ReadInt64(24);
                            long beat1 = head.ReadInt64(48);
                            Thread.Sleep(60);
                            bool beating = head.ReadInt64(48) != beat1;   // the VM refreshes its heartbeat about every 8 ms; a frozen one means it is gone
                            bool running = beating && state == 2 && w > 0 && h > 0 && stride >= w * 4;
                            r["w"] = w; r["h"] = h; r["frame"] = frame;
                            r["desk"] = head.ReadInt32(36);
                            r["claim"] = Text(head, 64, 64);
                            r["desks"] = Desks(head);
                            r["state"] = !beating ? "off" : state == 2 ? "running" : state == 1 ? "booting" : state == 3 ? "stopped" : "off";
                            if (running)
                            {
                                if (withPicture && have != frame.ToString())
                                {
                                    r["image"] = Picture(mmf, w, h, stride);
                                    r["imageKey"] = frame.ToString();
                                }
                                else r["imageKey"] = frame.ToString();
                            }
                        }
                    }
                }
                catch (Exception) { }
                finally { mmf.Dispose(); }
            }
            if ((r["state"] as string) != "running") Snapshot(r, have);
            return r;
        }

        static Dictionary<string, object> Off()
        {
            return new Dictionary<string, object> { { "state", "off" }, { "w", 1280 }, { "h", 800 }, { "desk", 0 }, { "claim", "" }, { "desks", new List<object>() }, { "frame", 0L } };
        }

        // The newest desktop snapshot (the VM writes desk<N>.png when a desktop leaves the screen, and about every 5 s for the visible one).
        static void Snapshot(Dictionary<string, object> r, string have)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrbitPC", Name);
                if (!Directory.Exists(dir)) return;
                string newest = null;
                DateTime at = DateTime.MinValue;
                foreach (string f in Directory.GetFiles(dir, "desk*.png"))
                {
                    DateTime t = File.GetLastWriteTime(f);
                    if (newest == null || t > at) { newest = f; at = t; }
                }
                if (newest == null) return;
                r["imageAt"] = at.ToString("s");
                string key = "snap:" + at.Ticks;
                if (have == key) { r["imageKey"] = key; return; }
                byte[] png;
                using (var fs = new FileStream(newest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var ms = new MemoryStream())
                {
                    fs.CopyTo(ms);
                    png = ms.ToArray();
                }
                r["image"] = "data:image/png;base64," + Convert.ToBase64String(png);
                r["imageKey"] = key;
            }
            catch (Exception) { }
        }

        // The guest framebuffer at PixelsAt (B, G, R, X bytes per pixel, the WPF Bgr32 layout), as a JPEG for the page.
        static string Picture(MemoryMappedFile mmf, int w, int h, int stride)
        {
            var pixels = new byte[stride * h];
            using (var view = mmf.CreateViewAccessor(PixelsAt, pixels.Length, MemoryMappedFileAccess.Read))
                view.ReadArray<byte>(0, pixels, 0, pixels.Length);
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb))
            {
                BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try
                {
                    for (int y = 0; y < h; y++) Marshal.Copy(pixels, y * stride, IntPtr.Add(data.Scan0, y * data.Stride), w * 4);
                }
                finally { bmp.UnlockBits(data); }
                return "data:image/jpeg;base64," + Convert.ToBase64String(Jpeg(bmp));
            }
        }

        static byte[] Jpeg(Bitmap bmp)
        {
            ImageCodecInfo codec = null;
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") codec = c;
            using (var ms = new MemoryStream())
            using (var ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
                bmp.Save(ms, codec, ep);
                return ms.ToArray();
            }
        }

        // The desktops table at offset 128: 16 entries of {u32 n, u32 flags, char[56] bot}; n = 0 is unused.
        static List<object> Desks(MemoryMappedViewAccessor head)
        {
            var list = new List<object>();
            for (int i = 0; i < 16; i++)
            {
                long at = 128 + i * 64;
                int n = head.ReadInt32(at);
                if (n != 0) list.Add(new Dictionary<string, object> { { "n", n }, { "bot", Text(head, at + 8, 56) } });
            }
            return list;
        }

        static string Text(MemoryMappedViewAccessor view, long at, int len)
        {
            var b = new byte[len];
            view.ReadArray<byte>(at, b, 0, len);
            int end = Array.IndexOf(b, (byte)0);
            return Encoding.UTF8.GetString(b, 0, end < 0 ? len : end).Trim();
        }

        static int IntArg(Dictionary<string, object> a, string key)
        {
            object v;
            int n;
            if (a.TryGetValue(key, out v) && v != null && int.TryParse(v.ToString(), out n)) return n;
            return -1;
        }
    }
}
