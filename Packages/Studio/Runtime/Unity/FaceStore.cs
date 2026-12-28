using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Studio.Validation
{
    // A model ID is independent of renderer indices. No model paths are stored.
    public sealed partial class FaceStore
    {
        [Serializable]
        sealed class Record
        {
            public int version;
            public string identity;
            public FaceProfile profile;
            public FaceCalibration calibration;
        }

        readonly string root;
        public FaceStore(string root) => this.root = root;
        public static string Local => Path.GetFullPath(Path.Combine(Application.dataPath, "../UserSettings/StudioFace"));
        public static string Fingerprint(byte[] data)
        {
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "");
        }

        string FileFor(string id) => Path.Combine(root, Fingerprint(Encoding.UTF8.GetBytes(id)) + ".json");

        sealed class NewerVersionException : NotSupportedException { }

        // Files that another program held while they were read. What is in use then came from the older
        // backup, or from the defaults, and must not replace them until they were read.
        readonly HashSet<string> held = new HashSet<string>();

        static bool Held(Exception e) => e is UnauthorizedAccessException ||
            e is IOException && !(e is FileNotFoundException || e is DirectoryNotFoundException);

        // Both formats use their own reader for normal loads and pre-commit validation.
        T ReadWithBackup<T>(string file, string id, Func<string, string, T> read, out bool restored)
        {
            restored = false;
            held.Remove(file);
            for (int attempt = 0; ; attempt++)
            {
                try { return read(file, id); }
                catch (NewerVersionException) { throw; }
                // Virus scanners and backup programs let go again soon.
                catch (Exception e) when (Held(e) && attempt < 4) { Thread.Sleep(30); }
                catch (Exception e)
                {
                    if (Held(e)) held.Add(file);
                    restored = true;
                    return read(file + ".bak", id);
                }
            }
        }

        void WriteValidated<T>(string file, string id, string json, Func<string, string, T> read)
        {
            string temp = file + ".tmp";
            try
            {
                if (held.Contains(file)) throw new IOException("The file was in use when it was read.");
                Directory.CreateDirectory(root);
                // On the disk before it takes the place of the last one, or a power cut could leave an empty file.
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var bytes = Encoding.UTF8.GetBytes(json);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                read(temp, id);
                if (!File.Exists(file))
                {
                    File.Move(temp, file);
                    return;
                }

                // Never rotate a corrupt primary over the last usable backup.
                string suffix = ".bak";
                try { read(file, id); }
                // Only format errors permit replacement. A locked file may still be valid.
                catch (InvalidDataException) { suffix = ".bad"; }
                catch (ArgumentException) { suffix = ".bad"; }
                File.Replace(temp, file, file + suffix);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Settings not saved: " + e.GetType().Name + ": " + e.Message);
                throw;
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Serializable]
        sealed class SpaceRecord
        {
            public int version;
            public string identity, payload, checksum;
        }

        SpatialProfile ReadSpace(string file, string id)
        {
            if (new FileInfo(file).Length > 32768) throw new InvalidDataException();
            var data = JsonUtility.FromJson<SpaceRecord>(File.ReadAllText(file));
            if (data == null) throw new InvalidDataException();
            if (data.version > 1) throw new NewerVersionException();
            if (data.version != 1 || data.identity != id || string.IsNullOrEmpty(data.payload) ||
                data.checksum != Fingerprint(Encoding.UTF8.GetBytes(data.payload))) throw new InvalidDataException();
            var profile = JsonUtility.FromJson<SpatialProfile>(data.payload);
            if (profile?.Valid() != true) throw new InvalidDataException();
            return profile;
        }

        internal SpatialProfile LoadSpace(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            try { return ReadWithBackup(FileFor("space-" + id), id, ReadSpace, out _); }
            catch (Exception) { return null; }
        }

        internal bool SaveSpace(string id, SpatialProfile profile)
        {
            if (string.IsNullOrEmpty(id) || !profile.Valid()) return false;
            try
            {
                string payload = JsonUtility.ToJson(profile);
                var data = new SpaceRecord { version = 1, identity = id, payload = payload,
                    checksum = Fingerprint(Encoding.UTF8.GetBytes(payload)) };
                WriteValidated(FileFor("space-" + id), id, JsonUtility.ToJson(data), ReadSpace);
                return true;
            }
            catch (Exception) { return false; }
        }

        static int Version(string id) => id.StartsWith("avatar-") ? 8 : 6;

        // V1 ended with three angles immediately after the native coefficients.
        static void Upgrade<T>(T[] source, T[] destination)
        {
            const int native = 52;
            if (source == null || source.Length != native + 3) throw new InvalidDataException();
            Array.Copy(source, destination, native);
            Array.Copy(source, native, destination, FaceMotion.Angles, 3);
        }

        Record Parse(string file, string id)
        {
            if (new FileInfo(file).Length > 512 * 1024) throw new InvalidDataException("Oversize settings");
            var record = JsonUtility.FromJson<Record>(File.ReadAllText(file));
            if (record != null && record.version > Version(id)) throw new NewerVersionException();
            if (record == null || record.version < 1 || record.identity != id)
                throw new InvalidDataException("Invalid settings");
            if (record.version == 1)
            {
                if (id.StartsWith("avatar-"))
                {
                    var defaults = new FaceProfile();
                    Upgrade(record.profile?.rules, defaults.rules);
                    record.profile.rules = defaults.rules;
                }
                else
                {
                    var upgraded = new FaceCalibration();
                    Upgrade(record.calibration?.neutral, upgraded.neutral);
                    Upgrade(record.calibration.peak, upgraded.peak);
                    record.calibration = upgraded;
                }
            }
            // Added without a version change so that older builds can still read the file.
            if (record.profile != null && (record.profile.surface == null || record.profile.surface.cheekSpread == 0))
                record.profile.surface = new SurfaceAdjust();
            if (record.version < 8 && record.profile != null)
                record.profile.rebound = new EyeReboundSettings();
            if (record.version < 7 && record.profile != null)
                record.profile.fingers = new HandSettings();
            if (record.version < 6 && record.profile != null)
                record.profile.arms = new ArmSettings();
            if (record.version < 5 && record.profile != null)
            {
                record.profile.neckShare = .23f;
                record.profile.gazeEnabled = true;
                record.profile.gazeSmooth = record.profile.smooth;
            }
            if (record.version == 2 && record.calibration != null)
                record.calibration.restNoise = new float[FaceMotion.Size];
            if (record.version < 4 && record.calibration != null)
            {
                record.calibration.both = new PuffSignature();
                record.calibration.left = new PuffSignature();
                record.calibration.right = new PuffSignature();
            }
            if (record.version < 5 && record.calibration != null)
                record.calibration.cheeks = new CheekBaseline();
            if (!(id.StartsWith("avatar-") ? record.profile?.Valid() == true : record.calibration?.Valid() == true))
                throw new InvalidDataException("Invalid settings");
            return record;
        }

        public string Load(string id, FaceMotion motion)
        {
            var file = FileFor(id);
            if (!File.Exists(file) && !File.Exists(file + ".bak")) return Missing;
            try
            {
                var data = ReadWithBackup(file, id, Parse, out bool restored);
                if (id.StartsWith("avatar-")) motion.Profile = data.profile;
                else motion.Calibration = data.calibration;
                motion.Reset();
                return restored ? Recovered : Loaded;
            }
            catch (NewerVersionException) { return "Newer version - kept current"; }
            catch (Exception) { return "Read failed - kept current"; }
        }

        public const string Saved = "Saved locally";
        internal const string Missing = "No saved settings", Loaded = "Loaded", Recovered = "Recovered backup";
        internal static bool Found(string result) => result == Loaded || result == Recovered;

        public bool HasPrevious(string id) => File.Exists(FileFor(id) + ".bak");

        public string RestorePerformer(string id, FaceMotion motion)
        {
            if (id.StartsWith("avatar-")) return "Performer required";
            var backup = FileFor(id) + ".bak";
            if (!File.Exists(backup)) return "No previous calibration";
            try
            {
                var result = CommitPerformer(id, motion, Parse(backup, id).calibration);
                return result == Saved ? "Previous calibration restored" : result;
            }
            catch (Exception) { return "Restore failed - kept current"; }
        }

        // Publish to live tracking only after the validated file replacement succeeds.
        public string CommitPerformer(string id, FaceMotion motion, FaceCalibration next, bool gazeOnly = false)
        {
            if (id.StartsWith("avatar-") || next?.Valid() != true) return "Invalid calibration";
            var result = Save(id, null, next);
            if (result == Saved)
            {
                motion.Calibration = next;
                if (!gazeOnly) motion.Reset();
            }
            return result;
        }

        public string Save(string id, FaceMotion motion) => Save(id, motion.Profile, motion.Calibration);

        string Save(string id, FaceProfile profile, FaceCalibration calibration)
        {
            try
            {
                var record = new Record { version = Version(id), identity = id };
                if (id.StartsWith("avatar-")) record.profile = profile;
                else record.calibration = calibration;
                WriteValidated(FileFor(id), id, JsonUtility.ToJson(record), Parse);
                return Saved;
            }
            catch (NewerVersionException) { return "Newer version - save refused"; }
            catch (Exception) { return "Save failed - check settings"; }
        }
    }
}
