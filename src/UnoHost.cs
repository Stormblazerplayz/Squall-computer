// Squall Uno: Uno's side of the Squall window. MainForm is partial so this file can reach the To do list, the vault, the team and the page
// without growing App.cs. In a self-test the engine talks to a fake Anthropic server on this PC and to fake screens, and keeps its files in
// the self-test folder, so a test never reaches the real API, Storm's files or his screen. C# 5 only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Squall
{
    partial class MainForm
    {
        UnoEngine uno;
        UnoBar unoBar;
        FakeAnthropic unoFake;
        readonly Dictionary<string, FakeScreen> unoScreens = new Dictionary<string, FakeScreen>();
        readonly object unoGate = new object();

        sealed class UnoHostAdapter : IUnoHost
        {
            readonly MainForm f;
            public UnoHostAdapter(MainForm f) { this.f = f; }
            public string DataDir { get { return f.opt.SelfTest ? Path.Combine(f.opt.SelfTestDir, "uno-data") : f.dataDir; } }
            public string LocalDir { get { return f.opt.SelfTest ? Path.Combine(f.opt.SelfTestDir, "uno-local") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squall"); } }
            public bool SelfTest { get { return f.opt.SelfTest; } }
            public void Emit(Dictionary<string, object> ev) { f.UnoEmit(ev); }
            public string TodoRead() { return f.TodoRead(); }
            public void TodoSave(object items) { f.TodoSave(items); }
            public object VaultSearch(string query) { return f.VaultSearch(query); }
            public string VaultRead(string rel) { return f.VaultRead(rel); }
            public void VaultAppend(string rel, string text) { f.VaultAppend(rel, text); }

            public object Bots()
            {
                var res = new List<object>();
                var arr = f.team != null && f.team.ContainsKey("agents") ? f.team["agents"] as System.Collections.ArrayList : null;
                if (arr != null)
                    foreach (object o in arr)
                    {
                        var d = o as Dictionary<string, object>;
                        if (d != null) res.Add(new Dictionary<string, object> { { "name", Str(d, "name") }, { "role", Str(d, "role") } });
                    }
                return res;
            }

            public object Sessions()
            {
                var res = new List<object>();
                if (f.opt.SelfTest) return res;
                var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                foreach (var d in f.FindDesktopSessions().OfType<Dictionary<string, object>>()
                    .Where(x => !(x.ContainsKey("archived") && x["archived"] is bool && (bool)x["archived"]))
                    .OrderByDescending(x => Convert.ToInt64(x["modified"])).Take(15))
                    res.Add(new Dictionary<string, object> { { "title", Str(d, "title") }, { "modified", epoch.AddMilliseconds(Convert.ToInt64(d["modified"])).ToLocalTime().ToString("MMM d HH:mm") } });
                return res;
            }

            public void Attention(string text)
            {
                if (f.opt.SelfTest) return;
                try { f.BeginInvoke(new Action(() => f.Attention("Lightning", text))); } catch (Exception) { }
            }

            public void Log(string line) { f.Log("uno: " + line); }

            // Lightning is using Storm's own screen and Squall is in the way (it is the window in front every time he has just typed to it): minimize it, on the window's own thread,
            // and wait for that to happen. It is not brought back afterwards (Storm does that from the taskbar). The self-test never touches its window: it only makes the fake
            // desktop show another app, and writes "step-aside" in the fake screen's log.
            public void StepAside()
            {
                if (f.opt.SelfTest)
                {
                    FakeScreen s;
                    lock (f.unoGate) { if (f.unoScreens.TryGetValue("desktop", out s)) { s.Front = "notepad|Untitled - Notepad"; s.Log.Add("step-aside"); } }
                    return;
                }
                if (f.shuttingDown || f.IsDisposed || !f.IsHandleCreated) return;
                f.Invoke(new Action(() => { if (f.WindowState != FormWindowState.Minimized) f.WindowState = FormWindowState.Minimized; }));
            }
        }

        // from any thread to the page
        void UnoEmit(Dictionary<string, object> ev)
        {
            if (shuttingDown || IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(() => Post(ev))); } catch (Exception) { }
        }

        UnoEngine UnoGet()
        {
            lock (unoGate)
            {
                if (uno != null) return uno;
                var e = new UnoEngine(new UnoHostAdapter(this), opt.SelfTest ? (Func<string, string>)(n => "") : null);
                e.BarHook = UnoBarShow;
                if (opt.SelfTest) UnoSelfTestSetup(e);
                uno = e;
                return e;
            }
        }

        // runs once the page is up: if Storm has set Uno up, the stream to Lightning opens now and stays open while Squall runs
        void UnoBoot()
        {
            try { UnoGet().Start(); } catch (Exception ex) { Log("uno boot: " + ex.Message); }
        }

        void UnoShutdown()
        {
            try { lock (unoGate) { if (uno != null) uno.Dispose(); } } catch (Exception ex) { Log("uno close: " + ex.Message); }
            try { if (unoBar != null && !unoBar.IsDisposed) unoBar.Close(); } catch (Exception) { }
            try { if (unoFake != null) unoFake.Dispose(); } catch (Exception) { }
        }

        object UnoCmd(Dictionary<string, object> a)
        {
            string what = Str(a, "do");
            if (what == "selfInfo")
            {
                if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                UnoGet();
                return unoFake == null ? null : unoFake.Stats();
            }
            if (what == "selfScreen")   // self-test: what the fake screen shows is in front, and where its mouse is
            {
                if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                FakeScreen s;
                if (!unoScreens.TryGetValue(Str(a, "id"), out s)) return false;
                if (a.ContainsKey("front")) s.Front = Str(a, "front");
                if (a.ContainsKey("log")) return s.Log.ToArray();
                return true;
            }
            if (what == "selfClock")    // self-test: Uno's own clock (wake-up times, the gap between wake-ups) runs this many minutes ahead, so a test need not wait for real time
            {
                if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                int minutes = Int(a, "minutes", 0);
                UnoGet().Now = () => DateTime.Now.AddMinutes(minutes);
                return true;
            }
            if (what == "selfFresh")    // self-test: Uno drops its session the way an update does (his tools changed), the feed stays: the next message opens a refreshed session
            {
                if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                UnoGet().DropSessionLikeAnUpdate();
                return true;
            }
            if (what == "selfBin")      // self-test: what Windows really says about the Recycle Bin of the system drive (the same lookup Uno makes before a delete). Only read, nothing is changed.
            {
                if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                var res = new Dictionary<string, object>();
                try
                {
                    string root = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.System));
                    long used, items;
                    int hr = WindowsBin.QuerySize(root, out used, out items);
                    var bin = new WindowsBin().Of(root);
                    res["threw"] = false; res["root"] = root; res["hr"] = hr; res["sizeNow"] = used; res["readable"] = bin.Readable; res["off"] = bin.Off;
                    res["max"] = bin.MaxBytes; res["used"] = bin.UsedBytes; res["why"] = bin.Why;
                }
                catch (Exception ex) { res["threw"] = true; res["error"] = ex.Message; }
                return res;
            }
            return UnoGet().Command(what, a);
        }

        // the bar on Storm's screen while Uno uses it (a test never shows it); gone, with its hotkey, as soon as Uno is done
        void UnoBarShow(bool on)
        {
            if (opt.SelfTest || shuttingDown || IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (on)
                    {
                        if (unoBar == null || unoBar.IsDisposed)
                        {
                            unoBar = new UnoBar();
                            unoBar.OnStop = () => { var e = uno; if (e != null) Task.Run(() => e.StopAll()); };
                        }
                        if (!unoBar.Visible) unoBar.Show();
                    }
                    else if (unoBar != null && !unoBar.IsDisposed) { unoBar.Close(); unoBar = null; }
                }));
            }
            catch (Exception) { }
        }

        void UnoSelfTestSetup(UnoEngine e)
        {
            unoFake = new FakeAnthropic();
            unoFake.Start();
            unoScreens["starx"] = new FakeScreen("starx", "the Starx PC");
            unoScreens["desktop"] = new FakeScreen("desktop", "your screen");
            e.UseFakes(unoFake.Url, "fake-key-for-the-self-test", id => { FakeScreen s; return unoScreens.TryGetValue(id, out s) ? s : null; });
            e.Command("setConfig", new Dictionary<string, object> { { "agentId", "agent_fake" }, { "environmentId", "env_fake" } });
        }
    }
}
