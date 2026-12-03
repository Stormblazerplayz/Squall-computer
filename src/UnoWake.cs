// Squall Uno: the pure rules behind two new things, so they can be tested with no window and no server.
//   UnoWake     - wake-ups. Storm, 4 Nov 2026: "Make Uno wake and say something everytime I either focus the app, start typing, or a scheduled time.
//                 Make that a feature." Then, seeing a canned "Welcome back. Nothing needs you." in the bubble: "ITS A PREMADE REPLY AND NOT LIGHTNING SO FIX IT".
//                 So: every wake-up that asks is a real message to Lightning and the words in the bubble are Lightning's own; Squall writes none. Then (16:00, 16:04):
//                 "Just wasting usage" and "I don't want lightning just willingly doing loops like its not aware of it": Lightning is asked only when a model turn is
//                 worth it, only about what is NEW, with its own last lines in front of it, and it may answer exactly SKIP. This file holds when a wake-up may go out,
//                 what Lightning is told, and the words of the quiet notes.
//   UnoPictures - pictures in Uno. Storm: "Also I can't send screenshots in Uno yet." What a picture must look like before it goes to Anthropic.
// C# 5 only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Squall
{
    static class UnoWake
    {
        // ===== THE WAKE-UP NUMBERS, ALL IN ONE PLACE =====
        // The DOT wakes at every trigger (he comes back to Squall, he starts typing in Uno's box, a time he set): a ring and a glow, which cost nothing. LIGHTNING is asked
        // (a real model turn, which costs money) only when a turn is worth it. Storm, 4 Nov 2026, 16:00: "Just wasting usage. That's what I don't want lightning doing"
        // (three focus wake-ups in six minutes, each repeating "Six items are waiting on you"), and 16:04: "I don't want lightning just willingly doing loops like its not
        // aware of it" (filler lines like "I'm here. Finish your thought"). So:
        //   a set time ................ always asks (it may look at his To do list: UsesTools)
        //   he comes back to Squall ... asks only if he was away WakeAwayMinutes or more (his setting, 30: it may use tools), OR something NEW needs him since the last
        //                               wake-up that asked (NotWorth, UnoEngine.CurrentNeeds: only ids not in the saved list count; then ONE quick line, no tools, with only the
        //                               new items in the message). Otherwise the dot wakes and nothing else happens: no message, no bubble, no note, one line in squall.log.
        //   he starts typing in Uno ... never asks: the dot wakes and that is all
        // The numbers:
        //   GapSeconds        60   no two wake-ups closer than this: an anti-flicker gap, so the dot, the bubble and the feed stay calm when he alt-tabs back and forth
        //   FocusGapMinutes   10   no two FOCUS wake-ups that asked closer than this (a question card never waits for a wake-up: it shows itself, see UnoEngine.CurrentNeeds)
        //   DailyCap         100   a fuse for a runaway loop, not a limit he should ever meet
        //   CostPercent       85   none once the session has used this share of its spending cap: the rest of the money is for what he asks himself
        //   WindowMinutes     30   a scheduled time may go up to this long after its minute (a missed 09:00 is not sent at 17:00)
        //   HistoryLines       3   every message to Lightning carries its own last three wake-up lines and how many wake-ups there were in the last hour, so it can tell when it
        //                          would repeat itself; it answers exactly SKIP then (IsSkip: never shown, never in the feed, never a note, but it still counts for the gap and the fuse)
        // Also never (see WhyNot): while a question waits for him, while Lightning is mid-turn or paused, after he pressed Stop until he writes again, or without a key.
        // His settings: a switch each for coming back and for typing (typing: whether the dot wakes), the set times (up to 6), "ask Lightning" (off = the dot wakes
        // silently, with no line at all), and WakeAwayMinutes (default 30): how long away is "a long while" (asks, and may use tools: UsesTools).
        // The page has its own three numbers, the same story, in web\uno.js: coming back counts after 3 s away, typing after 20 s without a keystroke, and the
        // bubble with Lightning's words stays at least 6 s. A guard that stops a wake-up that WOULD have asked is never silent: a quiet note says so (UnoEngine.SkipWake);
        // "nothing new", "too soon" and SKIP are only in squall.log.
        public const int GapSeconds = 60, DailyCap = 100, CostPercent = 85, WindowMinutes = 30, FocusGapMinutes = 10, HistoryLines = 3;
        public const string TooSoonWhy = "the last wake-up was less than a minute ago";

        // What every message to Lightning says about repeating itself (Storm, 4 Nov 2026, 16:04). Word for word: the checks pin it.
        public const string RepeatRule = "You are woken automatically. If you would repeat or paraphrase any of these, or nothing is new or useful, answer exactly SKIP. Never announce that you are listening, ready or here.";

        // Lightning's answer to a wake-up that is nothing to show: exactly SKIP (any case, with spaces, a full stop or quotes around it) or nothing at all
        public static bool IsSkip(string text)
        {
            string t = (text ?? "").Trim().Trim('.', '!', '*', '_', '`', '"', '\'', '-', '—', ' ', '\t', '\r', '\n');
            return t.Length == 0 || string.Equals(t, "SKIP", StringComparison.OrdinalIgnoreCase);
        }

        // "29 s", "12 min", "2 h 5 min": for squall.log, where a short word is easier to scan than "29 seconds"
        public static string ShortAway(int seconds)
        {
            if (seconds < 60) return Math.Max(0, seconds) + " s";
            int min = seconds / 60;
            if (min < 60) return min + " min";
            int h = min / 60, m = min % 60;
            return m == 0 ? h + " h" : h + " h " + m + " min";
        }

        // Is a focus wake-up worth a model turn? "" = yes; otherwise why not, for the log: he was away less than the limit AND nothing new needs him
        public static string NotWorth(int awaySec, int awayMinutes, int newNeeds)
        {
            if (newNeeds > 0 || awaySec >= awayMinutes * 60) return "";
            return "nothing new, away " + ShortAway(awaySec);
        }

        // Two focus wake-ups that asked must be FocusGapMinutes apart at least. "" = fine; otherwise the words for the log
        public static string FocusTooSoon(DateTime now, DateTime lastFocus)
        {
            if (lastFocus == DateTime.MinValue) return "";
            double sec = (now - lastFocus).TotalSeconds;
            if (sec < 0 || sec >= FocusGapMinutes * 60) return "";      // (a clock that went back is not "too soon")
            return "too soon: the last coming-back that asked Lightning was " + ShortAway((int)sec) + " ago, and they are " + FocusGapMinutes + " min apart at least";
        }

        // One of Lightning's own earlier wake-up lines, as the next message shows it back to it
        public class WakeLine
        {
            public DateTime At;
            public string Kind = "", Label = "", Text = "";
        }

        public static string HistoryLine(WakeLine w)
        {
            string text = System.Text.RegularExpressions.Regex.Replace(w.Text ?? "", @"\s+", " ").Trim();
            if (text.Length > 160) text = text.Substring(0, 159).TrimEnd() + "…";
            return "- " + w.At.ToString("HH:mm", CultureInfo.InvariantCulture) + " (" + w.Label + "): \"" + text + "\"";
        }

        // The scheduled wake-up that is due now, as a key "yyyy-MM-dd|HH:mm", or "". Each time fires once a day, from its minute up to 30 minutes
        // later: a 09:00 that was missed (Squall was closed, Lightning was busy the whole half hour) is not sent at 17:00. A window that runs past
        // midnight still belongs to the day it started on.
        public static string DueTime(DateTime now, IEnumerable<string> times, ICollection<string> fired)
        {
            foreach (string t in times)
            {
                if (!UnoSettings.ValidTime(t)) continue;
                foreach (int back in new[] { 0, 1 })
                {
                    DateTime day = now.Date.AddDays(-back);
                    DateTime at = day.AddHours(int.Parse(t.Substring(0, 2), CultureInfo.InvariantCulture)).AddMinutes(int.Parse(t.Substring(3, 2), CultureInfo.InvariantCulture));
                    double late = (now - at).TotalMinutes;
                    if (late < 0 || late > WindowMinutes) continue;
                    string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + t;
                    if (!fired.Contains(key)) return key;
                }
            }
            return "";
        }

        public static string TimeOf(string key) { int i = key.IndexOf('|'); return i < 0 ? key : key.Substring(i + 1); }

        // the moment a key's time begins: "2026-11-04|09:00" is 4 Nov 2026, 09:00 (MinValue for a key that is not one)
        public static DateTime AtOf(string key)
        {
            DateTime d;
            string t = TimeOf(key), day = key.Length > 10 ? key.Substring(0, 10) : "";
            if (!UnoSettings.ValidTime(t) || !DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return DateTime.MinValue;
            return d.AddHours(int.Parse(t.Substring(0, 2), CultureInfo.InvariantCulture)).AddMinutes(int.Parse(t.Substring(3, 2), CultureInfo.InvariantCulture));
        }

        // Why a wake-up may not go out right now ("" = it may). Every rule is a guard against Storm being bothered or charged for nothing, and every one is worded
        // for him ("you"): it ends up in a quiet note in the feed and in squall.log (UnoEngine.SkipWake).
        public static string WhyNot(UnoSettings s, bool hasKey, string state, int openCards, DateTime now, DateTime lastWake, int wakesToday, int costCents, int budgetCents, bool halted)
        {
            if (!s.Configured) return "Uno is not set up yet";
            if (!hasKey) return "there is no key yet";
            if (openCards > 0) return "a question is waiting for you";
            if (state == "working") return "Lightning is busy answering something";
            if (state == "budget") return "Lightning is paused at its spending cap (budget)";
            if (state != "ready") return "Lightning is not ready (" + state + ")";
            if (halted) return "you pressed Stop and have not written since";
            if ((now - lastWake).TotalSeconds < GapSeconds) return TooSoonWhy;       // (the engine only logs this one: a few seconds behind another wake-up is not worth a note)
            if (wakesToday >= DailyCap) return "that is enough wake-ups for today (" + DailyCap + ")";
            if (budgetCents > 0 && (long)costCents * 100 >= (long)budgetCents * CostPercent) return "the session is near its spending cap";
            return "";
        }

        // "40 seconds", "47 minutes", "1 hour", "2 hours 5 minutes", "1 day 3 hours"
        public static string FormatAway(int seconds)
        {
            if (seconds < 1) return "a moment";
            if (seconds < 60) return seconds + (seconds == 1 ? " second" : " seconds");
            int min = seconds / 60;
            if (min < 60) return min + (min == 1 ? " minute" : " minutes");
            int h = min / 60, m = min % 60;
            if (h >= 24)
            {
                int dd = h / 24, hh = h % 24;
                string ds = dd + (dd == 1 ? " day" : " days");
                return hh == 0 ? ds : ds + " " + hh + (hh == 1 ? " hour" : " hours");
            }
            string hs = h + (h == 1 ? " hour" : " hours");
            return m == 0 ? hs : hs + " " + m + (m == 1 ? " minute" : " minutes");
        }

        // How a wake-up is named for him: in the quiet note "Wake-up (...)" and in the log. kind: focus (he came back), typing (he started in Uno's box), time (a set time).
        public static string Label(string kind, string at, int awaySec)
        {
            if (kind == "time") return at;
            if (kind == "typing") return "you started typing";
            return "you came back" + (awaySec >= 3 ? " after " + FormatAway(awaySec) : "");
        }

        public static string Note(string label) { return "Wake-up (" + label + ")"; }
        public static string SkipNote(string label, string why) { return "Wake-up skipped (" + label + "): " + why + "."; }

        // Which wake-ups may use tools (look at his To do list first, as the first version of this feature did): a set time, and a focus after a long absence
        // (WakeAwayMinutes or more). A focus that asks only because something NEW needs him is ONE quick line with no tools: a few seconds, and cheap.
        public static bool UsesTools(string kind, int awaySec, int awayMinutes) { return kind == "time" || (kind == "focus" && awaySec >= awayMinutes * 60); }

        // What Lightning is sent. It says which trigger it was, how long he was away, the time, what is NEW for him since its last wake-up (never the whole list again: that
        // is what made it repeat itself), how many wake-ups it has had in the last hour, its own last wake-up lines, the rule about repeating, and what to answer: one
        // short line of its own about what is new, or exactly SKIP. The words in the bubble are the answer; Squall adds none.
        //   fresh        the new things, already in words (at most three are listed, then "and N more"); empty = nothing new
        //   tools        UsesTools: true = it may look at his To do list first; false = a quick line, no tools
        //   wakesLastHour  how many wake-ups in the last hour, this one included
        //   recent       Lightning's own last wake-up lines (the engine keeps HistoryLines of them), oldest first
        public static string Prompt(string kind, string at, int awaySec, DateTime now, IList<string> fresh, bool tools, int wakesLastHour, IList<WakeLine> recent)
        {
            string what;
            if (kind == "time") what = "it is a time Storm set for a wake-up (" + at + ")";
            else what = "Storm just came back to Squall" + (awaySec >= 3 ? " after " + FormatAway(awaySec) + " away" : "");
            var sb = new StringBuilder();
            sb.Append("[Squall wake-up: ").Append(what).Append(". Storm did not type this message; Squall sent it.]\n");
            sb.Append("It is ").Append(now.ToString("HH:mm", CultureInfo.InvariantCulture)).Append(" on ").Append(now.ToString("dddd", CultureInfo.InvariantCulture)).Append(".");
            if (fresh != null && fresh.Count > 0)
            {
                sb.Append(" Squall found these NEW things: ").Append(string.Join("; ", fresh.Take(3).ToArray()));
                if (fresh.Count > 3) sb.Append("; and ").Append(fresh.Count - 3).Append(" more");
                sb.Append(".");
            }
            else sb.Append(" Nothing new needs him since your last wake-up.");
            sb.Append("\nWake-ups in the last hour: ").Append(Math.Max(1, wakesLastHour)).Append(" (this one included).");
            if (recent != null && recent.Count > 0)
            {
                sb.Append(" Your own last wake-up lines, oldest first:");
                foreach (WakeLine w in recent.Skip(Math.Max(0, recent.Count - HistoryLines))) sb.Append("\n").Append(HistoryLine(w));
            }
            else sb.Append(" You have not said anything in a wake-up yet.");
            sb.Append("\n").Append(RepeatRule);
            if (tools)
            {
                sb.Append("\nSay ONE short, useful thing (at most 40 words) about what is NEW only: what needs him now or what you finished; check his To do list first. Do not narrate before or between tools: your whole answer is that one line, or SKIP. ");
                sb.Append("No questions unless he must decide. Do not take any action that needs his yes.");
                return sb.ToString();
            }
            sb.Append("\nAnswer with ONE short line of your own, at most 20 words, about the NEW things only: it shows in a small bubble beside your dot, so write it for him to read at a glance. ");
            sb.Append("Use no tools: this has to be quick. Ask a question only if something above needs his decision, and then say what. If there is nothing to say, answer exactly SKIP.");
            return sb.ToString();
        }
    }

    class UnoPicture
    {
        public string Mime = "", Data = "", Thumb = "";    // Data and Thumb are base64 (no data: prefix)
    }

    // A picture goes to Anthropic as {"type":"image","source":{"type":"base64","media_type":...,"data":...}} in the message's content, before the text.
    // The page has already shrunk it to a JPEG of at most 1568 px (and made a small preview); this checks it again, because the page is not trusted.
    static class UnoPictures
    {
        public const int Max = 4, MaxChars = 4500000, MaxTotalChars = 12000000, MaxThumbChars = 40000;
        static readonly string[] Mimes = { "image/jpeg", "image/png", "image/webp", "image/gif" };

        public static bool MagicMatches(byte[] b, string mime)
        {
            if (b == null) return false;
            switch (mime)
            {
                case "image/jpeg": return b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
                case "image/png": return b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A;
                case "image/gif": return b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8' && (b[4] == '7' || b[4] == '9') && b[5] == 'a';
                case "image/webp": return b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P';
            }
            return false;
        }

        public static bool Check(IEnumerable raw, out List<UnoPicture> pics, out string error)
        {
            pics = new List<UnoPicture>();
            error = "";
            if (raw == null) return true;
            var items = new List<object>();
            foreach (object o in raw) items.Add(o);
            if (items.Count == 0) return true;
            if (items.Count > Max) { error = "Up to 4 pictures per message."; return false; }
            long total = 0;
            foreach (object o in items)
            {
                var d = o as Dictionary<string, object>;
                if (d == null) { error = "A picture came through in a form that cannot be read."; return false; }
                string mime = UJ.S(d, "mime").Trim().ToLowerInvariant(), data = UJ.S(d, "data").Trim(), thumb = UJ.S(d, "thumb").Trim();
                if (mime == "image/jpg") mime = "image/jpeg";
                if (Array.IndexOf(Mimes, mime) < 0) { error = "That kind of picture (" + UJ.Clip(mime, 30) + ") cannot be sent. Use JPEG, PNG, WebP or GIF."; return false; }
                if (data.Length == 0) { error = "A picture is empty."; return false; }
                if (data.Length > MaxChars) { error = "A picture is too big (" + (data.Length / 1000000.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB as sent, 4.5 MB is the most). Try a smaller one."; return false; }
                total += data.Length;
                if (total > MaxTotalChars) { error = "The pictures together are too big (12 MB at most). Send fewer or smaller ones."; return false; }
                byte[] bytes;
                try { bytes = Convert.FromBase64String(data); } catch (FormatException) { error = "A picture was damaged on the way (it is not valid base64)."; return false; }
                if (!MagicMatches(bytes, mime)) { error = "A picture does not look like a real " + mime.Substring(6).ToUpperInvariant() + " file."; return false; }
                if (thumb.Length > MaxThumbChars) { error = "A picture's preview is too big."; return false; }
                if (thumb.Length > 0)
                {
                    byte[] tb;
                    try { tb = Convert.FromBase64String(thumb); } catch (FormatException) { error = "A picture's preview was damaged on the way."; return false; }
                    if (!MagicMatches(tb, "image/jpeg")) { error = "A picture's preview is not a JPEG."; return false; }
                }
                pics.Add(new UnoPicture { Mime = mime, Data = data, Thumb = thumb });
            }
            return true;
        }
    }
}
