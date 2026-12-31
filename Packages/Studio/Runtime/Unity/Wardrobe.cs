using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;
using static Studio.Words;

namespace Studio.Validation
{
    [Serializable]
    public sealed class PartState
    {
        public string key = "";
        public bool shown;
    }

    public enum MotionPart { Hair, Ears, Tail, Skirt, Other }

    [Serializable]
    public struct Sway
    {
        public float amount, speed, damping, gravity, angle;
        public static Sway Default => new Sway { amount = 1, speed = 1, damping = 1, angle = 1 };
        internal bool Valid() => amount >= 0 && amount <= 2 && speed >= .25f && speed <= 2 &&
            damping >= .25f && damping <= 2 && gravity >= -1 && gravity <= 1 && angle >= 0 && angle <= 2;
    }

    [Serializable]
    public sealed class OutfitPhysics
    {
        // A missing field in older outfits keeps automatic inference enabled.
        public bool off, hands, collisionsOff, automaticOff;
        public Sway[] parts;
        public static OutfitPhysics Defaults(bool off = false, bool hands = false) => new OutfitPhysics
        {
            off = off, hands = hands, parts = Enumerable.Repeat(Sway.Default, (int)MotionPart.Other + 1).ToArray()
        };

        internal bool Valid() => parts?.Length == (int)MotionPart.Other + 1 && parts.All(p => p.Valid());
        internal OutfitPhysics Copy() => new OutfitPhysics
        {
            off = off, hands = hands, collisionsOff = collisionsOff, automaticOff = automaticOff,
            parts = (Sway[])parts.Clone()
        };
    }

    // An outfit points at a whole model. The model itself is never changed or copied.
    [Serializable]
    public sealed class Outfit
    {
        public string id = "", name = "";
        // Exactly one is set: a Prefab asset or a VRM file.
        public string guid = "", path = "";
        // Settings identity of the last successful load. A re-exported VRM gets a new one.
        public string identity = "";
        // Objects shown or hidden differently from the model itself. Older files have none.
        public List<PartState> parts = new List<PartState>();
        // Clothes put on top of the model. Older files have none.
        public List<Garment> garments = new List<Garment>();
        // Body shapes set differently from the model itself. Older files have none.
        public List<ShapeState> shapes = new List<ShapeState>();
        // Materials that belong to these clothes. Older files have none.
        public List<MaterialChange> materials = new List<MaterialChange>();
        // Materials of the character, such as hair, that look different in this outfit only. Older files have none.
        public List<string> ownMaterials = new List<string>();
        public OutfitPhysics physics;
        // How the face looks in this outfit only, instead of the face of the character. Older files have none.
        public bool ownFace;
        public List<ShapeState> face = new List<ShapeState>();

        internal IEnumerable<string> Off => garments.Where(g => g.off).Select(g => g.Key);

        internal bool SameModel(Outfit other) => SameBase(other) && Same(garments, other.garments);

        // Props are everywhere, so they say nothing about an outfit.
        internal bool SameClothes(Outfit other) => SameBase(other) &&
            Same(garments.Where(g => g.kind != GarmentKind.Prop), other.garments.Where(g => g.kind != GarmentKind.Prop));

        static bool Same(IEnumerable<Garment> a, IEnumerable<Garment> b) => new HashSet<(string, string, string)>(a.Select(g => (g.guid, g.Key, g.at ?? "")))
            .SetEquals(b.Select(g => (g.guid, g.Key, g.at ?? "")));

        // The same model, whatever clothes were added to it.
        internal bool SameBase(Outfit other) => guid == other.guid && string.Equals(path, other.path, StringComparison.OrdinalIgnoreCase);

        internal bool Valid() => Wardrobe.ValidId(id) && Wardrobe.ValidName(name) && identity != null &&
            (physics == null || physics.Valid()) && garments != null && garments.All(g => g?.Valid() == true) && Wardrobe.ValidKeys(garments.Select(g => g.Key)) &&
            Wardrobe.ValidShapes(shapes) && Wardrobe.ValidShapes(face) && MaterialChange.Valid(materials) &&
            ownMaterials != null && Wardrobe.ValidKeys(ownMaterials) &&
            parts != null && Wardrobe.ValidKeys(parts.Select(p => p?.key)) &&
            guid != null && path != null && (guid.Length > 0 ? path.Length == 0 && Wardrobe.ValidId(guid) :
                path.Length <= 1024 && path.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(path));
    }

