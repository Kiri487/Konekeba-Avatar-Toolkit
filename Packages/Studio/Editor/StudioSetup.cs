using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Studio.Words;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Studio.Validation
{
    // Puts the tracking and output programs of a handed out package in place, and knows the optional packages.
    // A development project has no archive, so nothing happens there.
    [InitializeOnLoad]
    public static class StudioSetup
    {
        const string Archive = "Programs.zip", Label = "version.txt";
        // The only folders that are ever replaced. The settings lie beside them.
        static readonly string[] Folders = { "StudioFace/bin", "StudioOutput" };

        // Without one of these, a package is not complete.
        static readonly string[] Needed =
        {
            "StudioFace/bin/StudioFace.exe", "StudioFace/bin/libmediapipe.dll", "StudioFace/bin/face_landmarker.task",
            "StudioFace/bin/pose_landmarker_lite.task", "StudioFace/bin/hand_landmarker.task",
            "StudioOutput/KonekebaOutput.exe", "StudioOutput/UnityPlayer.dll", "StudioOutput/KonekebaOutput_Data/globalgamemanagers",
            "StudioOutput/KonekebaOutput_Data/Managed/Assembly-CSharp.dll"
        };

        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "../UserSettings"));
        // What went wrong, in words for the user, or null. Put into the language of the panel when it is shown.
        public static string Problem => problem == null ? null : T(problem);
        static string problem;

        static StudioSetup() => EditorApplication.delayCall += () => Run(false);

        static string ArchivePath
        {
            get
            {
                var package = PackageInfo.FindForAssembly(typeof(StudioSetup).Assembly);
                return package == null ? null : Path.Combine(package.resolvedPath, Archive);
            }
        }

        // Not so in a development project.
        public static bool HasArchive => File.Exists(ArchivePath);

        // Checks again now. True when something was put in place.
        public static bool Run() => Run(true);

        static bool Run(bool asked)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
            problem = null;
            try
            {
                // Works without the archive, which may be gone since the interrupted run.
                bool recovered = Recover(Root);
                var file = ArchivePath;
                if (!File.Exists(file))
                {
                    if (asked) throw new InvalidDataException("No " + Archive);
                    return false;
                }
                // Put in place once per session. Where a virus scanner takes a program away each time, every reload would do it again.
                const string done = "Konekeba.Programs";
                string stamp = File.GetLastWriteTimeUtc(file).Ticks + "/" + new FileInfo(file).Length;
                if (!asked && !recovered && SessionState.GetString(done, "") == stamp) return false;
                bool changed = Install(file, Root, thorough: asked);
                SessionState.SetString(done, stamp);
                if (changed && !Application.isBatchMode) StudioWindow.Open();
                return changed;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                problem = e is InvalidDataException ? "安裝檔不完整，請重新匯入 Konekeba.unitypackage。" :
                    "無法安裝追蹤或輸出程式，詳見 Console。請先按「■ 停止使用」並關閉輸出視窗，再按「重試」。";
                return false;
            }
        }

        // Puts back the old programs that an interrupted or failed run left in the backup. True when there were any.
        public static bool Recover(string root, Action<string, string> move = null)
        {
            string work = Path.Combine(root, "StudioPrograms.tmp"), backup = Path.Combine(root, "StudioPrograms.old");
            if (!Directory.Exists(backup) || File.Exists(Path.Combine(root, "StudioPrograms.txt"))) return false;
            try { Restore(root, work, backup, new List<string>(), move ?? Directory.Move); }
            finally { Discard(work); }
            return true;
        }

        // True when something was put in place. An interrupted or failed run leaves the old programs, or a backup
        // of them that the next run puts back. The mark is only there while the programs in place belong together.
        // A thorough check reads the content of the programs in place, not only their length.
        public static bool Install(string archive, string root, Action<string, string> move = null, bool thorough = false)
        {
            move ??= Directory.Move;
            string mark = Path.Combine(root, "StudioPrograms.txt"), work = Path.Combine(root, "StudioPrograms.tmp"),
                backup = Path.Combine(root, "StudioPrograms.old");
            // First of all, so that a damaged package does not stand in the way.
            Recover(root, move);
            using var zip = ZipFile.OpenRead(archive);
            var label = zip.GetEntry(Label) ?? throw new InvalidDataException("No version");
            string version;
            using (var reader = new StreamReader(label.Open())) version = reader.ReadToEnd().Trim();
            var files = zip.Entries.Where(e => e != label && !e.FullName.EndsWith("/")).ToList();
            foreach (var entry in files)
                if (!Folders.Any(f => entry.FullName.StartsWith(f + "/")) || entry.FullName.Split('/', '\\').Contains(".."))
                    throw new InvalidDataException("Unexpected " + entry.FullName);
            foreach (var name in Needed)
                if (!files.Any(e => e.FullName == name && e.Length > 0)) throw new InvalidDataException("Without " + name);
            // A single file may be gone as well, for example into the quarantine of a virus scanner.
            bool InPlace(ZipArchiveEntry entry)
            {
                var file = new FileInfo(Path.Combine(root, entry.FullName));
                return file.Exists && file.Length == entry.Length;
            }
            if (File.Exists(mark) && File.ReadAllText(mark).Trim() == version &&
                files.All(InPlace) && (!thorough || Digest(root, files.Select(e => e.FullName)) == version))
            {
                Discard(backup);
                return false;
            }
            if (Directory.Exists(work)) Directory.Delete(work, true);
            try
            {
                foreach (var entry in files)
                {
                    var target = Path.Combine(work, "new", entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target);
                }
                if (Digest(Path.Combine(work, "new"), files.Select(e => e.FullName)) != version) throw new InvalidDataException("Damaged");
                // With the mark still there, this backup is only what an earlier run could not delete.
                if (Directory.Exists(backup)) Directory.Delete(backup, true);
                Replace(root, work, backup, mark, version, () => files.All(InPlace), move);
                Discard(backup);
            }
            finally { Discard(work); }
            return true;
        }

        // The version is made from the content, in the same way as in Tools/Package/build.py.
        public static string Digest(string folder, IEnumerable<string> names)
        {
            using var all = new MemoryStream();
            using var sha = SHA256.Create();
            foreach (var name in names.OrderBy(n => n, StringComparer.Ordinal))
            {
                using var file = File.OpenRead(Path.Combine(folder, name));
                foreach (var part in new[] { Encoding.UTF8.GetBytes(name), sha.ComputeHash(file) }) all.Write(part, 0, part.Length);
            }
            return BitConverter.ToString(sha.ComputeHash(all.ToArray()), 0, 8).Replace("-", "").ToLowerInvariant();
        }

        // What is left over is removed on the next run.
        static void Discard(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        // New files may still be open in another program, such as a virus scanner, for a moment.
        // The Editor stands still meanwhile, so all moves of one kind share a second.
        static Action<string, string> Patient(Action<string, string> move)
        {
            int pauses = 10;
            return (from, to) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                while (true)
                    try
                    {
                        move(from, to);
                        return;
                    }
                    catch (Exception e) when (pauses > 0 && !(e is DirectoryNotFoundException) && (e is IOException || e is UnauthorizedAccessException))
                    {
                        pauses--;
                        System.Threading.Thread.Sleep(100);
                    }
            };
        }

        static void Replace(string root, string work, string backup, string mark, string version, Func<bool> complete, Action<string, string> move)
        {
            var added = new List<string>();
            var patient = Patient(move);
            File.Delete(mark);
            try
            {
                foreach (var folder in Folders)
                {
                    var target = Path.Combine(root, folder);
                    bool had = Directory.Exists(target);
                    if (had) patient(target, Path.Combine(backup, folder));
                    patient(Path.Combine(work, "new", folder), target);
                    if (!had) added.Add(folder);
                }
                // A virus scanner may have taken a file away since. The old programs are still there.
                if (!complete()) throw new IOException("A new program is gone again");
                File.WriteAllText(mark, version);
            }
            catch
            {
                // The first error is the one to tell. What cannot be put back now stays in the backup for the next run.
                try
                {
                    File.Delete(mark);
                    Restore(root, work, backup, added, move);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogException(e); }
                throw;
            }
        }

        // Puts every program back that has a backup, and takes away those that were not there before.
        static void Restore(string root, string work, string backup, List<string> added, Action<string, string> move)
        {
            var patient = Patient(move);
            Exception problem = null;
            foreach (var folder in Folders)
            {
                string target = Path.Combine(root, folder), old = Path.Combine(backup, folder);
                bool kept = Directory.Exists(old);
                if (!kept && !added.Contains(folder)) continue;
                try
                {
                    if (Directory.Exists(target)) patient(target, Path.Combine(work, "undone-" + Guid.NewGuid().ToString("N"), folder));
                    if (kept) patient(old, target);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { problem = e; }
            }
            if (problem != null) throw new IOException("The programs from before are kept in " + backup, problem);
            Discard(backup);
        }

        // Not handed out with the package. The user gets them from their authors.
        public sealed class Extra
        {
            public string Name, Id, Use, Page;
            internal Func<bool> Elsewhere;
            public bool Installed => PackageInfo.FindForAssetPath("Packages/" + Id) != null;
            // Unity would stop at two copies.
            public bool Foreign => !Installed && Elsewhere();
        }

        public static readonly Extra[] Extras =
        {
            new Extra
            {
                Name = "lilToon", Id = "jp.lilxyzw.liltoon", Use = "角色顯示為粉紅色時請安裝。",
                Page = "https://github.com/lilxyzw/lilToon/releases",
                Elsewhere = () => Shader.Find("lilToon") != null
            },
            new Extra
            {
                Name = "UniVRM", Id = "com.vrmc.univrm", Use = "使用 VRM 0.x 時才需要。",
                Page = "https://github.com/vrm-c/UniVRM/releases",
                Elsewhere = () => AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "VRM")
            }
        };
    }
}
