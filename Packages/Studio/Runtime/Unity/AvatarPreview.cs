using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Studio.Validation
{
    [RequireComponent(typeof(Camera))]
    public partial class AvatarPreview : MonoBehaviour
    {
        // Scenes made by earlier versions still hold a close-up camera. It stays off.
        [HideInInspector] public Camera Face;
        IAvatarBinding model;
        public HairMotion Hair => (model as AvatarBinding)?.Hair;
        bool hairEnabled = true;
        public bool HairEnabled
        {
            get => WornOutfit?.physics != null ? !WornOutfit.physics.off : hairEnabled;
            set
            {
                if (value == HairEnabled) return;
                if (!value) Hair?.Reset();
                if (WornOutfit != null) { WornOutfit.physics.off = !value; StoreWardrobe(); return; }
                hairEnabled = value;
                if (store == null) return;
                daily.hairOff = !value;
                PreferencesNotSaved = !store.SaveDaily(daily);
            }
        }
        bool hairHands;
        public bool HairHands
        {
            get => WornOutfit?.physics?.hands ?? hairHands;
            set
            {
                if (value == HairHands) return;
                if (WornOutfit != null) { WornOutfit.physics.hands = value; StoreWardrobe(); return; }
                hairHands = value;
                if (store == null) return;
                daily.hairHands = value;
                PreferencesNotSaved = !store.SaveDaily(daily);
            }
        }

        public void TunePhysics(MotionPart part, Sway tuning)
        {
            var settings = WornOutfit?.physics;
            if (settings == null || !tuning.Valid() || (uint)part >= settings.parts.Length) return;
            settings.parts[(int)part] = tuning;
            SaveLater();
        }

        public void SetAutomaticPhysics(bool on)
        {
            var settings = WornOutfit?.physics;
            bool disable = !on;
            if (settings == null || settings.automaticOff == disable) return;
            settings.automaticOff = disable;
            Hair?.ApplySettings(settings);
            StoreWardrobe();
        }

        public void SetCollisions(bool on)
        {
            if (WornOutfit == null) return;
            WornOutfit.physics.collisionsOff = !on;
            StoreWardrobe();
        }

        public void ResetPhysics()
        {
            if (WornOutfit == null) return;
            WornOutfit.physics = OutfitPhysics.Defaults();
            Hair?.ApplySettings(WornOutfit.physics);
            Hair?.Reset();
            StoreWardrobe();
        }

        public static Func<IAvatarBinding> OpenPrefab;
        public int Slot { get; private set; }
        int requested;
        protected virtual int DefaultSlot => 0;
        protected virtual string[] ExternalLabels => Array.Empty<string>();
        protected virtual IAvatarBinding LoadExternal(int slot) => throw new InvalidDataException("No adapter");
        public void SelectSource(int slot) { restoring = false; wanted = default; requested = slot; RequestLoad(); }
        Camera body;
        ExpressionBinding blink;
        public HumanoidHands Hands { get; private set; }
        public FaceSession TrackingFace { get; private set; }
        Bounds bounds;
        Vector3 eyes, front;
        float fps;
        bool reload;
        bool eyesDirty;
        RuntimeAnimatorController approved;
        public bool Automatic { get; private set; }
        public float Left { get; private set; }
        public float Right { get; private set; }
        public string Status { get; private set; } = "Waiting";

        // Without V-Sync Unity draws as often as it can, over a thousand times a second. That takes the graphics card
        // from the stream and gains nothing. Twice the usual 60 of a stream keeps the movement even.
        public const int MostFrames = 120;
        int? previousFrames;

        void LimitFrames()
        {
            int own = Application.targetFrameRate;
            if (own > 0 && own <= MostFrames) return;
            previousFrames = own;
            Application.targetFrameRate = MostFrames;
        }

        void FreeFrames()
        {
            if (previousFrames is int own && Application.targetFrameRate == MostFrames) Application.targetFrameRate = own;
            previousFrames = null;
        }

        protected void OnEnable()
        {
            LimitFrames();
            body = GetComponent<Camera>();
            if (Face) Face.enabled = false;
            if (Application.isEditor) RestoreDaily();
            // Applies the saved mouth mode. Creating the input does not open a device.
            if (Application.isEditor) RestoreVoice();
            if (Application.isEditor) ApplyHotkeys();
            reload = Application.isEditor;
        }

        public void RequestLoad() => reload = Application.isEditor;

        void Load()
        {
            // The same model may load again, so its last edits must be on disk first.
            SaveChanges(true);
            // Another outfit takes its place. The same one gets a new picture below.
            if (wanted.Outfit?.id != worn.Outfit?.id) TakePicture();
            int slot = requested;
            var choice = wanted;
            IAvatarBinding next = null;
            FaceSession session = null;
            ModelMaterials materials = null;
            KeepPicture();
            try
            {
                bool chosen = choice.Outfit != null;
                if (!chosen && (slot < 0 || slot > ExternalLabels.Length))
                    throw new InvalidDataException("Unknown source");
                next = chosen ? OpenOutfit(choice.Outfit) : slot == 0 ? OpenPrefab?.Invoke() : LoadExternal(slot);
                if (!isActiveAndEnabled || reload) return;
                if (next == null) throw new InvalidDataException("No Prefab adapter");
                bool file = chosen ? choice.Outfit.path.Length > 0 : slot != 0;
                if (!chosen) choice = Adopt(slot, next);
                var animator = next.Animator;
                if (!animator || !animator.avatar || !animator.avatar.isValid || !animator.isHuman ||
                    (file && animator.runtimeAnimatorController))
                    throw new InvalidDataException("Unsupported Humanoid or active controller");
                var clothes = choice.Outfit?.garments.Count > 0 ? new GarmentFit(next, Top(next), Wearable(choice.Outfit)) : null;
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                var l = animator.GetBoneTransform(HumanBodyBones.LeftEye);
                var r = animator.GetBoneTransform(HumanBodyBones.RightEye);
                var center = l && r ? (l.position + r.position) / 2 : head.position;
                var direction = Vector3.ProjectOnPlane(center - head.position, Vector3.up);
                var channels = next.Eyes ?? throw new InvalidDataException("Missing expression binding");
                var renderers = next.Root.GetComponentsInChildren<Renderer>().Where(x => x.enabled).ToArray();
                if (renderers.Length == 0) throw new InvalidDataException("No renderers");
                var mats = renderers.SelectMany(x => x.sharedMaterials).Distinct().ToArray();
                if (!mats.All(ModelParts.Usable))
                    throw ModelParts.Unusable(renderers.First(r => !r.sharedMaterials.All(ModelParts.Usable)));
                HumanoidHands hands = null;
                try { hands = new HumanoidHands(animator, animator.runtimeAnimatorController); }
                catch (InvalidOperationException e) { Debug.LogWarning("Hands are not available: " + e.Message); }
                var size = Measure(renderers);
                hands?.Bind(size.size.y,next.Root);
                var skins = next.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                // A pose takes face and hair away from where they were measured. Unity must not leave them out there.
                foreach (var skin in skins) skin.updateWhenOffscreen = true;
                var facing = direction.sqrMagnitude > .00001f ? direction.normalized : Vector3.forward;
                var previous = choice.Outfit?.identity;
                if (choice.Outfit != null) store.CopyModel(previous, next.Identity);
                session = new FaceSession(next, facing, new LiveClock(), store, choice.Character?.id);
                if (hands != null) session.Rig.Legs.Size = hands.Surface.Legs;
                hands?.Relax();
                PreviewCheck.Validate(renderers, size, facing);
                // Measuring and expression mapping above use the original state, so they do not depend on the outfit.
                ModelParts parts = null;
                BodyShapes shapes = null;
                byte[] picture = null, portrait = null;
                FaceView view = null;
                List<(Transform, Vector3, Quaternion, Vector3)> stand = null;
                var area = PreviewCheck.HeadArea(animator, center, size.size.y);
                if (choice.Outfit != null)
                {
                    clothes?.Show();
                    parts = new ModelParts(Top(next), clothes?.Labels);
                    FitNew(choice.Outfit, clothes, parts);
                    parts.Apply(choice.Outfit.parts, choice.Outfit.Off);
                    shapes = new BodyShapes(parts);
                    shapes.Apply(choice.Outfit.shapes);
                    shapes.ApplyFace(FaceIn(choice.Character, choice.Outfit), session.Rig.Map);
                    view = FaceView.Find(head, facing, shapes, area);
                    materials = new ModelMaterials(parts);
                    materials.Apply(choice.Character, choice.Outfit);
                    stand = Standing(next.Root.transform, clothes);
                    picture = PreviewCheck.Picture(parts.Visible, size, facing);
                    portrait = PreviewCheck.Portrait(parts.Visible, size, area, facing);
                }
                RestoreFormat(session);
                session.Motion.MirrorMotion = TrackingFace?.Motion.MirrorMotion ?? true;
                bool reopen = TrackingFace?.Active == true;
                bool follow = reopen && TrackingFace.Webcam;
                if (reopen) channels.Apply(0, 0);
                if (reopen && !follow) session.Open();
                var controller = animator.runtimeAnimatorController;

                // Commit only after the candidate can run independently of the old instance.
                if (!isActiveAndEnabled || reload) return;
                if (follow)
                {
                    // A model without usable arms leaves the mode switched off, which must not stick.
                    var arms = TrackingFace.Motion.Profile.arms;
                    session.Take(TrackingFace);
                    session.Motion.Profile.arms.modeEnabled = hands != null && session.Mode == TrackingMode.Full &&
                        (arms.modeEnabled || Hands == null);
                }
                var releaseError = Release();
                if (!isActiveAndEnabled) return;
                if (!chosen) Slot = slot;
                TrackingFace = session;
                session.Rig.Resetting = UncoverShapes;
                session = null;
                approved = controller;
                model = next;
                next = null;
                blink = channels;
                Hands = hands;
                bounds = size;
                headArea = area;
                faceView = view;
                standing = stand;
                ResetView();
                eyes = center;
                front = facing;
                bool sameCharacter = choice.Character != null && choice.Character == worn.Character;
                Parts = parts;
                Shapes = shapes;
                Materials = materials;
                materials = null;
                LooseFit = clothes?.Loose == true;
                Clothes = clothes;
                CommitOutfit(choice, picture, portrait);
                TakePresets();
                ResumeExpressions();
                TrackingFace.KeepFirstUse();
                Status = $"{ModelName} | {skins.Sum(s => s.sharedMesh.blendShapeCount)} shapes" + releaseError;
                ResetExpression();
                if (reopen) eyesDirty = false;
                else SetAuto(true);
                if (voice?.Active == true) ListenOnly(TrackingFace);
                LoadFailed = NeedsModel = false;
                pendingProfile = failedProfile = null;
                restoring = false;
                if (!chosen) RememberModel();
                RestoreStrength();
                RestoreShots(sameCharacter);
                FadeFromPicture();
            }
            catch (Exception ex)
            {
                LoadFailed = true;
                NeedsModel = ex is NoModelException && model == null;
                if (!reload && !NeedsModel) FailOutfit(choice, ex);
                if (!NeedsModel) Debug.LogWarning("Model not loaded: " + ex, this);
                if (restoring && model == null && !reload && choice.Outfit == null && slot != DefaultSlot)
                {
                    restoring = false;
                    requested = DefaultSlot;
                    reload = true;
                }
                if (model != null && !reload)
                {
                    requested = Slot;
                    wanted = worn;
                }
                Status = (model != null ? "Kept previous | " : "Failed | ") +
                    (ex is InvalidDataException || ex is NoModelException ? ex.Message : ex.GetBaseException().GetType().Name);
            }
            finally
            {
                fade?.DropStills();
                session?.Dispose();
                materials?.Dispose();
                if (next != null) Status += DisposeBinding(next);
            }
        }

        static Bounds Measure(Renderer[] renderers)
        {
            var baked = new Mesh();
            try
            {
                Bounds? result = null;
                foreach (var renderer in renderers)
                {
                    Mesh mesh = null;
                    if (renderer.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;
                    if (renderer is SkinnedMeshRenderer skin)
                    {
                        skin.BakeMesh(baked, true);
                        mesh = baked;
                    }
                    if (!mesh) continue;
                    if (!mesh.isReadable)
                    {
                        var box = result ?? renderer.bounds;
                        box.Encapsulate(renderer.bounds);
                        result = box;
                        continue;
                    }
                    var vertices = mesh.vertices;
                    foreach (var vertex in vertices)
                    {
                        var point = renderer.transform.TransformPoint(vertex);
                        var b = result ?? new Bounds(point, Vector3.zero);
                        b.Encapsulate(point);
                        result = b;
                    }
                }
                if (!result.HasValue || !(result.Value.size.y > 0)) throw new InvalidDataException("Empty mesh");
                return result.Value;
            }
            finally { Destroy(baked); }
        }

        public void SetAuto(bool value)
        {
            Automatic = value && blink != null;
        }

        public void Manual(float left, float right)
        {
            SetAuto(false);
            Left = Mathf.Clamp01(left);
            Right = Mathf.Clamp01(right);
            eyesDirty = true;
        }

        public void ResetExpression() => Manual(0, 0);

        public void ToggleFace(bool active)
        {
            if (TrackingFace == null || TrackingFace.Active == active) return;
            if (active)
            {
                ResetExpression();
                blink.Apply(0, 0);
                eyesDirty = false;
                TrackingFace.Open();
            }
            else
            {
                TrackingFace.Close();
                ResetExpression();
                SetAuto(true);
            }
        }

        protected void Update()
        {
            fps = Mathf.Lerp(fps, 1 / Mathf.Max(.0001f, Time.unscaledDeltaTime), .1f);
            TickVoice();
            if (reload) { reload = false; Load(); }
            TickHotkeys();
            RetrySaves();
            if (model == null) return;
            TickSave();
            FollowFaceMap();
            SaveShapes();
            TakePictures();
            if (TrackingFace.Active)
            {
                TrackingFace.Tick(Time.unscaledDeltaTime);
                RememberInput();
                Left = TrackingFace.Motion.Output[(int)FaceChannel.EyeBlinkLeft];
                Right = TrackingFace.Motion.Output[(int)FaceChannel.EyeBlinkRight];
            }
            TickRecognition(Time.unscaledDeltaTime);

            FramePreview();
        }

        protected void LateUpdate()
        {
            if (model == null) return;
            if (!model.Animator || model.Animator.runtimeAnimatorController != approved)
            {
                if (TrackingFace.Active || TrackingFace.Study.Busy) TrackingFace.Dispose();
                Status = "Animator changed. Reload";
                Hair?.Reset();
                return;
            }
            UncoverShapes();
            if (mixer.Active)
            {
                mixer.Release();
                mixer.Tick(Time.unscaledDeltaTime, ExpressionFade);
                eyesDirty = true;
            }
            TickBreath();
            HoldAccessories();
            TickDoze();
            TickBlink();
            float lowered = Lowered;
            var movement = TickMotion(Time.unscaledDeltaTime);
            TrackingFace.Rig.Legs.Tick(Stance, breath.Share, Time.unscaledDeltaTime, movement, motionRun);
            if (lowered != Lowered) FramePreview();
            var torso = breath.Over(TrackingFace.Torso.Output);
            var shoulders = breath.Over(TrackingFace.Torso.Upper.Output);
            float open = mixer.Free(FacePart.Blink);
            if (TrackingFace.Active && !TrackingFace.Study.Playing)
            {
                if (open < 1) TrackingFace.Rig.Map.ResetRebound();
                var tracked = mixer.Filter(MixMouth(Time.unscaledDeltaTime));
                CloseEyes(tracked);
                TrackingFace.Rig.Apply(tracked, torso, shoulders,
                    Mouth.Mid, Mouth.MidTrust * mixer.Free(FacePart.Mouth));
            }
            else
            {
                if (!TrackingFace.Study.Playing) TrackingFace.Rig.Rest(torso, shoulders);
                if (eyesDirty)
                {
                    // By itself it goes by the settings. By hand it shows the shapes the model came with.
                    TrackingFace.Rig.Blink(Automatic ? Lid(FaceChannel.EyeBlinkLeft, Left * open) : 0,
                        Automatic ? Lid(FaceChannel.EyeBlinkRight, Right * open) : 0);
                    if (!Automatic) blink.Apply(Left * open, Right * open);
                }
            }
            eyesDirty = false;
            Shapes?.YieldToBlink(mixer.Closing(Shapes, 0), mixer.Closing(Shapes, 1));
            mixer.Apply(Shapes);
            CoverShapes();
            if (Hands != null)
            {
                Hands.Stand(TrackingFace.Rig.Legs);
                TrackingFace.ApplyHands(Hands, Time.unscaledDeltaTime);
            }
            if (HairEnabled && Hair != null)
            {
                Hair.HandContact = HairHands;
                Hair.Tick(Time.unscaledDeltaTime);
            }
            MarkPart();
        }

        protected void OnGUI()
        {
            if (model != null) HandleViewInput(Event.current);
        }

        static string DisposeBinding(IAvatarBinding binding)
        {
            if (binding == null) return "";
            try { binding.Dispose(); return ""; }
            catch (Exception ex) { return " | Release failed: " + ex.GetType().Name; }
        }

        string Release()
        {
            SaveChanges(true);
            var previous = model;
            model = null;
            tried = Array.Empty<ExpressionBinding.Shape>();
            covered.Clear();
            ReleaseMotion();
            TrackingFace?.Dispose();
            TrackingFace = null;
            SetAuto(false);
            approved = null;
            blink = null;
            Hands = null;
            ReleaseParts();
            return DisposeBinding(previous);
        }

        protected void OnDisable()
        {
            FreeFrames();
            CloseHotkeys();
            hotkeysSuspended = false;
            StopVoice();
            StopOutput();
            var error = Release();
            RetrySaves(true);
            fade?.Dispose();
            fade = null;
            if (error.Length != 0) Debug.LogWarning(error, this);
        }
    }
}
