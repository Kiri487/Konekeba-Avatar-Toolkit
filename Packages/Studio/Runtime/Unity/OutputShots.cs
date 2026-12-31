using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // A framing added to the usual three. Its name and key are shared by all models.
    [Serializable]
    public sealed class ShotSlot
    {
        // Never used again after it is removed, so that no model shows an old framing under a new name.
        public int id;
        public string name = "";
        public Hotkey key;
        // Where it was added. Models without their own framing start from it.
        public OutputView view = OutputView.Default;
    }

    // Framings for OBS, kept per model. The first is always the whole body until it is changed.
    public partial class AvatarPreview
    {
        // The usual ones have the numbers 1 to 3. Added ones follow.
        public const int ShotCount = 3, MaxMoreShots = 5, MaxShotName = 20;
        // Only what was saved, by number.
        Dictionary<int, OutputView> shots;
        string shotModel;
        bool pushView;

        // Zero before any was chosen.
        public int OutputShot => daily.shot;
        public bool ShotChanged => shots != null && daily.shot > 0 && !outputView.Equals(Shot(daily.shot));
        public bool CanSaveShot => ShotChanged && !string.IsNullOrEmpty(model?.Identity);

        OutputView Shot(int index)
        {
            if (shots.TryGetValue(index, out var saved)) return saved;
            return MoreShot(index)?.view ?? DefaultShot(index);
        }

        public static IReadOnlyList<ShotSlot> MoreShots(DailySettings daily) => daily.moreShots ?? Array.Empty<ShotSlot>();
        ShotSlot MoreShot(int index) => MoreShots(daily).FirstOrDefault(s => s.id == index);
        bool HasShot(int index) => index >= 1 && index <= ShotCount || MoreShot(index) != null;

        // Empty for one of the usual three that still has its usual name.
        public static string ShotName(DailySettings daily, int index) => index >= 1 && index <= ShotCount ?
            daily.shotNames?.Length == ShotCount ? daily.shotNames[index - 1] ?? "" : "" :
            MoreShots(daily).FirstOrDefault(s => s.id == index)?.name ?? "";

        static string ShotText(string name)
        {
            name = (name ?? "").Trim();
            return name.Length > MaxShotName ? name.Substring(0, MaxShotName).Trim() : name;
        }

        // Starts with what the output shows now.
        public bool AddShot(string name)
        {
            name = ShotText(name);
            if (store == null || shots == null || name.Length == 0 || MoreShots(daily).Count >= MaxMoreShots) return false;
            int id = daily.lastShot = Math.Max(daily.lastShot, ShotCount) + 1;
            daily.moreShots = MoreShots(daily).Append(new ShotSlot { id = id, name = name, view = outputView.Valid() ? outputView : OutputView.Default }).ToArray();
            daily.shot = id;
            PreferencesNotSaved = !store.SaveDaily(daily);
            return true;
        }

        // Without a name, the usual three get back their own.
        public bool RenameShot(int index, string name)
        {
            name = ShotText(name);
            if (store == null || !HasShot(index)) return false;
            if (MoreShot(index) is ShotSlot slot)
            {
                if (name.Length == 0) return false;
                slot.name = name;
            }
            else
            {
                daily.shotNames = Enumerable.Range(1, ShotCount).Select(i => i == index ? name : ShotName(daily, i)).ToArray();
            }
            PreferencesNotSaved = !store.SaveDaily(daily);
            return true;
        }

        public bool RemoveShot(int index)
        {
            if (store == null || MoreShot(index) == null) return false;
            daily.moreShots = MoreShots(daily).Where(s => s.id != index).ToArray();
            // The picture stays until another one is chosen.
            if (daily.shot == index) daily.shot = 0;
            SaveHotkeys();
            return true;
        }

        OutputView DefaultShot(int index)
        {
            var view = OutputView.Default;
            if (index == 1) return view;
            var full = new PreviewLayout(AvatarOutput.Width, AvatarOutput.Height, BodySize).HalfHeight;
            var face = Quaternion.Inverse(Quaternion.LookRotation(-front)) * (eyes - bounds.center);
            float height = bounds.size.y, crown = Mathf.Max(bounds.extents.y - face.y, height * .04f);
            // Half body starts just above the head. The close-up is sized from the eyes to the crown.
            float shown = index == 2 ? height * .56f : Mathf.Clamp(crown * 3.4f, height * .2f, height * .45f);
            float middle = index == 2 ? bounds.extents.y * 1.04f - shown / 2 : face.y + crown * 1.15f - shown / 2;
            view.zoom = Mathf.Clamp(shown / (2 * full), .1f, 4);
            view.pan = new Vector3(face.x, middle, 0) / full;
            return view;
        }

        public void ShowShot(int index)
        {
            if (shots == null || !HasShot(index)) return;
            outputView = Shot(index);
            pushView = true;
            if (daily.shot == index) return;
            daily.shot = index;
            PreferencesNotSaved = !store.SaveDaily(daily);
        }

        public bool SaveShot()
        {
            if (!CanSaveShot) return false;
            var next = shots.Where(s => HasShot(s.Key)).ToDictionary(s => s.Key, s => s.Value);
            next[daily.shot] = outputView;
            if (!store.SaveShots(model.Identity, next)) return false;
            shots = next;
            return true;
        }

        // Another model keeps the chosen shot but uses its own framing.
        void RestoreShots(bool sameCharacter)
        {
            var id = model.Identity;
            bool first = shots == null, switched = !first && shotModel != id;
            var saved = store?.LoadShots(id);
            // A new model of the same character starts with the framings set so far.
            if (saved == null && sameCharacter && shots?.Count > 0)
                store.SaveShots(id, saved = shots);
            shots = saved ?? new Dictionary<int, OutputView>();
            shotModel = id;
            if (switched && daily.shot > 0) ShowShot(daily.shot);
            else if (first && daily.shot > 0) outputView = Shot(daily.shot);
        }
    }

    public sealed partial class FaceStore
    {
        [Serializable]
        sealed class ModelShots
        {
            public int version;
            public string identity;
            // The usual three. One that was never saved has zoom 0.
            public OutputView[] views;
            public MoreView[] more;
        }

        [Serializable]
        struct MoreView
        {
            public int id;
            public OutputView view;
        }

        static string ShotsId(string model) => "shots-" + model;

        static bool ValidShots(ModelShots record) => record.views?.Length == AvatarPreview.ShotCount &&
            Array.TrueForAll(record.views, v => v.zoom == 0 || v.Valid()) &&
            (record.more == null || Array.TrueForAll(record.more, m => m.id > AvatarPreview.ShotCount && m.view.Valid()));

        static ModelShots ReadShots(string file, string id)
        {
            if (new FileInfo(file).Length > 4096) throw new InvalidDataException();
            var record = JsonUtility.FromJson<ModelShots>(File.ReadAllText(file));
            if (record?.version > 1) throw new NewerVersionException();
            if (record?.version != 1 || record.identity != id || !ValidShots(record)) throw new InvalidDataException();
            return record;
        }

        // By number, without those that were never saved.
        public Dictionary<int, OutputView> LoadShots(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            var id = ShotsId(model);
            try
            {
                var record = ReadWithBackup(FileFor(id), id, ReadShots, out _);
                var views = new Dictionary<int, OutputView>();
                for (int i = 0; i < record.views.Length; i++)
                    if (record.views[i].zoom > 0) views[i + 1] = record.views[i];
                foreach (var more in record.more ?? Array.Empty<MoreView>()) views[more.id] = more.view;
                return views;
            }
            catch (Exception) { return null; }
        }

        public bool SaveShots(string model, IReadOnlyDictionary<int, OutputView> views)
        {
            if (string.IsNullOrEmpty(model) || views == null) return false;
            var id = ShotsId(model);
            var record = new ModelShots { version = 1, identity = id, views = new OutputView[AvatarPreview.ShotCount],
                more = views.Where(v => v.Key < 1 || v.Key > AvatarPreview.ShotCount).Select(v => new MoreView { id = v.Key, view = v.Value }).ToArray() };
            for (int i = 0; i < record.views.Length; i++)
                if (views.TryGetValue(i + 1, out var view)) record.views[i] = view;
            if (!ValidShots(record)) return false;
            try
            {
                WriteValidated(FileFor(id), id,
                    JsonUtility.ToJson(record), ReadShots);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
