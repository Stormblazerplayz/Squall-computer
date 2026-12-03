// Squall on Storm's phone (Storm, 19 Oct: "I do want that phone app but it would cost money" → "Find out how to do it in a free way and do
// it after"). Free: no app store. Squall serves a phone page over the home Wi-Fi; Storm opens it in the phone's browser and adds it to the home
// screen. Off until he turns it on in Settings. The phone pairs once with a 6-digit code shown on the laptop and gets a token; every request
// needs it. Plain HTTP on the home network only (Tailscale's free plan can carry it away from home). A TcpListener, so no admin rights or
// URL reservations are needed; Windows Firewall asks Storm once whether Squall may take connections, and that answer is his.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Squall
{
    sealed class MobileServer : IDisposable
    {
        public const int Port = 8795;
        readonly string webDir, tokenFile;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        readonly Func<Dictionary<string, object>> snapshot;     // the page's chats and recent messages (kept fresh by the page)
        readonly Action<string, string> send;                   // a message from the phone: chat id, text
        readonly Action<string> log;
        TcpListener listener;
        Thread thread;
        volatile bool running;
        readonly HashSet<string> tokens = new HashSet<string>();
        string code = ""; DateTime codeUntil = DateTime.MinValue;
        int badTries; DateTime lockedUntil = DateTime.MinValue;

        IPAddress bind = IPAddress.Any;   // the home network; tests use loopback (no firewall prompt)
        public MobileServer(string webDir, string dataDir, Func<Dictionary<string, object>> snapshot, Action<string, string> send, Action<string> log, bool loopbackOnly = false)
        {
            if (loopbackOnly) bind = IPAddress.Loopback;
            this.webDir = webDir; this.snapshot = snapshot; this.send = send; this.log = log;
            tokenFile = Path.Combine(dataDir, "mobile-tokens.json");
            try { if (System.IO.File.Exists(tokenFile)) foreach (var t in json.Deserialize<string[]>(System.IO.File.ReadAllText(tokenFile))) tokens.Add(t); } catch { }
        }

        public bool Running { get { return running; } }
        public int Paired { get { lock (tokens) return tokens.Count; } }

        // the address the phone opens: this PC's Wi-Fi/Ethernet IPv4
        public static string Address()
        {
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    var p = ni.GetIPProperties();
                    if (p.GatewayAddresses.Count == 0) continue;   // the network with the router
                    foreach (var a in p.UnicastAddresses) if (a.Address.AddressFamily == AddressFamily.InterNetwork) return "http://" + a.Address + ":" + Port + "/";
                }
            }
            catch { }
            return "http://localhost:" + Port + "/";
        }

        // a fresh 6-digit pairing code, good for 5 minutes
        public string NewCode()
        {
            var b = new byte[4]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            code = (BitConverter.ToUInt32(b, 0) % 1000000).ToString("000000");
            codeUntil = DateTime.Now.AddMinutes(5); badTries = 0;
            return code;
        }
        public void Unpair() { lock (tokens) { tokens.Clear(); SaveTokens(); } }

        public void Start()
        {
            if (running) return;
            listener = new TcpListener(bind, Port);
            listener.Start();
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "mobile" };
            thread.Start();
            log("mobile: listening at " + Address());
        }
        public void Dispose() { running = false; try { if (listener != null) listener.Stop(); } catch { } }

        void Loop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { if (!running) return; continue; }
                ThreadPool.QueueUserWorkItem(_ => { try { Serve(c); } catch (Exception e) { log("mobile: " + e.Message); } finally { try { c.Close(); } catch { } } });
            }
        }

        void Serve(TcpClient c)
        {
            c.ReceiveTimeout = 10000; c.SendTimeout = 10000;
            var s = c.GetStream();
            var head = ReadHead(s);
            if (head == null) return;
            string[] first = head[0].Split(' ');
            if (first.Length < 2) return;
            string method = first[0], path = first[1].Split('?')[0];
            var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in head.Skip(1)) { int k = l.IndexOf(':'); if (k > 0) h[l.Substring(0, k).Trim()] = l.Substring(k + 1).Trim(); }
            string body = "";
            int len; if (h.ContainsKey("Content-Length") && int.TryParse(h["Content-Length"], out len) && len > 0 && len < 1000000)
            {
                var buf = new byte[len]; int got = 0;
                while (got < len) { int n = s.Read(buf, got, len - got); if (n <= 0) break; got += n; }
                body = Encoding.UTF8.GetString(buf, 0, got);
            }
            string token = h.ContainsKey("X-Squall-Token") ? h["X-Squall-Token"] : "";
            bool authed; lock (tokens) authed = token.Length > 0 && tokens.Contains(token);

            // the page itself (no secrets in it) and its icon/manifest are open; everything else needs the token
            if (method == "GET" && (path == "/" || path == "/index.html")) { File(s, "mobile.html", "text/html; charset=utf-8"); return; }
            if (method == "GET" && path == "/manifest.json") { Reply(s, 200, "application/manifest+json", "{\"name\":\"Squall\",\"short_name\":\"Squall\",\"start_url\":\"/\",\"display\":\"standalone\",\"background_color\":\"#06090e\",\"theme_color\":\"#06090e\",\"icons\":[{\"src\":\"/icon.svg\",\"sizes\":\"any\",\"type\":\"image/svg+xml\"}]}"); return; }
            if (method == "GET" && path == "/icon.svg") { Reply(s, 200, "image/svg+xml", "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'><rect width='64' height='64' rx='14' fill='#0b1220'/><path d='M35 6 16 36h13l-4 22 23-31H34z' fill='#4fe3c1'/></svg>"); return; }
            if (method == "POST" && path == "/api/pair") { Pair(s, body); return; }
            if (!authed) { Reply(s, 401, "application/json", "{\"error\":\"not paired\"}"); return; }
            if (method == "GET" && path == "/api/state") { Reply(s, 200, "application/json", json.Serialize(snapshot())); return; }
            if (method == "POST" && path == "/api/send")
            {
                var d = json.Deserialize<Dictionary<string, object>>(body);
                string chat = d.ContainsKey("chat") ? Convert.ToString(d["chat"]) : "", text = d.ContainsKey("text") ? Convert.ToString(d["text"]) : "";
                if (chat.Length == 0 || text.Trim().Length == 0 || text.Length > 8000) { Reply(s, 400, "application/json", "{\"error\":\"empty\"}"); return; }
                send(chat, text);
                Reply(s, 200, "application/json", "{\"ok\":true}");
                return;
            }
            Reply(s, 404, "text/plain", "not found");
        }

        void Pair(Stream s, string body)
        {
            if (DateTime.Now < lockedUntil) { Reply(s, 429, "application/json", "{\"error\":\"too many tries; wait a minute\"}"); return; }
            var d = new Dictionary<string, object>();
            try { d = json.Deserialize<Dictionary<string, object>>(body); } catch { }
            string given = d.ContainsKey("code") ? Convert.ToString(d["code"]).Trim() : "";
            if (code.Length == 0 || DateTime.Now > codeUntil || given != code)
            {
                if (++badTries >= 5) { lockedUntil = DateTime.Now.AddMinutes(1); badTries = 0; }
                Reply(s, 403, "application/json", "{\"error\":\"wrong or expired code\"}");
                return;
            }
            var b = new byte[32]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            string t = Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            lock (tokens) { tokens.Add(t); SaveTokens(); }
            code = ""; log("mobile: a phone paired");
            Reply(s, 200, "application/json", "{\"token\":\"" + t + "\"}");
        }

        void SaveTokens() { try { System.IO.File.WriteAllText(tokenFile, json.Serialize(tokens.ToArray())); } catch { } }

        static List<string> ReadHead(Stream s)
        {
            var lines = new List<string>(); var sb = new StringBuilder(); int prev = -1, b, total = 0;
            while ((b = s.ReadByte()) != -1)
            {
                if (++total > 16384) return null;
                if (b == '\n') { string l = sb.ToString().TrimEnd('\r'); if (l.Length == 0) return lines.Count > 0 ? lines : null; lines.Add(l); sb.Clear(); }
                else sb.Append((char)b);
                prev = b;
            }
            return null;
        }
        void File(Stream s, string name, string type)
        {
            string p = Path.Combine(webDir, name);
            if (!System.IO.File.Exists(p)) { Reply(s, 404, "text/plain", "missing " + name); return; }
            Reply(s, 200, type, System.IO.File.ReadAllText(p, Encoding.UTF8));
        }
        static void Reply(Stream s, int code, string type, string text)
        {
            byte[] body = Encoding.UTF8.GetBytes(text);
            string head = "HTTP/1.1 " + code + " " + (code == 200 ? "OK" : code == 401 ? "Unauthorized" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : code == 429 ? "Too Many Requests" : "Bad Request") +
                "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(head);
            s.Write(hb, 0, hb.Length); s.Write(body, 0, body.Length);
        }
    }
}
