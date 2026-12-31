using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Studio.Validation
{
    // Fades between two sets of visible objects on one live model. For a moment each camera draws the model
    // twice in the same pose, before and after, and mixes both pictures. Materials are never touched.
    // Between two models, the last picture of the old one fades out, so it can be released at once.
    sealed class OutfitFade : IDisposable
    {
        public const double Duration = .3;
        // The longest wait for the first tracking result on a new model.
        public const double Patience = .4;
        readonly Dictionary<Camera, Layer> layers = new Dictionary<Camera, Layer>();
        readonly Func<double> clock;
        // Only the renderers that differ, with their earlier visibility.
        Dictionary<Renderer, bool> before = new Dictionary<Renderer, bool>();
        // Starts with the first picture, so a slow frame does not swallow the fade.
        double start = double.NaN;
        // While set, the pictures are stills of the previous model.
        Func<bool> ready;
        double waiting = double.NaN;

        public OutfitFade(Func<double> clock) => this.clock = clock;

        public bool Running => ready != null || before.Count > 0;

        float Progress => double.IsNaN(start) ? 0 : Mathf.Clamp01((float)((clock() - start) / Duration));

        public static Dictionary<Renderer, bool> Look(ModelParts parts) => parts.Items.SelectMany(p => p.Renderers)
            .Where(r => r).ToDictionary(r => r, r => r.enabled && r.gameObject.activeInHierarchy);

        public void Begin(Dictionary<Renderer, bool> old, ModelParts parts)
        {
            // The old model still covers most of the picture.
            if (ready != null) return;
            var now = Look(parts);
            var changed = old.Where(p => now.TryGetValue(p.Key, out bool shown) && shown != p.Value)
                .ToDictionary(p => p.Key, p => p.Value);
            if (changed.Count == 0) return;
            // Undoing a change halfway turns the same fade around. Any other change completes the earlier one.
            bool back = Running && changed.Count == before.Count && changed.Keys.All(before.ContainsKey);
            start = back && !double.IsNaN(start) ? clock() - (1 - Progress) * Duration : double.NaN;
            before = changed;
        }

        // Takes the pictures, but shows them only if the next model really replaces this one.
        public void KeepStill(Camera camera)
        {
            if (!layers.TryGetValue(camera, out var layer)) layers.Add(camera, layer = new Layer(camera));
            layer.KeepStill();
        }

        public void BeginStills(Func<bool> ready)
        {
            Stop();
            foreach (var layer in layers.Values) layer.UseStill();
            this.ready = ready;
        }

        public void DropStills()
        {
            foreach (var layer in layers.Values) layer.DropStill();
        }

        // Call right before the camera renders, once it is in place.
        public void Draw(Camera camera)
        {
            layers.TryGetValue(camera, out var layer);
            if (Running)
            {
                if (double.IsNaN(waiting)) waiting = clock();
                if (double.IsNaN(start) && (ready == null || clock() - waiting >= Patience || ready())) start = clock();
                if (Progress >= 1) Stop();
            }
            if (!Running) return;
            float weight = 1 - Mathf.SmoothStep(0, 1, Progress);
            if (ready != null)
            {
                layer?.Show(weight);
                return;
            }
            if (layer == null) layers.Add(camera, layer = new Layer(camera));
            var after = new List<(Renderer renderer, bool shown)>();
            try
            {
                foreach (var pair in before)
                {
                    if (!pair.Key) continue;
                    after.Add((pair.Key, pair.Key.enabled));
                    pair.Key.enabled = pair.Value;
                }
                layer.Draw(weight);
            }
            finally
            {
                foreach (var (renderer, shown) in after) renderer.enabled = shown;
            }
        }

        public void Stop()
        {
            before.Clear();
            ready = null;
            start = waiting = double.NaN;
            foreach (var layer in layers.Values) layer.Clear();
        }

        public void Forget(Camera camera)
        {
            if (!layers.TryGetValue(camera, out var layer)) return;
            layers.Remove(camera);
            layer.Dispose();
        }

        public void Dispose()
        {
            Stop();
            foreach (var layer in layers.Values) layer.Dispose();
            layers.Clear();
        }

        sealed class Layer : IDisposable
        {
            const CameraEvent When = CameraEvent.AfterForwardAlpha;
            readonly Camera camera, copy;
            readonly CommandBuffer commands = new CommandBuffer { name = "Outfit fade" };
            readonly Material material;
            readonly Mesh screen;
            RenderTexture picture, still;

            public Layer(Camera camera)
            {
                this.camera = camera;
                var shader = Shader.Find("Hidden/Konekeba/OutfitFade");
                // Without the shader, outfits simply change at once.
                if (!shader || !shader.isSupported) return;
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                copy = new GameObject("Outfit fade") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Camera>();
                copy.enabled = false;
                screen = new Mesh
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    vertices = new[] { new Vector3(-1, -1), new Vector3(-1, 1), new Vector3(1, 1), new Vector3(1, -1) },
                    triangles = new[] { 0, 1, 2, 0, 2, 3 }
                };
                camera.AddCommandBuffer(When, commands);
            }

            public void Draw(float weight)
            {
                if (!material) return;
                Take(ref picture);
                Show(weight);
            }

            public void KeepStill()
            {
                if (material) Take(ref still);
            }

            public void UseStill()
            {
                Free(ref picture);
                (picture, still) = (still, null);
            }

            public void DropStill() => Free(ref still);

            void Take(ref RenderTexture picture)
            {
                int width = camera.pixelWidth, height = camera.pixelHeight;
                int samples = camera.targetTexture ? camera.targetTexture.antiAliasing :
                    camera.allowMSAA ? Mathf.Max(1, QualitySettings.antiAliasing) : 1;
                if (!picture || picture.width != width || picture.height != height || picture.antiAliasing != samples)
                {
                    Free(ref picture);
                    picture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                        { antiAliasing = samples, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                }
                copy.CopyFrom(camera);
                copy.enabled = false;
                copy.targetTexture = picture;
                copy.rect = new Rect(0, 0, 1, 1);
                copy.aspect = camera.aspect;
                copy.Render();
                copy.targetTexture = null;
            }

            public void Show(float weight)
            {
                commands.Clear();
                if (!picture) return;
                material.mainTexture = picture;
                material.SetFloat("_Weight", weight);
                for (int pass = 0; pass < material.passCount; pass++)
                    commands.DrawMesh(screen, Matrix4x4.identity, material, 0, pass);
            }

            public void Clear()
            {
                commands.Clear();
                Free(ref picture);
            }

            static void Free(ref RenderTexture picture)
            {
                if (!picture) return;
                UnityEngine.Object.Destroy(picture);
                picture = null;
            }

            public void Dispose()
            {
                if (camera) camera.RemoveCommandBuffer(When, commands);
                Free(ref picture);
                Free(ref still);
                commands.Release();
                if (copy) UnityEngine.Object.Destroy(copy.gameObject);
                if (screen) UnityEngine.Object.Destroy(screen);
                if (material) UnityEngine.Object.Destroy(material);
            }
        }
    }

    public partial class AvatarPreview
    {
        OutfitFade fade;
        bool fadeOutfits = true;
        protected virtual double FadeClock => Time.unscaledTimeAsDouble;
        public bool Fading => fade?.Running == true;

        public bool FadeOutfits
        {
            get => fadeOutfits;
            set
            {
                if (value == fadeOutfits) return;
                fadeOutfits = value;
                if (!value) fade?.Stop();
                if (store == null) return;
                daily.fadeOff = !value;
                PreferencesNotSaved = !store.SaveDaily(daily);
            }
        }

        void KeepPicture()
        {
            if (model == null || !fadeOutfits) return;
            fade ??= new OutfitFade(() => FadeClock);
            fade.KeepStill(body);
            if (Outputting) fade.KeepStill(output.GetComponent<Camera>());
        }

        // Arms start hanging down, so the old picture stays until the new model follows the performer.
        void FadeFromPicture()
        {
            if (fade == null || !fadeOutfits) return;
            var session = TrackingFace;
            double since = session.Now;
            fade.BeginStills(() => session.Followed(since));
        }

        void ApplyParts(Outfit outfit)
        {
            var old = fadeOutfits ? OutfitFade.Look(Parts) : null;
            Parts.Apply(outfit.parts, outfit.Off);
            UncoverShapes();
            Shapes?.Apply(outfit.shapes);
            Shapes?.ApplyFace(FaceIn(worn.Character, outfit), TrackingFace.Rig.Map);
            Materials?.Apply(worn.Character, outfit);
            Clothes?.Arrange(outfit.garments);
            // Each outfit has its own record of the same thing.
            foreach (var part in Parts.Items.Where(p => p.Garment != null))
                part.Garment = outfit.garments.Find(g => g.Key == part.Garment.Key) ?? part.Garment;
            if (old != null) (fade ??= new OutfitFade(() => FadeClock)).Begin(old, Parts);
        }

        // Every pose and hair update is done by now.
        protected void OnPreCull()
        {
            if (body) fade?.Draw(body);
        }
    }
}
