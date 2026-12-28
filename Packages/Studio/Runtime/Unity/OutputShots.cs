using System;
using System.IO;
using UnityEngine;

namespace Studio.Validation
{
    // Three framings for OBS, kept per model. The first is always the whole body until it is changed.
    public partial class AvatarPreview
    {
        public const int ShotCount = 3;
        OutputView[] shots;
        string shotModel;
        bool pushView;

        // 1 to 3, or 0 before any was chosen.
        public int OutputShot => daily.shot;
        public bool ShotChanged => shots != null && daily.shot > 0 && !outputView.Equals(Shot(daily.shot));
        public bool CanSaveShot => ShotChanged && !string.IsNullOrEmpty(model?.Identity);

        OutputView Shot(int index)
        {
            var saved = shots[index - 1];
            return saved.zoom > 0 ? saved : DefaultShot(index);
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
            if (shots == null || index < 1 || index > ShotCount) return;
            outputView = Shot(index);
            pushView = true;
            if (daily.shot == index) return;
            daily.shot = index;
            PreferencesNotSaved = !store.SaveDaily(daily);
        }

        public bool SaveShot()
        {
            if (!CanSaveShot) return false;
            var next = (OutputView[])shots.Clone();
            next[daily.shot - 1] = outputView;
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
            if (saved == null && sameCharacter && shots != null && Array.Exists(shots, v => v.zoom > 0))
                store.SaveShots(id, saved = shots);
            shots = saved ?? new OutputView[ShotCount];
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
            public OutputView[] views;
        }

        static string ShotsId(string model) => "shots-" + model;

        static bool ValidShots(OutputView[] views) => views?.Length == AvatarPreview.ShotCount &&
            Array.TrueForAll(views, v => v.zoom == 0 || v.Valid());

        static ModelShots ReadShots(string file, string id)
        {
            if (new FileInfo(file).Length > 4096) throw new InvalidDataException();
            var record = JsonUtility.FromJson<ModelShots>(File.ReadAllText(file));
            if (record?.version > 1) throw new NewerVersionException();
            if (record?.version != 1 || record.identity != id || !ValidShots(record.views)) throw new InvalidDataException();
            return record;
        }

        // Entries that were never saved have zoom 0.
        public OutputView[] LoadShots(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            var id = ShotsId(model);
            try { return ReadWithBackup(FileFor(id), id, ReadShots, out _).views; }
            catch (Exception) { return null; }
        }

        public bool SaveShots(string model, OutputView[] views)
        {
            if (string.IsNullOrEmpty(model) || !ValidShots(views)) return false;
            var id = ShotsId(model);
            try
            {
                WriteValidated(FileFor(id), id,
                    JsonUtility.ToJson(new ModelShots { version = 1, identity = id, views = views }), ReadShots);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
