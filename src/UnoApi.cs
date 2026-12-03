// Squall Uno: the HTTP side. A small client for Anthropic's Managed Agents API (agents, sessions, events, the event stream).
// HttpWebRequest, because the .NET Framework compiler Squall uses has no System.Net.Http by default.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Squall
{
    class UnoApiException : Exception
    {
        public readonly int Status;      // the HTTP status, or 0 when nothing came back (no network, timeout)
        public readonly string Kind;     // Anthropic's error type, e.g. authentication_error, or "network", "timeout", "no_key"
        public UnoApiException(int status, string kind, string message) : base(message) { Status = status; Kind = kind ?? ""; }

        // worth trying again a little later
        public bool Transient { get { return Status == 0 && Kind != "no_key" && Kind != "blocked" || Status == 408 || Status == 429 || Status >= 500; } }
        public bool AuthProblem { get { return Status == 401 || Status == 403; } }
    }

    class UnoApi
    {
        public string BaseUrl = "https://api.anthropic.com";
        public Func<string> Key;
        public Func<string> Workspace;     // sent as anthropic-workspace-id when it gives one (a key that is not tied to a workspace needs it)
        public string Version ="2026-10-21";   // the version every Managed Agents example in Anthropic's docs sends (checked 3 Nov 2026)
        public string Beta = "managed-agents-2026-04-01";
        public int TimeoutMs = 30000;
        public Action<string> Log;

        static UnoApi()
        {
            // the API needs TLS 1.2 or newer, and a program built without a target framework starts with the old defaults
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch (Exception) { }
            try { ServicePointManager.Expect100Continue = false; ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 12); } catch (Exception) { }
        }

        // The key may go to Anthropic, or to a fake server on this very PC (the self-test and the unit tests), and nowhere else.
        public static bool BaseAllowed(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl)) return false;
            string b = baseUrl.TrimEnd('/').ToLowerInvariant();
            return b == "https://api.anthropic.com" || b.StartsWith("http://127.0.0.1:") || b.StartsWith("http://localhost:");
        }

        void Say(string line) { var l = Log; if (l != null) { try { l(UnoKeyStore.Scrub(line, Key == null ? "" : Key())); } catch (Exception) { } } }

        HttpWebRequest Make(string method, string pathAndQuery, bool stream)
        {
            if (!BaseAllowed(BaseUrl)) throw new UnoApiException(0, "blocked", "Uno only talks to api.anthropic.com.");
            string key = Key == null ? "" : (Key() ?? "");
            if (key.Length == 0) throw new UnoApiException(0, "no_key", "No API key is set for Uno.");
            var req = (HttpWebRequest)WebRequest.Create(BaseUrl.TrimEnd('/') + pathAndQuery);
            req.Method = method;
            req.Headers["x-api-key"] = key;
            req.Headers["anthropic-version"] = Version;
            req.Headers["anthropic-beta"] = Beta;
            string ws = Workspace == null ? "" : (Workspace() ?? "");
            if (ws.Length > 0) req.Headers["anthropic-workspace-id"] = ws;
            req.UserAgent = "SquallUno/1.0";
            req.Accept = stream ? "text/event-stream" : "application/json";
            req.KeepAlive = true;
            req.ReadWriteTimeout = stream ? 300000 : TimeoutMs;
            if (!stream) req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Headers["Cache-Control"] = "no-cache";
            return req;
        }

        static async Task<T> Timed<T>(Task<T> t, int ms, HttpWebRequest req)
        {
            var done = await Task.WhenAny(t, Task.Delay(ms)).ConfigureAwait(false);
            if (done != t)
            {
                try { req.Abort(); } catch (Exception) { }
                var observed = t.ContinueWith(x => { var ignore = x.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new UnoApiException(0, "timeout", "Anthropic did not answer in time.");
            }
            return await t.ConfigureAwait(false);
        }

        static UnoApiException Wrap(WebException ex)
        {
            var resp = ex.Response as HttpWebResponse;
            if (resp == null) return new UnoApiException(0, ex.Status == WebExceptionStatus.Timeout ? "timeout" : "network", "Could not reach Anthropic: " + ex.Message);
            int status = (int)resp.StatusCode;
            string text = "";
            try { using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) text = sr.ReadToEnd(); } catch (Exception) { }
            finally { try { resp.Close(); } catch (Exception) { } }
            var d = UJ.Parse(text);
            var err = UJ.O(d, "error");
            string kind = err != null ? UJ.S(err, "type") : "", msg = err != null ? UJ.S(err, "message") : "";
            if (msg.Length == 0) msg = text.Length > 0 ? UJ.Clip(text, 300) : resp.StatusDescription;
            // a key that is not tied to one workspace: say how to fix it in Uno itself (Storm's first real call, 3 Nov 2026)
            if (status == 400 && msg.IndexOf("anthropic-workspace-id", StringComparison.OrdinalIgnoreCase) >= 0)
                msg += " Fix: paste the workspace id in Uno's setup (Claude Console, Settings, Workspaces), or make a new key for one workspace.";
            return new UnoApiException(status, kind, "Anthropic said " + status + ": " + msg);
        }

        public async Task<Dictionary<string, object>> CallAsync(string method, string path, object body)
        {
            var req = Make(method, path, false);
            Say(method + " " + path);
            try
            {
                int wait = TimeoutMs;
                if (body != null)
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(UJ.Ser(body));
                    req.ContentType = "application/json";
                    req.ContentLength = bytes.Length;
                    wait = TimeoutMs + bytes.Length / 100;   // a message with pictures can be megabytes: one more second for every 100 KB, so a slow line does not time out half way
                    using (var rs = await Timed(req.GetRequestStreamAsync(), TimeoutMs, req).ConfigureAwait(false))
                        await rs.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                }
                else if (method == "POST") { req.ContentType = "application/json"; req.ContentLength = 0; }
                using (var resp = (HttpWebResponse)await Timed(req.GetResponseAsync(), wait, req).ConfigureAwait(false))
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string text = await sr.ReadToEndAsync().ConfigureAwait(false);
                    return UJ.Parse(text) ?? new Dictionary<string, object>();
                }
            }
            catch (WebException ex) { throw Wrap(ex); }
        }

        public Task<Dictionary<string, object>> GetAgent(string id, int version)
        {
            return CallAsync("GET", "/v1/agents/" + Uri.EscapeDataString(id) + (version > 0 ? "?version=" + version : ""), null);
        }

        public Task<Dictionary<string, object>> CreateSession(object body) { return CallAsync("POST", "/v1/sessions", body); }

        public Task<Dictionary<string, object>> GetSession(string id) { return CallAsync("GET", "/v1/sessions/" + Uri.EscapeDataString(id), null); }

        public Task<Dictionary<string, object>> SetBudget(string id, int cents)
        {
            return CallAsync("POST", "/v1/sessions/" + Uri.EscapeDataString(id),
                UJ.Obj("budget", UJ.Obj("type", "limit", "max_list_cost", UJ.Obj("amount", cents.ToString(System.Globalization.CultureInfo.InvariantCulture), "currency", "USD"))));
        }

        public Task<Dictionary<string, object>> SendEvents(string sessionId, List<object> events)
        {
            return CallAsync("POST", "/v1/sessions/" + Uri.EscapeDataString(sessionId) + "/events?beta=true", UJ.Obj("events", events));
        }

        // events newest-last, from a time on (compared with processed_at) or from a page cursor
        public Task<Dictionary<string, object>> ListEvents(string sessionId, string page, string sinceIso, int limit)
        {
            var q = new StringBuilder("?beta=true&order=asc&limit=" + limit);
            if (!string.IsNullOrEmpty(page)) q.Append("&page=").Append(Uri.EscapeDataString(page));
            else if (!string.IsNullOrEmpty(sinceIso)) q.Append("&created_at%5Bgte%5D=").Append(Uri.EscapeDataString(sinceIso));
            return CallAsync("GET", "/v1/sessions/" + Uri.EscapeDataString(sessionId) + "/events" + q, null);
        }

        // The event stream. The caller reads it line by line on its own thread and closes the response to stop it.
        public async Task<HttpWebResponse> OpenStream(string sessionId)
        {
            var req = Make("GET", "/v1/sessions/" + Uri.EscapeDataString(sessionId) + "/events/stream?beta=true", true);
            Say("GET stream " + sessionId);
            try { return (HttpWebResponse)await Timed(req.GetResponseAsync(), 30000, req).ConfigureAwait(false); }
            catch (WebException ex) { throw Wrap(ex); }
        }
    }

    // Server-Sent Events: "data:" lines make an event, a blank line ends it, lines that start with ":" are keep-alives.
    static class UnoSse
    {
        // The next event's data (several data lines join with a newline), or null when the stream has ended.
        public static string ReadData(TextReader r)
        {
            StringBuilder data = null;
            string line;
            while ((line = r.ReadLine()) != null)
            {
                if (line.Length == 0) { if (data != null) return data.ToString(); continue; }
                if (line[0] == ':') continue;
                int c = line.IndexOf(':');
                string field = c < 0 ? line : line.Substring(0, c);
                string val = c < 0 ? "" : line.Substring(c + 1);
                if (val.Length > 0 && val[0] == ' ') val = val.Substring(1);
                if (field == "data")
                {
                    if (data == null) data = new StringBuilder(); else data.Append('\n');
                    data.Append(val);
                }
            }
            return data == null ? null : data.ToString();
        }
    }
}