    [Serializable]
    public sealed class Character
    {
        public string id = "", name = "";
        // The last outfit that loaded successfully.
        public string outfit = "";
        public List<Outfit> outfits = new List<Outfit>();
        // How the face looks at rest, by shape name. Shared by all outfits without their own. Older files have none.
        public List<ShapeState> face = new List<ShapeState>();
        // Materials such as hair and eyes, shared by all outfits. Older files have none.
        public List<MaterialChange> materials = new List<MaterialChange>();
        // Materials that were moved to the character, or away from it.
        public List<PartState> places = new List<PartState>();
        // Faces to switch on by hand. Older files have none.
        public List<Expression> expressions = new List<Expression>();
        // Older files have none and start with the usual values.
        public Breathing breathing = new Breathing();
        public Stance stance;
        // A movement of a file that is made instead of the stance, or none.
        public string motion = "";
        // Keeps the eyes open while the performer is away.
        public bool noDoze;
        // Whether those of a VRM file were added once.
        public bool presets;
        public Outfit Current => outfits.Find(x => x.id == outfit);
    }

    [Serializable]
    public sealed class Wardrobe
    {
        public const int MaxName = 40;
        internal const int MaxKey = 2048, MaxShape = 1000;
        // Versions before 2 knew each asset only once in an outfit, and would take such a list for a damaged one.
        internal const int Newest = 2;
        public int version = 1;
        // The active character, or empty when a model outside the wardrobe was shown last.
        public string character = "";
        public List<Character> characters = new List<Character>();

        internal static bool ValidId(string id) => Guid.TryParseExact(id, "N", out _);
        internal static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && name.Length <= MaxName;

        internal static bool ValidKeys(IEnumerable<string> keys)
        {
            var seen = new HashSet<string>();
            return keys.All(k => !string.IsNullOrEmpty(k) && k.Length <= MaxKey && seen.Add(k));
        }

        internal static bool ValidShapes(List<ShapeState> shapes) => shapes != null && ValidKeys(shapes.Select(s => s?.key)) &&
            shapes.All(s => s.value >= 0 && s.value <= MaxShape);

        internal bool Valid()
        {
            if (version < 1 || version > Newest || character == null || characters == null) return false;
            var ids = new HashSet<string>();
            foreach (var c in characters)
                if (c?.outfits == null || !ValidId(c.id) || !ids.Add(c.id) || !ValidName(c.name) || c.Current == null ||
                    !ValidShapes(c.face) || !MaterialChange.Valid(c.materials) ||
                    c.breathing?.Valid() != true || !Enum.IsDefined(typeof(Stance), c.stance) || c.motion == null || c.places == null || !ValidKeys(c.places.Select(p => p?.key)) ||
                    c.outfits.Any(o => o?.Valid() != true || !ids.Add(o.id)) ||
                    c.expressions == null || c.expressions.Any(e => e?.Valid() != true || !ids.Add(e.id))) return false;
            return character == "" || characters.Exists(c => c.id == character);
        }

        // A slash would open a submenu in the drop-down lists, which also need distinct names.
        internal static string NewName(string wanted, IEnumerable<string> taken)
        {
            var name = (wanted ?? "").Replace('/', '／').Trim();
            if (name.Length == 0) name = T("未命名");
            if (name.Length > MaxName) name = name.Substring(0, MaxName).Trim();
            var used = new HashSet<string>(taken);
            if (!used.Contains(name)) return name;
            for (int i = 2; ; i++)
            {
                var suffix = " " + i;
                var next = name.Substring(0, Math.Min(name.Length, MaxName - suffix.Length)) + suffix;
                if (!used.Contains(next)) return next;
            }
        }
    }

    public sealed partial class FaceStore
    {
        const string WardrobeId = "wardrobe";
        // Only keeps out files that are no wardrobe. Props are kept in every outfit, so a real one can go far beyond 1 MB.
        const long MaxWardrobe = 16 * 1024 * 1024;

        static Wardrobe ReadWardrobe(string file, string id)
        {
            if (new FileInfo(file).Length > MaxWardrobe) throw new InvalidDataException();
            var data = JsonUtility.FromJson<Wardrobe>(File.ReadAllText(file));
            if (data?.version > Wardrobe.Newest) throw new NewerVersionException();
            // A damaged key or recording must not discard the wardrobe. Neither must a damaged breath or stance.
            foreach (var expression in data?.characters?.Where(c => c?.expressions != null).SelectMany(c => c.expressions) ?? new Expression[0])
            {
                if (expression == null) continue;
                if (!expression.key.Valid()) expression.key = default;
                if (expression.sample?.Valid() != true) expression.sample = new FaceSample();
            }
            foreach (var character in data?.characters ?? new List<Character>())
            {
                if (character == null) continue;
                if (character.breathing?.Valid() != true) character.breathing = new Breathing();
                if (!Enum.IsDefined(typeof(Stance), character.stance)) character.stance = Stance.Flat;
                character.motion ??= "";
                if (character.outfits != null)
                    foreach (var outfit in character.outfits)
                    {
                        if (outfit?.physics != null && !outfit.physics.Valid()) outfit.physics = null;
                        foreach (var garment in outfit?.garments?.Where(g => g != null && !Enum.IsDefined(typeof(GarmentKind), g.kind)) ?? new Garment[0]) garment.kind = GarmentKind.Unset;
                        foreach (var garment in outfit?.garments ?? new List<Garment>())
                        {
                            if (garment?.ValidPlace() == false) garment.PlaceLike(new Garment { at = Garment.ValidPlace(garment.at) ? garment.at : "" });
                            // A prop never follows the skeleton. Without a place it would keep every outfit from loading.
                            if (garment?.Placed == false && AvatarPreview.IsProp(garment)) garment.at = Garment.Beside;
                        }
                    }
            }
            if (data?.Valid() != true) throw new InvalidDataException();
            return data;
        }

