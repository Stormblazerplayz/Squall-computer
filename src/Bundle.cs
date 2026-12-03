// One exe (Storm, 1 Dec 2026: "Bro make it one exe for Squall"). Squall.exe carries the page and the two WebView2 files inside
// itself (build.cmd embeds them, listed by tools\bundle.ps1) and unpacks them once per build into workspace\app-parts\<id>\ beside
// itself. <id> comes from the files themselves: a new build gets a new folder, and a folder is never changed under a running Squall.
// An exe built without them (no "web/index.html" inside) still runs the old way, from the web folder beside it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Squall
{
    static class Bundle
    {
        const string Web = "web/", Lib = "lib/", DefaultTeam = "default/team.json";
        static readonly Assembly Me = typeof(Bundle).Assembly;
        static readonly object Gate = new object();
        static string dir;

        public static bool Present { get { return Me.GetManifestResourceInfo(Web + "index.html") != null; } }

        // The managed WebView2 file is looked up here when it isn't beside the exe. Called first, before anything uses a WebView2 type.
        public static void Hook()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                string file = new AssemblyName(e.Name).Name + ".dll";
                if (Me.GetManifestResourceInfo(Lib + file) == null) return null;
                return Assembly.LoadFrom(Path.Combine(Folder(), file));
            };
        }

        // where the parts are unpacked (done on first use)
        public static string Folder()
        {
            lock (Gate)
            {
                if (dir != null) return dir;
                string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), "workspace", "app-parts");
                try { dir = Unpack(beside); }
                catch (UnauthorizedAccessException)   // the exe sits somewhere it may not write: unpack into the user's own app data instead
                {
                    dir = Unpack(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squall", "app-parts"));
                }
                return dir;
            }
        }
        public static string WebFolder { get { return Path.Combine(Folder(), "web"); } }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string path);

        // WebView2's native loader is loaded from the unpacked folder before the first WebView2 call, so later look-ups by its name find it
        public static void LoadNative()
        {
            if (!Present) return;
            string p = Path.Combine(Folder(), "WebView2Loader.dll");
            if (LoadLibrary(p) == IntPtr.Zero) throw new IOException("Could not load " + p + " (Windows error " + Marshal.GetLastWin32Error() + ")");
        }

        // the starting team, for a copy of Squall.exe run in a folder with no team.json
        public static byte[] DefaultTeamJson() { return Read(DefaultTeam); }

        static byte[] Read(string name)
        {
            using (var s = Me.GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var m = new MemoryStream();
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        static string Unpack(string root)
        {
            var names = Me.GetManifestResourceNames().Where(n => n.StartsWith(Web, StringComparison.Ordinal) || n.StartsWith(Lib, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            var parts = names.ToDictionary(n => n, n => Read(n));
            string id;
            using (var sha = SHA256.Create())
            {
                var all = new MemoryStream();
                foreach (string n in names)
                {
                    byte[] head = Encoding.UTF8.GetBytes(n + "|" + parts[n].Length + "|");
                    all.Write(head, 0, head.Length);
                    all.Write(parts[n], 0, parts[n].Length);
                }
                id = BitConverter.ToString(sha.ComputeHash(all.ToArray()), 0, 8).Replace("-", "").ToLowerInvariant();
            }
            string target = Path.Combine(root, id);
            foreach (string n in names)
            {
                // the two WebView2 files sit at the top of the folder, the page in web\
                string path = Path.Combine(target, n.StartsWith(Lib, StringComparison.Ordinal) ? n.Substring(Lib.Length) : n.Replace('/', '\\'));
                if (Same(path, parts[n])) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                Put(path, parts[n]);
            }
            try { Directory.SetLastWriteTimeUtc(target, DateTime.UtcNow); } catch { }
            Tidy(root, target);
            return target;
        }

        static bool Same(string path, byte[] bytes)
        {
            try { return File.Exists(path) && new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).SequenceEqual(bytes); }
            catch (IOException) { return false; }
        }

        // Written under another name first and then renamed, so a second Squall starting at the same moment never reads half a file.
        // The virus scanner holds a brand new file for a moment (seen on the first boot test, 1 Dec), so the rename is retried for up to 15 s.
        static void Put(string path, byte[] bytes)
        {
            string tmp = path + "." + Process.GetCurrentProcess().Id + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            for (int i = 0; ; i++)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(tmp, path);
                    return;
                }
                catch (IOException) { if (i >= 150 && !Same(path, bytes)) throw; }
                catch (UnauthorizedAccessException) { if (i >= 150 && !Same(path, bytes)) throw; }
                if (Same(path, bytes)) { try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } return; }
                Thread.Sleep(100);
            }
        }

        // Folders of earlier builds go, except the two used most recently. Each is renamed before it is deleted: Windows refuses the
        // rename while a running Squall still holds a file in it, so a running build's folder is never touched.
        static void Tidy(string root, string keep)
        {
            try
            {
                var old = Directory.GetDirectories(root).Where(d => !string.Equals(d, keep, StringComparison.OrdinalIgnoreCase)).OrderByDescending(d => Directory.GetLastWriteTimeUtc(d)).Skip(2).ToArray();
                foreach (string d in old)
                {
                    try
                    {
                        string gone = d.EndsWith(".old", StringComparison.Ordinal) ? d : d + ".old";
                        if (gone != d) Directory.Move(d, gone);
                        Directory.Delete(gone, true);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
