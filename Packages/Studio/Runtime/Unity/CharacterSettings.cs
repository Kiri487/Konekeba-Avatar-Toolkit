using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    // Expressions belong to the character. Arms, fingers, surface points and shape names belong to
    // the model. Both files hold a whole profile, so a new model can start from the character's values.
    public sealed partial class FaceSession
    {
        readonly string character;
        bool firstUse;

        string ReadSettings()
        {
            if (avatar == null) return "No stable model ID";
            var result = store.Load(avatar, Motion);
            if (character == null) return result;
            var shared = new FaceMotion();
            var found = store.Load(character, shared);
            firstUse = result == FaceStore.Missing || found == FaceStore.Missing;
            if (!FaceStore.Found(found)) return result;
            var model = Motion.Profile;
            var next = shared.Profile;
            bool known = FaceStore.Found(result);
            if (!known) KeepUsableShapes(next);
            else
            {
                KeepShapes(next, model);
                next.arms = model.arms;
                next.fingers = model.fingers;
                next.surface = model.surface;
            }
            Motion.Profile = next;
            return known ? result : found;
        }

        static void KeepShapes(FaceProfile next, FaceProfile model)
        {
            for (int i = 0; i < next.rules.Length; i++) next.rules[i].key = model.rules[i].key;
            next.mid.key = model.mid.key;
            (next.rebound.lids, next.rebound.bigger, next.rebound.smaller) = (model.rebound.lids, model.rebound.bigger, model.rebound.smaller);
            next.wideShapes = model.wideShapes;
        }

        // A shape chosen by hand on another model is kept only if this model has it too.
        void KeepUsableShapes(FaceProfile profile)
        {
            foreach (var rule in profile.rules.Append(profile.mid))
                if (!string.IsNullOrEmpty(rule.key) && rule.key != FaceMap.Disabled && Rig.Shapes.All(s => s.Key != rule.key))
                    rule.key = "";
            foreach (ReboundPart part in System.Enum.GetValues(typeof(ReboundPart)))
            {
                var own = profile.ShapesOf(part);
                if (!own.chosen || own.shapes.Length == 0) continue;
                own.shapes = own.shapes.Where(x => Rig.Shapes.Any(s => s.Key == x.left) && Rig.Shapes.Any(s => s.Key == x.right)).ToArray();
                // Nothing left of the choice, so this model goes by its own names.
                own.chosen = own.shapes.Length > 0;
            }
        }

        // Copies another character's values once. Both are independent afterwards.
        // A model that someone else wears too keeps its own shapes, arms, fingers and surface points.
        internal bool Borrow(string otherCharacter, string otherModel, bool alone)
        {
            if (avatar == null) return false;
            var model = new FaceMotion();
            bool tuned = !string.IsNullOrEmpty(otherModel) && FaceStore.Found(store.Load("avatar-" + otherModel, model));
            var shared = new FaceMotion();
            // A character that was never worn has only the settings of its model.
            if (!FaceStore.Found(store.Load("avatar-character-" + otherCharacter, shared)))
            {
                if (!tuned) return false;
                shared.Profile = JsonUtility.FromJson<FaceProfile>(JsonUtility.ToJson(model.Profile));
            }
            var previous = Motion.Profile;
            var next = shared.Profile;
            if (alone) KeepUsableShapes(next);
            else KeepShapes(next, previous);
            var source = alone && tuned ? model.Profile : previous;
            next.arms = source.arms;
            next.fingers = source.fingers;
            next.surface = source.surface;
            // Whether the arms follow right now belongs to the tracking mode.
            next.arms.modeEnabled = previous.arms.modeEnabled;
            Motion.Profile = next;
            Rig.Bind(next);
            if (SaveModel()) return true;
            Motion.Profile = previous;
            Rig.Bind(previous);
            // The character file may be the one that failed, so its model goes back too.
            SaveModel();
            return false;
        }

        // The current values become the starting point of another character.
        internal bool SaveFor(string otherCharacter) =>
            store.Save("avatar-character-" + otherCharacter, Motion) == FaceStore.Saved;

        // Writes the starting values once, so characters sharing a model stay independent.
        public void KeepFirstUse()
        {
            if (character == null || !firstUse) return;
            firstUse = false;
            SaveModel();
        }
    }
}
