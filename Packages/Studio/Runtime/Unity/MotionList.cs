using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // A movement the user brought along. All characters share it. The movement itself has a file of its own.
    [Serializable]
    public sealed class MotionEntry
    {
        public string id = "", name = "";
        public bool breath, loop;
        public Hotkey key;

        internal bool Valid() => Wardrobe.ValidId(id) && Wardrobe.ValidName(name) && key.Valid();
    }

    [Serializable]
    sealed class MotionList
    {
        public int version = 1;
        public List<MotionEntry> entries = new List<MotionEntry>();
        // Stances of the program in which the character does not breathe.
        public List<Stance> still = new List<Stance>();

        internal bool Valid() => version == 1 && entries != null && still != null &&
            entries.All(e => e?.Valid() == true) && entries.Select(e => e.id).Distinct().Count() == entries.Count;
    }

    public sealed partial class FaceStore
    {
        const string MotionsId = "motions";

        static MotionList ReadMotions(string file, string id)
        {
            if (new FileInfo(file).Length > 1024 * 1024) throw new InvalidDataException();
            var data = JsonUtility.FromJson<MotionList>(File.ReadAllText(file));
            if (data?.version > 1) throw new NewerVersionException();
            // A damaged key must not discard the list.
            foreach (var entry in data?.entries ?? new List<MotionEntry>())
                if (entry != null && !entry.key.Valid()) entry.key = default;
            if (data?.Valid() != true) throw new InvalidDataException();
            return data;
        }

        // Not writable means that something is there which this version cannot read.
        internal MotionList LoadMotions(out bool writable)
        {
            writable = true;
            var file = FileFor(MotionsId);
            if (!File.Exists(file) && !File.Exists(file + ".bak")) return new MotionList();
            try
            {
                var data = ReadWithBackup(file, MotionsId, ReadMotions, out _);
                writable = !held.Contains(file);
                return data;
            }
            catch (Exception) { }
            writable = Damaged(file, MotionsId, ReadMotions);
            return new MotionList();
        }

        // The stances without breathing, only to look at.
        public IReadOnlyList<Stance> LoadStill() => LoadMotions(out _).still;

        internal bool SaveMotions(MotionList data)
        {
            if (!data.Valid()) return false;
            try
            {
                WriteValidated(FileFor(MotionsId), MotionsId, JsonUtility.ToJson(data), ReadMotions);
                return true;
            }
            catch (Exception) { return false; }
        }

        string ClipFile(string id) => Path.Combine(root, "motions", id + ".motion");

        internal MotionClip LoadClip(string id)
        {
            try { return MotionClip.Read(ClipFile(id)); }
            catch (Exception) { return null; }
        }

        internal bool SaveClip(string id, MotionClip clip)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ClipFile(id)));
                File.WriteAllBytes(ClipFile(id), clip.Write());
                return true;
            }
            catch (Exception) { return false; }
        }

        internal void DeleteClip(string id)
        {
            try { File.Delete(ClipFile(id)); }
            catch (Exception) { }
        }
    }

    // Movements of files, and which one the character makes now.
    public partial class AvatarPreview
    {
        // One that stays only for a moment would not be seen at all.
        const float Shortest = .8f;
        MotionList motions = new MotionList();
        bool motionsWritable;
        readonly Dictionary<string, MotionClip> clips = new Dictionary<string, MotionClip>();
        // Made once. Afterwards the character goes back to what it did before.
        MotionEntry playing;
        MotionEntry shownMotion;
        Character motionCharacter;
        MotionBody motionBody;
        float motionTime;
        int motionRun;

        public IReadOnlyList<MotionEntry> Motions => motions.entries;
        // Changes with the list and the names.
        public int MotionsVersion { get; private set; }
        public bool MotionsNotSaved { get; private set; }

        // The one the character makes now, instead of its stance.
        public MotionEntry Moving => playing ?? Lasting;
        MotionEntry Lasting => worn.Character == null || worn.Character.motion.Length == 0 ? null :
            motions.entries.Find(e => e.id == worn.Character.motion && e.loop);

        void RestoreMotions()
        {
            clips.Clear();
            playing = null;
            motions = store.LoadMotions(out motionsWritable);
            MotionsNotSaved = !motionsWritable;
            MotionsVersion++;
        }

        void SaveMotions() => MotionsNotSaved = !motionsWritable || !store.SaveMotions(motions);

        MotionClip ClipOf(MotionEntry entry)
        {
            if (!clips.TryGetValue(entry.id, out var clip)) clips[entry.id] = clip = store.LoadClip(entry.id);
            return clip;
        }

        public MotionEntry AddMotion(string name, MotionClip clip)
        {
            if (store == null || !motionsWritable) return null;
            var entry = new MotionEntry { id = Guid.NewGuid().ToString("N"), name = Wardrobe.NewName(name, motions.entries.Select(e => e.name)) };
            if (!store.SaveClip(entry.id, clip)) return null;
            clips[entry.id] = clip;
            motions.entries.Add(entry);
            SaveMotions();
            MotionsVersion++;
            ApplyHotkeys();
            return entry;
        }

        public void Rename(MotionEntry entry, string name)
        {
            if (!motions.entries.Contains(entry) || string.IsNullOrWhiteSpace(name)) return;
            entry.name = Wardrobe.NewName(name, motions.entries.Where(e => e != entry).Select(e => e.name));
            SaveMotions();
            MotionsVersion++;
        }

        public void Remove(MotionEntry entry)
        {
            if (!motionsWritable || !motions.entries.Remove(entry)) return;
            if (playing == entry) playing = null;
            Forget(entry);
            clips.Remove(entry.id);
            SaveMotions();
            // The file goes only when the list no longer needs it.
            if (!MotionsNotSaved) store.DeleteClip(entry.id);
            MotionsVersion++;
            ApplyHotkeys();
        }

        // Characters that made it all the time take their stance again.
        void Forget(MotionEntry entry)
        {
            foreach (var character in wardrobe.characters.Where(c => c.motion == entry.id))
            {
                character.motion = "";
                SaveLater();
            }
        }

        // Again and again, until something else is chosen, or once.
        public void SetLoop(MotionEntry entry, bool loop)
        {
            if (!motions.entries.Contains(entry) || entry.loop == loop) return;
            entry.loop = loop;
            if (!loop) Forget(entry);
            else if (playing == entry && worn.Character != null)
            {
                playing = null;
                worn.Character.motion = entry.id;
                SaveLater();
            }
            SaveMotions();
        }

        public bool Breathes(HotkeySlot slot) => slot.Motion?.breath ?? !motions.still.Contains(slot.Stance ?? Stance.Flat);

        public void SetBreathes(HotkeySlot slot, bool on)
        {
            if (Breathes(slot) == on) return;
            if (slot.Motion != null) slot.Motion.breath = on;
            else if (on) motions.still.Remove(slot.Stance ?? Stance.Flat);
            else motions.still.Add(slot.Stance ?? Stance.Flat);
            SaveMotions();
        }

        // Returns whether it could be read.
        public bool Play(MotionEntry entry)
        {
            if (reload || worn.Character == null || !motions.entries.Contains(entry)) return false;
            if (ClipOf(entry) == null) return false;
            playing = null;
            if (entry.loop)
            {
                if (worn.Character.motion == entry.id) return true;
                worn.Character.motion = entry.id;
                SaveLater();
            }
            else
            {
                playing = entry;
                // From the beginning, also when it is being made already.
                shownMotion = null;
            }
            return true;
        }

        // The pose of this moment, or none while the character is in one of its stances.
        StancePose TickMotion(float dt)
        {
            if (motionCharacter != worn.Character) playing = null;
            motionCharacter = worn.Character;
            var entry = Moving;
            var clip = entry == null ? null : ClipOf(entry);
            if (clip == null || !TrackingFace.Rig.Legs.Usable) { playing = shownMotion = null; return null; }
            motionBody ??= new MotionBody(model, TrackingFace.Rig.Legs, Hands);
            motionBody.Prepare(clip);
            if (entry != shownMotion)
            {
                shownMotion = entry;
                motionTime = 0;
                motionRun++;
            }
            // Whoever measures the body needs it to keep still.
            else if (!Measuring) motionTime += dt;
            if (entry == playing && motionTime >= Mathf.Max(clip.Length, Shortest))
            {
                playing = null;
                return TickMotion(0);
            }
            if (clip.Length > 0 && motionTime >= clip.Length && entry != playing)
            {
                motionTime %= clip.Length;
                if (!motionBody.Seamless) motionRun++;
            }
            motionBody.Sample(motionTime);
            return motionBody.Pose;
        }

        void ReleaseMotion()
        {
            motionBody?.Dispose();
            motionBody = null;
            shownMotion = null;
        }
    }
}
