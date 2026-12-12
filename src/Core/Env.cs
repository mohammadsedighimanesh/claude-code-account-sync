// Locations, safe file primitives and the "is Claude Desktop running" probe.
using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SidebarSync.Core
{
    public sealed class Env
    {
        public string LocalAppData, RoamingAppData, ClaudeConfigDir, StateDir, RegistryBase, Sandbox;

        public string ProjectsDir { get { return Path.Combine(ClaudeConfigDir, "projects"); } }
        // Transcript folders are named after project paths and can exceed 260 characters.
        public string ProjectsDirLong { get { return Files.Long(ProjectsDir); } }

        public static Env Real()
        {
            var e = new Env
            {
                LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                RoamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                RegistryBase = @"Software"
            };
            string cfg = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            e.ClaudeConfigDir = !string.IsNullOrEmpty(cfg) && Path.IsPathRooted(cfg)
                ? cfg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            e.StateDir = Path.Combine(e.LocalAppData, "ClaudeSidebarSync");
            return e;
        }

        // Every location, registry included, is redirected. Used by tests and by reviewers.
        public static Env ForSandbox(string dir)
        {
            dir = Path.GetFullPath(dir);
            using (var sha = SHA256.Create())
                return new Env
                {
                    Sandbox = dir,
                    LocalAppData = Path.Combine(dir, "Local"),
                    RoamingAppData = Path.Combine(dir, "Roaming"),
                    ClaudeConfigDir = Path.Combine(dir, "Profile", ".claude"),
                    StateDir = Path.Combine(dir, "Local", "ClaudeSidebarSync"),
                    RegistryBase = @"Software\ClaudeSidebarSync-Sandbox\" + Files.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(dir.ToLowerInvariant()))).Substring(0, 12)
                };
        }

        // Only the two documented-by-observation layouts. Nothing else is searched.
        // Where Claude Desktop keeps its data depends on how it was installed: normal installer, Microsoft Store package, or a moved profile.
        // Only a folder that really holds "claude-code-sessions" counts. Links are not followed.
        public IEnumerable<string> SessionRoots()
        {
            var bases = new List<string>(); string data = Path.Combine(LocalAppData, "Claude-Data");
            bases.AddRange(Sub(data, "*"));
            bases.AddRange(Sub(RoamingAppData, "Claude*")); bases.AddRange(Sub(LocalAppData, "Claude*"));
            foreach (string pkg in Sub(Path.Combine(LocalAppData, "Packages"), "*Claude*"))
                foreach (string part in new[] { "Roaming", "Local" })
                {
                    string cache = Path.Combine(pkg, "LocalCache", part);
                    bases.AddRange(Sub(cache, "Claude*")); bases.AddRange(Sub(Path.Combine(cache, "Claude-Data"), "*"));
                }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in bases)
            {
                string r = Path.Combine(d, "claude-code-sessions");
                // "Claude-3p" belongs to installations that an organisation runs with another provider.
                if (!Path.GetFileName(d).EndsWith("-3p", StringComparison.OrdinalIgnoreCase) && Directory.Exists(r) && !Files.IsReparse(r) && seen.Add(Files.Id(r) ?? r)) yield return r;
            }
        }
        static IEnumerable<string> Sub(string dir, string pattern)
        {
            try { return Directory.Exists(dir) && !Files.IsReparse(dir) ? Directory.GetDirectories(dir, pattern).Where(d => !Files.IsReparse(d)).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToArray() : new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; } catch (IOException) { return new string[0]; }
        }
    }

    public static class Files
    {
        public const string TempPrefix = ".css3-";
        static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        // Project paths can exceed 260 characters.
        public static string Long(string p) { return p.StartsWith(@"\\", StringComparison.Ordinal) ? p : @"\\?\" + Path.GetFullPath(p); }
        public static bool IsReparse(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
        public static string Sha(byte[] b) { using (var s = SHA256.Create()) return Hex(s.ComputeHash(b)); }
        public static byte[] Utf8(string s) { return StrictUtf8.GetBytes(s); }
        public static string Text(byte[] b) { return StrictUtf8.GetString(b); }

        // Read-only, and never blocks another program from writing, renaming or deleting.
        public static byte[] ReadShared(string path, int maxBytes, bool headOnly)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (!headOnly && f.Length > maxBytes) throw new InvalidDataException("file too large");
                var buf = new byte[(int)Math.Min(f.Length, maxBytes)];
                int n = 0, r;
                while (n < buf.Length && (r = f.Read(buf, n, buf.Length - n)) > 0) n += r;
                if (n != buf.Length) System.Array.Resize(ref buf, n);
                return buf;
            }
        }
        public static string ShaOfFile(string path) { return File.Exists(path) ? Sha(ReadShared(path, 64 << 20, false)) : null; }

        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoNative { public uint Attributes, C1, C2, A1, A2, W1, W2, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, out FileInfoNative i);
        // Windows' own number for a file. It survives a rename, and a second file never gets it, not even with the same name and content.
        // So it proves whether the file at a path is the very one this tool wrote. Null = cannot be determined.
        public static string Id(string path)
        {
            if (!File.Exists(path)) return null;
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                FileInfoNative i;
                if (!GetFileInformationByHandle(f.SafeFileHandle, out i) || (i.IndexHigh == 0 && i.IndexLow == 0)) return null;
                return i.Volume.ToString("x8") + "-" + i.IndexHigh.ToString("x8") + i.IndexLow.ToString("x8");
            }
        }

        static string WriteTemp(string target, byte[] data)
        {
            string tmp = Path.Combine(Path.GetDirectoryName(target), TempPrefix + Guid.NewGuid().ToString("N") + ".tmp");
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                f.Write(data, 0, data.Length);
                f.Flush(true);
            }
            return tmp;
        }

        // Atomic; throws if the target already exists (never overwrites).
        // 'ready' runs after the data is on disk, as the last step before the change. It receives the temporary file and may refuse by throwing.
        public static void AtomicCreate(string target, byte[] data, Action<string> ready = null)
        {
            string tmp = WriteTemp(target, data);
            try { if (ready != null) ready(tmp); File.Move(tmp, target); } catch { TryDelete(tmp); throw; }
        }

        public static Action<string> Gap;   // test hook between the last check and the change; null in production

        // Atomic replace, only if the target still has the expected content. The replaced version is kept
        // until it has been checked too, so a change that slipped into the last microseconds is put back.
        public static void AtomicReplace(string target, byte[] data, string expectedSha, Action<string> ready = null)
        {
            string tmp = WriteTemp(target, data), bak = Path.ChangeExtension(tmp, ".bak");
            try
            {
                if (ready != null) ready(tmp);
                if (ShaOfFile(target) != expectedSha) throw new ConflictException(Why.TargetChanged);
                if (Gap != null) Gap(target);
                File.Replace(tmp, target, bak);
            }
            catch
            {
                if (!File.Exists(target) && File.Exists(bak)) File.Move(bak, target);    // half-finished replace
                TryDelete(tmp);
                throw;
            }
            if (ShaOfFile(bak) != expectedSha)
            {
                File.Replace(bak, target, null);
                throw new ConflictException(Why.PutBack);
            }
            TryDelete(bak);
        }

        // Moves the file aside first and deletes it only if it is exactly the file that is expected: same content and same file number.
        public static void AtomicDelete(string target, string expectedSha, string expectedId)
        {
            if (ShaOfFile(target) != expectedSha) throw new ConflictException(Why.TargetChanged);
            if (expectedId == null || Id(target) != expectedId) throw new ConflictException(Why.NotOurs);
            if (Gap != null) Gap(target);
            string bak = Path.Combine(Path.GetDirectoryName(target), TempPrefix + Guid.NewGuid().ToString("N") + ".bak");
            File.Move(target, bak);
            bool same = false;
            try { same = ShaOfFile(bak) == expectedSha && Id(bak) == expectedId; } finally { if (!same) File.Move(bak, target); }
            if (!same) throw new ConflictException(Why.PutBack);
            TryDelete(bak);
        }

        // For this tool's own state files only.
        public static void SaveState(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = WriteTemp(path, Utf8(text));
            try { if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path); }
            catch { TryDelete(tmp); throw; }
        }
        public static void TryDelete(string p) { try { File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        // Bounded: at most 4 tries, about 0.7 s in total, and only for sharing/lock errors.
        public static void Retry(Action a)
        {
            for (int i = 0; ; i++)
            {
                try { a(); return; }
                catch (IOException e)
                {
                    int code = e.HResult & 0xFFFF;
                    if (i >= 3 || (code != 32 && code != 33 && code != 1175)) throw;
                    Thread.Sleep(100 << i);
                }
            }
        }
    }

    public sealed class ConflictException : Exception { public ConflictException(string m) : base(m) { } }

    // A run must end here: pause, exit, or Claude was opened.
    public sealed class StoppedException : Exception { public StoppedException(string reason) : base(reason) { } }

    public interface IDesktopProbe { bool IsRunning(); }

    // Looks at process names and image paths only (PROCESS_QUERY_LIMITED_INFORMATION).
    // It never reads process memory or command lines, and never signals a process.
    public sealed class DesktopProbe : IDesktopProbe
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);

        public bool IsRunning()
        {
            bool running = false;
            foreach (var p in Process.GetProcessesByName("claude"))
                using (p) if (!IsStandaloneCli(ImagePath(p.Id))) running = true;
            return running;
        }

        // What keeps the tool waiting, for the troubleshooting window.
        public static List<string> Blockers() { var l = new List<string>(); foreach (var p in Process.GetProcessesByName("claude")) using (p) { string f = ImagePath(p.Id); if (!IsStandaloneCli(f)) l.Add(f ?? "?"); } return l.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        // Unknown path counts as Desktop. So does the agent copy that Desktop itself starts.
        public static bool IsStandaloneCli(string path)
        {
            if (path == null) return false;
            string s = path.ToLowerInvariant();
            return s.Contains(@"\.local\bin\") || s.Contains(@"\.local\share\claude\") || s.Contains(@"\node_modules\@anthropic-ai\")
                || s.Contains(@"\extensions\anthropic.claude-code-") || s.Contains(@"\winget\packages\anthropic.claudecode");       // the copy inside a code editor has no sidebar cards
        }

        static string ImagePath(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var b = new StringBuilder(1024); uint n = 1024;
                return QueryFullProcessImageName(h, 0, b, ref n) ? b.ToString() : null;
            }
            finally { CloseHandle(h); }
        }
    }

    // Sandbox: Desktop "runs" while the marker file exists.
    public sealed class MarkerProbe : IDesktopProbe
    {
        readonly string _f;
        public MarkerProbe(string sandbox) { _f = Path.Combine(sandbox, "DESKTOP_RUNNING"); }
        public bool IsRunning() { return File.Exists(_f); }
    }
}
