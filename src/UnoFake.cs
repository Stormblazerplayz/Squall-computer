// Squall Uno: a fake Anthropic server on 127.0.0.1 that speaks the same Managed Agents events, so Uno can be built and tested with no API key and
// no money. The unit tests and Squall's self-test use it; nothing in the real app ever starts it. The "agent" in it is a script chosen by words
// in Storm's message ("todo", "screen", "approve" ...). C# 5 only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Squall
{
    class FakeAnthropic : IDisposable
    {
        public const string Key = "fake-key-for-the-self-test";
        public string ExpectedKey = Key;
        public volatile string RequireWorkspace = "";   // tests: when set, every call without this anthropic-workspace-id gets the real API's 400
        public volatile string LastWorkspace = "";      // the anthropic-workspace-id of the latest call that had one
        public int WorkspaceCalls;                      // how many calls carried it
        public string Url { get; private set; }

        HttpListener listener;
        Thread accept;
        volatile bool stopped;
        readonly object gate = new object();
        readonly Dictionary<string, FakeSession> sessions = new Dictionary<string, FakeSession>();
        int eventSeq, sessionSeq;

        // what the tests read back
        public int Creates, StreamsOpened, BadKeys, Lists, Requests, FailCreates, Interrupts, WakeReplies;
        public volatile string WakeAnswer;     // null: the fake writes its own line to a wake-up; otherwise exactly this text ("SKIP", " skip ", "" = no message at all)
        public string LastCreateBody = "", LastAgentGet = "";
        public readonly List<string> UserTexts = new List<string>();
        public readonly List<object> UserImages = new List<object>();      // every image block a user.message carried: {mime, bytes, index, firstByte}
        public readonly List<string> UserBlocks = new List<string>();      // the block types of each user.message, in order: "image,image,text"
        public readonly List<Dictionary<string, object>> ToolResults = new List<Dictionary<string, object>>();
        public readonly List<string> Confirmations = new List<string>();
        public readonly List<string> Headers = new List<string>();
        public int BudgetCentsSet;
        public string AgentSystem = "You are Lightning, a builder.";

        class FakeSession
        {
            public string Id;
            public readonly List<Dictionary<string, object>> Events = new List<Dictionary<string, object>>();
            public readonly List<StreamClient> Clients = new List<StreamClient>();
            public readonly System.Collections.Concurrent.BlockingCollection<Dictionary<string, object>> Inbox = new System.Collections.Concurrent.BlockingCollection<Dictionary<string, object>>();
            public volatile bool Interrupted, Paused;
            public int Cost;
        }

        class StreamClient { public HttpListenerResponse Resp; public StreamWriter Out; public volatile bool Dead; }

        public void Start()
        {
            var rnd = new Random();
            for (int tries = 0; tries < 40; tries++)
            {
                int port = 21000 + rnd.Next(0, 20000);
                var l = new HttpListener();
                l.Prefixes.Add("http://127.0.0.1:" + port + "/");
                try { l.Start(); listener = l; Url = "http://127.0.0.1:" + port; break; }
                catch (Exception) { try { l.Close(); } catch (Exception) { } }
            }
            if (listener == null) throw new InvalidOperationException("The fake server found no free port.");
            accept = new Thread(AcceptLoop) { IsBackground = true, Name = "fake-anthropic" };
            accept.Start();
        }

        public void Dispose()
        {
            stopped = true;
            try { listener.Stop(); listener.Close(); } catch (Exception) { }
            lock (gate) foreach (var s in sessions.Values) foreach (var c in s.Clients) c.Dead = true;
        }

        void AcceptLoop()
        {
            while (!stopped)
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); } catch (Exception) { return; }
                var c = ctx;
                ThreadPool.QueueUserWorkItem(_ => { try { Handle(c); } catch (Exception) { try { c.Response.Abort(); } catch (Exception) { } } });
            }
        }

        // ---------- helpers ----------
        static void Reply(HttpListenerContext c, int status, object body)
        {
            byte[] b = Encoding.UTF8.GetBytes(UJ.Ser(body));
            c.Response.StatusCode = status; c.Response.ContentType = "application/json"; c.Response.ContentLength64 = b.Length;
            c.Response.OutputStream.Write(b, 0, b.Length);
            c.Response.Close();
        }

        static void Error(HttpListenerContext c, int status, string type, string msg)
        {
            Reply(c, status, UJ.Obj("type", "error", "error", UJ.Obj("type", type, "message", msg)));
        }

        string ReadBody(HttpListenerContext c)
        {
            using (var sr = new StreamReader(c.Request.InputStream, Encoding.UTF8)) return sr.ReadToEnd();
        }

        string NewId(string prefix) { return prefix + "_fake" + Interlocked.Increment(ref eventSeq).ToString("D5"); }

        // ---------- routes ----------
        void Handle(HttpListenerContext c)
        {
            Interlocked.Increment(ref Requests);
            string path = c.Request.Url.AbsolutePath, method = c.Request.HttpMethod;
            string key = c.Request.Headers["x-api-key"] ?? "";
            string wsHeader = c.Request.Headers["anthropic-workspace-id"] ?? "";
            if (wsHeader.Length > 0) { LastWorkspace = wsHeader; Interlocked.Increment(ref WorkspaceCalls); }
            lock (gate) Headers.Add(method + " " + path + " | v=" + c.Request.Headers["anthropic-version"] + " beta=" + c.Request.Headers["anthropic-beta"] + (wsHeader.Length > 0 ? " ws=" + wsHeader : ""));
            if (key != ExpectedKey) { Interlocked.Increment(ref BadKeys); Error(c, 401, "authentication_error", "invalid x-api-key"); return; }
            // a key that is not tied to a workspace: the real API answers like this until the header names the workspace (tests set RequireWorkspace)
            if (RequireWorkspace.Length > 0 && wsHeader != RequireWorkspace)
            {
                Error(c, 400, "invalid_request_error", "This API key is not scoped to a workspace, so this request must include the anthropic-workspace-id header with the ID of the workspace to use. Add the header, or use an API key that is scoped to a workspace.");
                return;
            }
            string[] seg = path.Trim('/').Split('/');   // v1 sessions {id} events stream
            if (seg.Length >= 3 && seg[0] == "v1" && seg[1] == "agents" && method == "GET") { LastAgentGet = path + c.Request.Url.Query; AgentReply(c, seg[2]); return; }
            if (seg.Length == 2 && seg[0] == "v1" && seg[1] == "sessions" && method == "POST") { CreateSession(c); return; }
            if (seg.Length >= 3 && seg[0] == "v1" && seg[1] == "sessions")
            {
                FakeSession s;
                lock (gate) sessions.TryGetValue(seg[2], out s);
                if (s == null) { Error(c, 404, "not_found_error", "session not found"); return; }
                if (seg.Length == 3 && method == "GET") { Reply(c, 200, UJ.Obj("id", s.Id, "status", "idle", "usage", UJ.Obj("list_cost", UJ.Obj("amount", s.Cost.ToString(), "currency", "USD")))); return; }
                if (seg.Length == 3 && method == "POST") { var b = UJ.Parse(ReadBody(c)); var bud = UJ.O(UJ.O(b, "budget"), "max_list_cost"); if (bud != null) { BudgetCentsSet = UJ.I(bud, "amount", 0); s.Paused = false; } Reply(c, 200, UJ.Obj("id", s.Id)); return; }
                if (seg.Length == 4 && seg[3] == "events" && method == "POST") { PostEvents(c, s); return; }
                if (seg.Length == 4 && seg[3] == "events" && method == "GET") { ListEvents(c, s); return; }
                if (seg.Length == 5 && seg[4] == "stream" && method == "GET") { Stream(c, s); return; }
            }
            Error(c, 404, "not_found_error", "no such route " + method + " " + path);
        }

        void AgentReply(HttpListenerContext c, string id)
        {
            if (id != "agent_fake") { Error(c, 404, "not_found_error", "agent not found"); return; }
            Reply(c, 200, UJ.Obj("type", "agent", "id", id, "name", "Lightning (fake)", "version", 7, "model", UJ.Obj("id", "claude-haiku-5-5"), "system", AgentSystem,
                "tools", new object[] { UJ.Obj("type", "agent_toolset_20260401", "default_config", UJ.Obj("enabled", true, "permission_policy", UJ.Obj("type", "always_allow")), "configs", new object[0]) }));
        }

        void CreateSession(HttpListenerContext c)
        {
            string body = ReadBody(c);
            Interlocked.Increment(ref Creates);
            LastCreateBody = body;
            if (FailCreates > 0 && UJ.Parse(body) != null && UJ.Parse(body).ContainsKey("title")) { FailCreates--; Error(c, 400, "invalid_request_error", "title: Extra inputs are not permitted"); return; }
            var s = new FakeSession { Id = "sesn_fake" + Interlocked.Increment(ref sessionSeq).ToString("D3") };
            lock (gate) sessions[s.Id] = s;
            Reply(c, 200, UJ.Obj("id", s.Id, "status", "idle", "type", "session"));
        }

        void ListEvents(HttpListenerContext c, FakeSession s)
        {
            Interlocked.Increment(ref Lists);
            string since = c.Request.QueryString["created_at[gte]"] ?? "", page = c.Request.QueryString["page"] ?? "";
            int limit = 100; int.TryParse(c.Request.QueryString["limit"], out limit); if (limit <= 0) limit = 100;
            List<Dictionary<string, object>> all;
            lock (gate) all = s.Events.ToList();
            int start = 0;
            if (page.Length > 0) int.TryParse(page, out start);
            var sel = all.Where(e => since.Length == 0 || string.CompareOrdinal(UJ.S(e, "processed_at"), since) >= 0).Skip(start).Take(limit).ToList();
            var res = UJ.Obj("data", sel);
            if (start + sel.Count < all.Count(e => since.Length == 0 || string.CompareOrdinal(UJ.S(e, "processed_at"), since) >= 0)) res["next_page"] = (start + sel.Count).ToString();
            Reply(c, 200, res);
        }

        void Stream(HttpListenerContext c, FakeSession s)
        {
            Interlocked.Increment(ref StreamsOpened);
            c.Response.StatusCode = 200; c.Response.ContentType = "text/event-stream"; c.Response.SendChunked = true;
            c.Response.Headers["Cache-Control"] = "no-cache";
            var client = new StreamClient { Resp = c.Response, Out = new StreamWriter(c.Response.OutputStream, new UTF8Encoding(false)) { AutoFlush = true } };
            lock (gate) s.Clients.Add(client);
            try { client.Out.Write(": connected\n\n"); } catch (Exception) { client.Dead = true; }
            int beat = 0;
            while (!stopped && !client.Dead)
            {
                Thread.Sleep(200);
                if (++beat % 25 != 0) continue;
                try { lock (client) client.Out.Write(": keepalive\n\n"); } catch (Exception) { client.Dead = true; }
            }
            try { c.Response.Abort(); } catch (Exception) { }
        }

        // cut every open stream (a dropped connection)
        public void DropStreams()
        {
            lock (gate) foreach (var s in sessions.Values) foreach (var cl in s.Clients) cl.Dead = true;
        }

        void Push(FakeSession s, Dictionary<string, object> ev)
        {
            if (!ev.ContainsKey("id")) ev["id"] = NewId("sevt");
            ev["processed_at"] = UJ.Now();
            string line = "data: " + UJ.Ser(ev) + "\n\n";
            StreamClient[] cl;
            lock (gate) { s.Events.Add(ev); cl = s.Clients.ToArray(); }
            foreach (var c in cl)
            {
                if (c.Dead) continue;
                try { lock (c) c.Out.Write(line); } catch (Exception) { c.Dead = true; }
            }
        }

        public void Say(string sessionId, string text)    // the tests push an event the agent "decided" to send
        {
            FakeSession s; lock (gate) s = sessions[sessionId];
            Push(s, UJ.Obj("type", "agent.message", "content", new object[] { UJ.Obj("type", "text", "text", text) }));
        }

        public string FirstSession { get { lock (gate) return sessions.Keys.OrderBy(k => k).FirstOrDefault() ?? ""; } }

        void PostEvents(HttpListenerContext c, FakeSession s)
        {
            var body = UJ.Parse(ReadBody(c));
            var echo = new List<object>();
            foreach (object o in UJ.A(body, "events"))
            {
                var ev = o as Dictionary<string, object>;
                if (ev == null) continue;
                string type = UJ.S(ev, "type");
                if (type == "user.message")
                {
                    // what the real API checks of a message's content (docs read 4 Nov 2026): a text block needs at least one character, an image block is base64
                    // of a jpeg, png, gif or webp up to 5 MB; images go before the text
                    string text = "";
                    int images = 0, position = 0;
                    var kinds = new List<string>();
                    var seenImages = new List<object>();
                    foreach (object b in UJ.A(ev, "content"))
                    {
                        var d = b as Dictionary<string, object>;
                        position++;
                        if (d == null) continue;
                        string bt = UJ.S(d, "type");
                        kinds.Add(bt);
                        if (bt == "text")
                        {
                            if (UJ.S(d, "text").Length == 0) { Error(c, 400, "invalid_request_error", "messages.0.content." + (position - 1) + ".text: String should have at least 1 character"); return; }
                            text += UJ.S(d, "text");
                        }
                        else if (bt == "image")
                        {
                            var src = UJ.O(d, "source");
                            string mt = UJ.S(src, "media_type");
                            if (UJ.S(src, "type") != "base64" || Array.IndexOf(new[] { "image/jpeg", "image/png", "image/gif", "image/webp" }, mt) < 0) { Error(c, 400, "invalid_request_error", "messages.0.content." + (position - 1) + ".image.source: unsupported media type"); return; }
                            byte[] raw;
                            try { raw = Convert.FromBase64String(UJ.S(src, "data")); } catch (FormatException) { Error(c, 400, "invalid_request_error", "messages.0.content." + (position - 1) + ".image.source.base64: invalid base64 data"); return; }
                            if (raw.Length > 5 * 1024 * 1024) { Error(c, 400, "invalid_request_error", "messages.0.content." + (position - 1) + ".image.source.base64: image exceeds 5 MB maximum"); return; }
                            images++;
                            seenImages.Add(UJ.Obj("mime", mt, "bytes", raw.Length, "index", position - 1, "firstByte", raw.Length > 0 ? (int)raw[0] : -1));
                        }
                    }
                    lock (gate) { UserTexts.Add(text); UserImages.AddRange(seenImages); UserBlocks.Add(string.Join(",", kinds.ToArray())); }
                    if (s.Paused) { Error(c, 400, "invalid_request_error", "The session reached its budget; only tool results are accepted."); return; }
                    var stored = UJ.Obj("type", "user.message", "content", ev["content"]);
                    Push(s, stored);
                    echo.Add(stored);
                    s.Interrupted = false;
                    string t = text;
                    int endAt = t.IndexOf(UnoEngine.RefreshEnd, StringComparison.Ordinal);
                    if (endAt >= 0) t = t.Substring(endAt + UnoEngine.RefreshEnd.Length).TrimStart();   // a refreshed session's first message carries the conversation so far: the scenarios look at his new words only
                    int imageCount = images;
                    Task.Run(() => Scenario(s, t, imageCount));
                }
                else if (type == "user.custom_tool_result")
                {
                    var content = UJ.A(ev, "content");
                    var info = UJ.Obj("id", UJ.S(ev, "custom_tool_use_id"), "isError", UJ.B(ev, "is_error", false), "hasImage", content.OfType<Dictionary<string, object>>().Any(x => UJ.S(x, "type") == "image"),
                        "text", string.Join(" ", content.OfType<Dictionary<string, object>>().Where(x => UJ.S(x, "type") == "text").Select(x => UJ.S(x, "text")).ToArray()),
                        "imageBytes", content.OfType<Dictionary<string, object>>().Where(x => UJ.S(x, "type") == "image").Select(x => UJ.S(UJ.O(x, "source"), "data").Length).FirstOrDefault());
                    lock (gate) ToolResults.Add(info);
                    s.Inbox.Add(info);
                    echo.Add(UJ.Obj("type", "user.custom_tool_result", "id", NewId("sevt")));
                }
                else if (type == "user.tool_confirmation")
                {
                    string r = UJ.S(ev, "result");
                    lock (gate) Confirmations.Add(UJ.S(ev, "tool_use_id") + ":" + r);
                    s.Inbox.Add(UJ.Obj("id", UJ.S(ev, "tool_use_id"), "result", r));
                    echo.Add(UJ.Obj("type", "user.tool_confirmation", "id", NewId("sevt")));
                }
                else if (type == "user.interrupt")
                {
                    s.Interrupted = true;
                    Interlocked.Increment(ref Interrupts);
                    s.Inbox.Add(UJ.Obj("id", "*", "result", "interrupt"));
                    Push(s, UJ.Obj("type", "user.interrupt"));
                    Push(s, UJ.Obj("type", "session.status_idle", "stop_reason", UJ.Obj("type", "end_turn")));
                }
            }
            Reply(c, 200, UJ.Obj("data", echo));
        }

        // ---------- the scripted "agent" ----------
        void Running(FakeSession s) { Push(s, UJ.Obj("type", "session.status_running")); }
        void Idle(FakeSession s, string kind, params string[] ids)
        {
            var sr = UJ.Obj("type", kind);
            if (kind == "requires_action") sr["event_ids"] = ids;
            Push(s, UJ.Obj("type", "session.status_idle", "stop_reason", sr));
        }
        void Message(FakeSession s, string text) { Push(s, UJ.Obj("type", "agent.message", "content", new object[] { UJ.Obj("type", "text", "text", text) })); }

        string ToolCall(FakeSession s, string name, Dictionary<string, object> input)
        {
            string id = NewId("sevt");
            Push(s, UJ.Obj("type", "agent.custom_tool_use", "id", id, "name", name, "input", input));
            Idle(s, "requires_action", id);
            return id;
        }

        Dictionary<string, object> WaitFor(FakeSession s, string id, int seconds)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end && !stopped)
            {
                Dictionary<string, object> r;
                if (s.Inbox.TryTake(out r, 300))
                {
                    if (UJ.S(r, "id") == "*") return null;
                    if (UJ.S(r, "id") == id) return r;
                }
            }
            return null;
        }

        void Scenario(FakeSession s, string text, int images)
        {
            try
            {
                string t = text.ToLowerInvariant();
                Running(s);
                Thread.Sleep(60);
                if (s.Interrupted) return;
                s.Cost += 3;
                Push(s, UJ.Obj("type", "session.usage", "usage", UJ.Obj("list_cost", UJ.Obj("amount", s.Cost.ToString(), "currency", "USD"))));
                if (t.StartsWith("pc_files "))     // "pc_files list C:\some\folder", "pc_files write C:\x\a.txt": the test names the action and the path; the fake agent calls the tool and reports what came back
                {
                    string[] parts = text.Split(new[] { ' ' }, 3);
                    var input = UJ.Obj("action", parts[1]);
                    if (parts.Length > 2) input["path"] = parts[2];
                    if (parts[1] == "write") input["text"] = "written by the fake agent";
                    if (parts[1] == "search") { input["name"] = "*.txt"; }
                    string id = ToolCall(s, "pc_files", input);
                    var r = WaitFor(s, id, 30);
                    if (r == null) { if (!s.Interrupted) { Message(s, "No answer for the files tool."); Idle(s, "end_turn"); } return; }
                    Message(s, "Files said: " + (UJ.B(r, "isError", false) ? "ERROR " : "") + UJ.Clip(UJ.S(r, "text"), 300));
                    Idle(s, "end_turn"); return;
                }
                if (t.StartsWith("[squall wake-up"))   // Squall woke Lightning (UnoWake.Prompt). Like the real agent it answers with a line of its own: these are the FAKE's words, never
                {                                      // a text of Squall's, and different every time, so a check can tell them from anything the page might have made up
                    int seq = Interlocked.Increment(ref WakeReplies);
                    string trig = t.Contains("a time storm set") ? "time" : "focus";
                    bool mayTools = t.Contains("check his to do list first");
                    string scripted = WakeAnswer;      // a test can script what the fake says to a wake-up: exactly SKIP, " skip ", or nothing at all (null: the fake's own line below)
                    if (mayTools)                      // a wake-up that may use tools looks at the To do list first, like the real one is told to (and narrates before it does, unless the answer is scripted)
                    {
                        if (scripted == null) Message(s, "Fake Lightning " + seq + " (first words): one moment, I am looking at the To do list.");
                        Dictionary<string, object> stale; while (s.Inbox.TryTake(out stale)) { } /* an interrupt marker or a result nobody waited for, left from an earlier turn (the Stop test), must not answer THIS wait */ string wid = ToolCall(s, "squall_todo", UJ.Obj("action", "list"));
                        var wr = WaitFor(s, wid, 20);
                        if (wr == null) { if (!s.Interrupted) { Message(s, "No answer for the to do tool."); Idle(s, "end_turn"); } return; }
                    }
                    if (scripted != null) { if (scripted.Length > 0) Message(s, scripted); Idle(s, "end_turn"); return; }
                    // what the message called new (between "squall found these new things: " and the end of that sentence): the fake says it back, so a check can see exactly what it was told
                    var nm = System.Text.RegularExpressions.Regex.Match(t, @"squall found these new things: (.*?)\.\nwake-ups in the last hour");
                    Message(s, "Fake Lightning " + seq + ": " + trig + (mayTools ? ", with tools" : ", quick") + (nm.Success ? ", new: " + nm.Groups[1].Value : ", nothing new"));
                    Idle(s, "end_turn"); return;
                }
                if (t.Contains("budget")) { s.Cost = 505; s.Paused = true; Push(s, UJ.Obj("type", "session.usage", "usage", UJ.Obj("list_cost", UJ.Obj("amount", "505", "currency", "USD")))); Idle(s, "budget_reached"); return; }
                if (t.Contains("hiccup"))
                {
                    Push(s, UJ.Obj("type", "session.error", "error", UJ.Obj("type", "model_overloaded_error", "message", "busy", "retry_status", UJ.Obj("type", "retrying"))));
                    Thread.Sleep(80);
                    Message(s, "Back after a hiccup."); Idle(s, "end_turn"); return;
                }
                if (t.Contains("add todo"))
                {
                    string id = ToolCall(s, "squall_todo", UJ.Obj("action", "add", "text", "Fake item from the fake agent"));
                    var r = WaitFor(s, id, 20);
                    if (r == null) { if (!s.Interrupted) { Message(s, "No answer for the to do tool."); Idle(s, "end_turn"); } return; }
                    Message(s, "To do result: " + UJ.S(r, "text"));
                    Idle(s, "end_turn"); return;
                }
                if (t.Contains("todo"))
                {
                    string id = ToolCall(s, "squall_todo", UJ.Obj("action", "list"));
                    var r = WaitFor(s, id, 20);
                    if (r == null) { if (!s.Interrupted) { Message(s, "No answer for the to do tool."); Idle(s, "end_turn"); } return; }
                    Message(s, "Your list: " + UJ.Clip(UJ.S(r, "text"), 120));
                    Idle(s, "end_turn"); return;
                }
                if (t.Contains("approve"))
                {
                    string id = NewId("sevt");
                    Push(s, UJ.Obj("type", "agent.tool_use", "id", id, "name", "bash", "input", UJ.Obj("command", "ls /mnt/session"), "evaluated_permission", "ask"));
                    Idle(s, "requires_action", id);
                    var r = WaitFor(s, id, 30);
                    if (r == null) { if (!s.Interrupted) { Message(s, "Nobody answered."); Idle(s, "end_turn"); } return; }
                    Message(s, "Bash was " + (UJ.S(r, "result") == "allow" ? "allowed" : "denied") + ".");
                    Idle(s, "end_turn"); return;
                }
                if (t.Contains("ask me"))
                {
                    string id = ToolCall(s, "uno_notify", UJ.Obj("action", "ask", "title", "Which colour?", "text", "Pick one for the orb.", "options", new object[] { "Purple", "Teal" }));
                    var r = WaitFor(s, id, 30);
                    if (r == null) { if (!s.Interrupted) { Message(s, "No pick."); Idle(s, "end_turn"); } return; }
                    Message(s, "Noted. " + UJ.S(r, "text"));
                    Idle(s, "end_turn"); return;
                }
                if (t.Contains("notes"))
                {
                    string id = ToolCall(s, "evo_notes", UJ.Obj("action", "search", "query", "Squall"));
                    var r = WaitFor(s, id, 20);
                    if (r == null) { if (!s.Interrupted) { Message(s, "No notes answer."); Idle(s, "end_turn"); } return; }
                    Message(s, "Found: " + UJ.Clip(UJ.S(r, "text"), 80));
                    Idle(s, "end_turn"); return;
                }
                if (t.Contains("dangerous key"))   // "send a dangerous key to the desktop": a look, then alt+F4 (a key that used to ask even in "auto" mode)
                {
                    string id = ToolCall(s, "computer", UJ.Obj("action", "screenshot", "target", "desktop"));
                    var r = WaitFor(s, id, 40);
                    if (r == null) { if (!s.Interrupted) { Message(s, "No screen answer."); Idle(s, "end_turn"); } return; }
                    if (UJ.B(r, "isError", false)) { Message(s, "The screen said: " + UJ.Clip(UJ.S(r, "text"), 120)); Idle(s, "end_turn"); return; }
                    id = ToolCall(s, "computer", UJ.Obj("action", "key", "target", "desktop", "text", "alt+F4"));
                    var rk = WaitFor(s, id, 60);
                    if (rk == null) { if (!s.Interrupted) { Message(s, "No key answer."); Idle(s, "end_turn"); } return; }
                    Message(s, "Key on desktop: " + (UJ.B(rk, "isError", false) ? "refused: " : "") + UJ.Clip(UJ.S(rk, "text"), 80));
                    Idle(s, "end_turn"); return;
                }
                if (t.Contains("screen"))
                {
                    string target = t.Contains("desktop") ? "desktop" : "starx";
                    string id = ToolCall(s, "computer", UJ.Obj("action", "screenshot", "target", target));
                    var r = WaitFor(s, id, 40);
                    if (r == null) { if (!s.Interrupted) { Message(s, "No screen answer."); Idle(s, "end_turn"); } return; }
                    if (UJ.B(r, "isError", false)) { Message(s, "The screen said: " + UJ.Clip(UJ.S(r, "text"), 120)); Idle(s, "end_turn"); return; }
                    id = ToolCall(s, "computer", UJ.Obj("action", "left_click", "target", target, "coordinate", new object[] { 320, 200 }));
                    r = WaitFor(s, id, 60);
                    if (r == null) { if (!s.Interrupted) { Message(s, "No click answer."); Idle(s, "end_turn"); } return; }
                    id = ToolCall(s, "computer", UJ.Obj("action", "type", "target", target, "text", "hello from uno"));
                    var r2 = WaitFor(s, id, 60);
                    if (r2 == null) { if (!s.Interrupted) { Message(s, "No type answer."); Idle(s, "end_turn"); } return; }
                    Message(s, "Done on " + target + ": " + (UJ.B(r, "isError", false) ? "the click failed: " : "clicked; ") + UJ.Clip(UJ.S(r, "text"), 60) + " | typing: " + UJ.Clip(UJ.S(r2, "text"), 40));
                    Idle(s, "end_turn"); return;
                }
                if (t.Contains("slow"))
                {
                    for (int i = 0; i < 40 && !s.Interrupted && !stopped; i++) Thread.Sleep(100);
                    if (!s.Interrupted) { Message(s, "Slow answer."); Idle(s, "end_turn"); }
                    return;
                }
                Message(s, (text.Length > 0 ? "You said: " + text : "You said nothing") + (images > 0 ? " | I see " + images + " picture(s)" : ""));
                Idle(s, "end_turn");
            }
            catch (Exception) { }
        }

        public Dictionary<string, object> Stats()
        {
            lock (gate)
                return UJ.Obj("creates", Creates, "streams", StreamsOpened, "badKeys", BadKeys, "lists", Lists, "requests", Requests, "createBody", LastCreateBody,
                    "userTexts", UserTexts.ToArray(), "userImages", UserImages.ToArray(), "userBlocks", UserBlocks.ToArray(), "toolResults", ToolResults.ToArray(), "confirmations", Confirmations.ToArray(), "headers", Headers.Take(8).ToArray(), "budgetCentsSet", BudgetCentsSet);
        }

        // the next call on any session gets a 404, like a session Anthropic ended (the engine then makes a fresh one)
        public void ForgetSessions()
        {
            lock (gate)
            {
                foreach (var s in sessions.Values) foreach (var cl in s.Clients) cl.Dead = true;   // the streams end, as they do when Anthropic ends a session
                sessions.Clear();
            }
        }
    }
}
