using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Studio.Validation
{
    // Wearing an outfit loads its model. The wardrobe records it only after that load succeeded.
    public partial class AvatarPreview
    {
        struct Choice
        {
            public Character Character;
            public Outfit Outfit;
        }

        // Set by the Editor. Opens a visual copy of a Prefab asset.
        public static Func<string, IAvatarBinding> OpenModel;

        Wardrobe wardrobe = new Wardrobe();
        bool wardrobeWritable;
        Choice wanted, worn;

        protected virtual bool UsesWardrobe => true;
        // Model files that existed in the menu before the wardrobe.
        protected virtual string ExternalPath(int slot) => null;
        protected virtual IAvatarBinding LoadFile(string path) => throw new InvalidDataException("No adapter");
        public virtual bool OpensFiles => false;

        public IReadOnlyList<Character> Characters => wardrobe.characters;
        public Character WornCharacter => worn.Character;
        public Outfit WornOutfit => worn.Outfit;
        // Changes whenever the lists, names or the worn outfit change.
        public int WardrobeVersion { get; private set; }
        public bool WardrobeNotSaved { get; private set; }
        // What failed to load last, and why. Null after a success.
        public string FailedOutfit { get; private set; }
        public string FailedReason { get; private set; }
        public string ModelName => worn.Outfit == null ? ModelLabel(Slot) :
            worn.Character.name == worn.Outfit.name ? worn.Outfit.name : worn.Character.name + " · " + worn.Outfit.name;

        void RestoreWardrobe()
        {
            worn = wanted = default;
            FailedOutfit = FailedReason = null;
            wardrobe = new Wardrobe();
            wardrobeWritable = false;
            if (UsesWardrobe) wardrobe = store.LoadWardrobe(out wardrobeWritable);
            WardrobeNotSaved = UsesWardrobe && !wardrobeWritable;
            RestoreMotions();
            store.KeepOldFaces(wardrobe);
            WardrobeVersion++;
            var last = wardrobe.characters.Find(c => c.id == wardrobe.character);
            if (last != null) wanted = new Choice { Character = last, Outfit = last.Current };
        }

        void SaveWardrobe()
        {
            WardrobeVersion++;
            StoreWardrobe();
        }

        void StoreWardrobe()
        {
            PassOn();
            WardrobeNotSaved = !wardrobeWritable || !store.SaveWardrobe(wardrobe);
        }

        void Request(Character character, Outfit outfit)
        {
            // Something may have been moved a moment ago.
            PassOn();
            Choose(character, outfit);
        }

        void Choose(Character character, Outfit outfit)
        {
            restoring = false;
            wanted = new Choice { Character = character, Outfit = outfit };
            RequestLoad();
        }

        // A prop whose file was missing and can be loaded again.
        bool IsBack(Garment garment) => IsProp(garment) && Clothes?.Has(garment.Key) != true && PropProblem(garment) == null;

        // Choosing what is already worn does nothing, so a stray click cannot stop tracking.
        public void Wear(Character character, Outfit outfit)
        {
            if (character == null || outfit == null || !wardrobe.characters.Contains(character) ||
                !character.outfits.Contains(outfit) || (outfit == worn.Outfit && !reload)) return;
            PassOn();
            if (!reload && character == worn.Character && Parts != null && outfit.SameModel(worn.Outfit) && !outfit.garments.Exists(IsBack))
            {
                ChangeParts(character, outfit);
                return;
            }
            Choose(character, outfit);
        }

        public void ChooseCharacter(Character character) => Wear(character, character?.Current);

        // Without a character, the model starts a new one. Nothing is added if it cannot be loaded.
        public void AddOutfit(Character character, string name, string guid, string path)
        {
            if (!UsesWardrobe || (character != null && !wardrobe.characters.Contains(character))) return;
            var outfit = new Outfit
            {
                id = Guid.NewGuid().ToString("N"), guid = guid ?? "", path = path ?? "",
                name = Wardrobe.NewName(name, character?.outfits.Select(o => o.name) ?? Array.Empty<string>())
            };
            if (!outfit.Valid()) return;
            var existing = Same(character, outfit);
            if (existing != null) { Wear(character, existing); return; }
            BringProps(character, outfit);
            Request(character ?? NewCharacter(name), outfit);
        }

        // Several outfits may share a model. The one worn last is meant.
        static Outfit Same(Character character, Outfit outfit) => character == null ? null :
            character.Current?.SameClothes(outfit) == true ? character.Current : character.outfits.Find(o => o.SameClothes(outfit));

        Character NewCharacter(string name) => new Character
        {
            id = Guid.NewGuid().ToString("N"),
            name = Wardrobe.NewName(name, wardrobe.characters.Select(c => c.name))
        };

        // Loads the current model again, for example after its Prefab was edited.
        public void ReloadModel()
        {
            if (worn.Outfit != null) Request(worn.Character, worn.Outfit);
            else SelectSource(Slot);
        }

        public void Rename(Character character, string name)
        {
            if (!wardrobe.characters.Contains(character) || string.IsNullOrWhiteSpace(name)) return;
            character.name = Wardrobe.NewName(name, wardrobe.characters.Where(c => c != character).Select(c => c.name));
            SaveWardrobe();
        }

        public void Rename(Character character, Outfit outfit, string name)
        {
            if (!wardrobe.characters.Contains(character) || !character.outfits.Contains(outfit) ||
                string.IsNullOrWhiteSpace(name)) return;
            outfit.name = Wardrobe.NewName(name, character.outfits.Where(o => o != outfit).Select(o => o.name));
            SaveWardrobe();
        }

        // Only the order of the cards changes. What is worn stays.
        public void Move(Character character, int index) => Move(wardrobe.characters, character, index);

        public void Move(Character character, Outfit outfit, int index)
        {
            if (wardrobe.characters.Contains(character)) Move(character.outfits, outfit, index);
        }

        void Move<T>(List<T> list, T item, int index)
        {
            int from = list.IndexOf(item);
            if (from < 0 || index < 0 || index >= list.Count || index == from) return;
            list.RemoveAt(from);
            list.Insert(index, item);
            SaveWardrobe();
        }

        // Nothing is removed unless the stored list changed too. Otherwise it stays as it was.
        bool Discard<T>(List<T> list, T item)
        {
            int at = list.IndexOf(item);
            if (at < 0) return false;
            list.RemoveAt(at);
            if (!wardrobeWritable || !store.SaveWardrobeForGood(wardrobe))
            {
                list.Insert(at, item);
                return false;
            }
            WardrobeNotSaved = false;
            WardrobeVersion++;
            return true;
        }

        // Only the entry goes. Models and their settings stay, so adding one again restores its tuning.
        public bool Remove(Character character, Outfit outfit)
        {
            if (reload || outfit == worn.Outfit || !wardrobe.characters.Contains(character) ||
                character.outfits.Count < 2 || !character.outfits.Contains(outfit)) return false;
            string last = character.outfit;
            if (last == outfit.id) character.outfit = character.outfits.Find(o => o != outfit).id;
            if (!Discard(character.outfits, outfit))
            {
                character.outfit = last;
                return false;
            }
            Forget(outfit);
            if (ForgetUnworn(character)) SaveWardrobe();
            return true;
        }

        public bool Remove(Character character)
        {
            if (reload || character == worn.Character || !wardrobe.characters.Contains(character)) return false;
            string last = wardrobe.character;
            if (last == character.id) wardrobe.character = "";
            if (!Discard(wardrobe.characters, character))
            {
                wardrobe.character = last;
                return false;
            }
            foreach (var outfit in character.outfits) Forget(outfit);
            foreach (var expression in character.expressions) store.DeletePicture(expression.id);
            store.DeleteCharacter(character.id);
            return true;
        }

        void Forget(Outfit outfit)
        {
            store.DeletePicture(outfit.id);
            store.DeletePicture(FaceStore.FaceOf(outfit));
            if (wanted.Outfit == outfit) wanted = worn;
        }

        // Gives the worn character the face, expressions, mouth strength and hands of another one. Clothes stay.
        public bool Borrow(Character from)
        {
            if (reload || TrackingFace == null || worn.Character == null || from == worn.Character ||
                !wardrobe.characters.Contains(from)) return false;
            SaveChanges(true);
            var outfit = from.Current;
            string source = ModelId(outfit), target = model.Identity;
            // Hands and shapes belong to the model. One that another character wears must not change for both.
            bool alone = !wardrobe.characters.Exists(c => c != worn.Character && c.outfits.Exists(o => ModelId(o) == target));
            if (!TrackingFace.Borrow(from.id, source, alone)) return false;
            pendingProfile = failedProfile = null;
            float strength = store.LoadVoiceStrength("character-" + from.id, float.NaN);
            if (float.IsNaN(strength)) strength = store.LoadVoiceStrength(source, float.NaN);
            if (!float.IsNaN(strength)) Mouth.Strength = strength;
            RememberStrength();
            BorrowFace(from);
            SaveWardrobe();
            return true;
        }

        // A new character starts with the outfit that another one wore last, and with its settings. Both change on their
        // own afterwards, except the hands, which belong to the model they share. What is worn stays.
        public Character CopyCharacter(Character from)
        {
            if (reload || !wardrobe.characters.Contains(from)) return null;
            var last = from.Current ?? from.outfits[0];
            var copy = NewCharacter(from.name);
            if (!CopySettings(from, copy)) return null;
            // With a single outfit, its face is the one of the character.
            copy.face = CopyFace(FaceIn(from, last));
            copy.materials = MaterialChange.Copy(from.materials);
            copy.places = from.places.Select(p => new PartState { key = p.key, shown = p.shown }).ToList();
            copy.breathing = from.breathing.Copy();
            copy.stance = from.stance;
            copy.motion = from.motion;
            copy.noDoze = from.noDoze;
            CopyExpressions(from, copy);
            var outfit = CopyOf(copy, last, last.name);
            outfit.ownFace = false;
            outfit.face.Clear();
            CopyPictures(last, outfit);
            copy.outfits.Add(outfit);
            copy.outfit = outfit.id;
            wardrobe.characters.Insert(wardrobe.characters.IndexOf(from) + 1, copy);
            SaveWardrobe();
            return copy;
        }

        // The wearer may have changes that are not stored yet. Without stored settings, both start from their model.
        bool CopySettings(Character from, Character to)
        {
            string voice = "character-" + to.id;
            if (from == worn.Character && TrackingFace != null)
                return TrackingFace.SaveFor(to.id) && store.SaveVoiceStrength(voice, Mouth.Strength);
            var motion = new FaceMotion();
            var found = store.Load("avatar-character-" + from.id, motion);
            if (found != FaceStore.Missing && (!FaceStore.Found(found) ||
                store.Save("avatar-character-" + to.id, motion) != FaceStore.Saved)) return false;
            float strength = store.LoadVoiceStrength("character-" + from.id, float.NaN);
            return float.IsNaN(strength) || store.SaveVoiceStrength(voice, strength);
        }

        static string ModelId(Outfit outfit) => outfit == null ? "" :
            outfit.identity.Length > 0 ? outfit.identity : outfit.guid.Length > 0 ? "prefab-" + outfit.guid : "";

        public byte[] Picture(Outfit outfit) => store?.LoadPicture(outfit.id);
        // The face in the first outfit, whatever is worn. Null until that one has been worn.
        public byte[] Portrait(Character character) => store?.LoadPicture(FaceStore.FaceOf(character.outfits[0]));

        IAvatarBinding OpenOutfit(Outfit outfit) => outfit.path.Length > 0 ? LoadFile(outfit.path) :
            (OpenModel ?? throw new InvalidDataException("No Prefab adapter"))(outfit.guid);

        // A model opened from the older menu joins the wardrobe. Anonymous models stay outside.
        Choice Adopt(int slot, IAvatarBinding next)
        {
            if (!UsesWardrobe || string.IsNullOrEmpty(next.Identity)) return default;
            var outfit = new Outfit { id = Guid.NewGuid().ToString("N") };
            string name;
            if (slot == 0)
            {
                const string prefix = "prefab-";
                if (!next.Identity.StartsWith(prefix, StringComparison.Ordinal)) return default;
                outfit.guid = next.Identity.Substring(prefix.Length);
                name = next.Root.transform.childCount > 0 ? next.Root.transform.GetChild(0).name : "";
            }
            else
            {
                outfit.path = ExternalPath(slot) ?? "";
                name = ModelLabel(slot);
            }
            outfit.name = Wardrobe.NewName(name, Array.Empty<string>());
            if (!outfit.Valid()) return default;
            foreach (var c in wardrobe.characters.OrderByDescending(c => c == worn.Character))
            {
                var existing = Same(c, outfit);
                if (existing != null) return new Choice { Character = c, Outfit = existing };
            }
            return new Choice { Character = NewCharacter(name), Outfit = outfit };
        }

        // The first time, every model from the older menu becomes a character of its own.
        void AdoptMenu()
        {
            for (int slot = 0; slot < ModelCount; slot++)
            {
                var outfit = new Outfit
                {
                    id = Guid.NewGuid().ToString("N"), name = Wardrobe.NewName(ModelLabel(slot), Array.Empty<string>()),
                    guid = slot == 0 ? daily.prefabGuid : "", path = slot == 0 ? "" : ExternalPath(slot) ?? ""
                };
                if (!outfit.Valid() || wardrobe.characters.Exists(c => c.outfits.Exists(o => o.SameClothes(outfit)))) continue;
                var character = NewCharacter(outfit.name);
                character.outfits.Add(outfit);
                character.outfit = outfit.id;
                wardrobe.characters.Add(character);
            }
        }

        void CommitOutfit(Choice choice, byte[] picture = null, byte[] portrait = null)
        {
            worn = wanted = choice;
            Hair?.Reset();
            Hair?.ShowGarments(choice.Outfit);
            if (choice.Outfit != null)
                choice.Outfit.physics ??= OutfitPhysics.Defaults(daily.hairOff, daily.hairHands);
            Hair?.ApplySettings(choice.Outfit?.physics);
            FailedOutfit = FailedReason = null;
            if (!UsesWardrobe) return;
            if (choice.Outfit == null)
            {
                // Anonymous models have no identity to return to, so the last outfit stays recorded.
                if (string.IsNullOrEmpty(model.Identity) || wardrobe.character == "") return;
                wardrobe.character = "";
                SaveWardrobe();
                return;
            }
            bool first = wardrobe.characters.Count == 0;
            var character = choice.Character;
            int place = character.outfits.FindIndex(o => o.id == choice.Outfit.id);
            var before = place < 0 ? null : character.outfits[place];
            if (place < 0) character.outfits.Add(choice.Outfit);
            else character.outfits[place] = choice.Outfit;
            choice.Outfit.identity = model.Identity ?? "";
            character.outfit = choice.Outfit.id;
            if (leaving.outfit == choice.Outfit) foreach (var other in OtherOutfits) TakeOut(other, leaving.key);
            leaving = default;
            // Another place of something shared counts in the other outfits too. Back on the skeleton it is shared nowhere.
            foreach (var garment in choice.Outfit.garments)
            {
                if (before?.garments.Exists(g => g.Key == garment.Key && g.shared && g.at != garment.at) != true) continue;
                Spread(garment);
                if (garment.shared) continue;
                foreach (var other in OtherOutfits.SelectMany(o => o.garments).Where(g => g.Key == garment.Key)) other.shared = false;
            }
            ForgetUnworn(character);
            if (!wardrobe.characters.Contains(character)) wardrobe.characters.Add(character);
            wardrobe.character = character.id;
            if (first) AdoptMenu();
            if (picture != null) store.SavePicture(choice.Outfit.id, picture);
            if (portrait != null) store.SavePicture(FaceStore.FaceOf(choice.Outfit), portrait);
            SaveWardrobe();
        }

        void FailOutfit(Choice choice, Exception error)
        {
            FailedOutfit = choice.Outfit?.name ?? "";
            FailedReason = error is InvalidDataException ? error.Message : error.GetBaseException().GetType().Name;
        }
    }
}