        // Not writable means the file exists but must be left alone, for example a newer version.
        public Wardrobe LoadWardrobe(out bool writable)
        {
            writable = true;
            var file = FileFor(WardrobeId);
            if (!File.Exists(file) && !File.Exists(file + ".bak")) return new Wardrobe();
            try
            {
                var data = ReadWithBackup(file, WardrobeId, ReadWardrobe, out _);
                writable = !held.Contains(file);
                return data;
            }
            catch (Exception) { }
            writable = Damaged(file, WardrobeId, ReadWardrobe);
            return new Wardrobe();
        }

        // Start over only when the file is really damaged. A locked one may still be valid.
        bool Damaged<T>(string file, string id, Func<string, string, T> read)
        {
            if (held.Contains(file)) return false;
            try { read(file, id); }
            catch (InvalidDataException) { return true; }
            catch (ArgumentException) { return true; }
            catch (FileNotFoundException) { return true; }
            catch (Exception) { return false; }
            return true;
        }

        public bool SaveWardrobe(Wardrobe data)
        {
            if (data?.Valid() != true) return false;
            data.version = data.characters.Exists(c => c.outfits.Exists(o => o.garments.Exists(g => !string.IsNullOrEmpty(g.id)))) ? 2 : 1;
            try
            {
                WriteValidated(FileFor(WardrobeId), WardrobeId, JsonUtility.ToJson(data), ReadWardrobe);
                return true;
            }
            catch (Exception) { return false; }
        }

        // For what was removed on purpose. The backup must not bring it back.
        internal bool SaveWardrobeForGood(Wardrobe data)
        {
            string file = FileFor(WardrobeId);
            // Asked before anything changes. The first save leaves the backup alone when the main file was damaged.
            if (!Free(file + ".bak") || !Free(file + ".bad") || !SaveWardrobe(data)) return false;
            // The second time, the backup becomes a copy of the new list.
            if (!SaveWardrobe(data)) Delete(file + ".bak");
            Delete(file + ".bad");
            return true;
        }

        // Whether nothing keeps the file from being replaced or deleted.
        static bool Free(string file)
        {
            for (int attempt = 0; File.Exists(file); attempt++)
            {
                try
                {
                    using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return true;
                }
                catch (Exception)
                {
                    if (attempt >= 4) return false;
                    Thread.Sleep(30);
                }
            }
            return true;
        }

        static void Delete(string file)
        {
            try { File.Delete(file); }
            catch (Exception) { }
        }

        // Each outfit has a picture of all of it and one of the face.
        internal static string FaceOf(Outfit outfit) => outfit.id + "-face";

        // Older versions kept one face per character, taken in what was worn last.
        internal void KeepOldFaces(Wardrobe data)
        {
            foreach (var character in data.characters)
            {
                var face = LoadPicture(character.id);
                if (face == null) continue;
                if (LoadPicture(FaceOf(character.Current)) == null) SavePicture(FaceOf(character.Current), face);
                DeletePicture(character.id);
            }
        }

        string PictureFor(string outfit) => Path.Combine(root, "outfit-" + outfit + ".png");

        // Pictures can always be taken again, so a failed write is not an error.
        internal void SavePicture(string outfit, byte[] png)
        {
            try
            {
                Directory.CreateDirectory(root);
                File.WriteAllBytes(PictureFor(outfit), png);
            }
            catch (Exception) { }
        }

        internal bool HasPicture(string outfit) => File.Exists(PictureFor(outfit));

        public byte[] LoadPicture(string outfit)
        {
            try { return File.ReadAllBytes(PictureFor(outfit)); }
            catch (Exception) { return null; }
        }

        internal void DeletePicture(string outfit) => Delete(PictureFor(outfit));

        // What only this character used. The settings of its models stay, as others may wear them.
        internal void DeleteCharacter(string id)
        {
            foreach (string name in new[] { "avatar-character-" + id, ModelVoiceId("character-" + id) })
                foreach (string suffix in new[] { "", ".bak", ".bad" }) Delete(FileFor(name) + suffix);
        }

        // A re-exported VRM is the same outfit under a new identity. Existing settings are never replaced.
        internal void CopyModel(string from, string to)
        {
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || from == to) return;
            var motion = new FaceMotion();
            if (Load("avatar-" + to, motion) == Missing && Found(Load("avatar-" + from, motion))) Save("avatar-" + to, motion);
            if (LoadShots(to) == null) SaveShots(to, LoadShots(from));
        }
    }
}
