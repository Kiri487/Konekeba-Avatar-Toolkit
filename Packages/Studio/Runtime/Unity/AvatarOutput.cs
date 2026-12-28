using System;
using UnityEngine;

namespace Studio.Validation
{
    // Renders only the avatar over a transparent background. Runs after every pose and hair update.
    // Soft edges carry color times alpha. The output window converts them for OBS.
    [DefaultExecutionOrder(32000)]
    [RequireComponent(typeof(Camera))]
    public sealed class AvatarOutput : MonoBehaviour
    {
        public const string Name = "Konekeba Output";
        public const int Width = 1920, Height = 1080;
        public const double Rate = 60;

        // Set by an optional transport module. The returned object stops sending when disposed.
        public static Func<GameObject, RenderTexture, IDisposable> OpenSender;
        public static bool Available => OpenSender != null;

        Camera view;
        IDisposable sender;
        Func<Camera, bool> frame;
        double next;
        Material dim;
        // How much of the avatar is seen. The rest is transparent.
        public float Opacity { get; set; } = 1;
        public RenderTexture Texture { get; private set; }
        public int Frames { get; private set; }

        // The callback positions the camera and returns false when there is no avatar to show.
        public static AvatarOutput Open(Camera source, Func<Camera, bool> frame)
        {
            var host = new GameObject("Avatar output", typeof(Camera));
            try
            {
                var output = host.AddComponent<AvatarOutput>();
                output.Begin(source, frame);
                return output;
            }
            catch (Exception)
            {
                Destroy(host);
                throw;
            }
        }

        void Begin(Camera source, Func<Camera, bool> callback)
        {
            frame = callback;
            view = GetComponent<Camera>();
            view.CopyFrom(source);
            view.enabled = false;
            view.rect = new Rect(0, 0, 1, 1);
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = Color.clear;
            Texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                { antiAliasing = 4 };
            view.targetTexture = Texture;
            Render();
            sender = OpenSender?.Invoke(gameObject, Texture) ?? throw new InvalidOperationException("No sender");
        }

        // Tolerates jitter without drifting away from the target rate.
        public static bool Due(double now, ref double next)
        {
            const double step = 1 / Rate;
            if (now < next - step * .25) return false;
            next = now - next > step ? now + step : next + step;
            return true;
        }

        void LateUpdate()
        {
            if (Texture && Due(Time.unscaledTimeAsDouble, ref next)) Render();
        }

        void Render()
        {
            if (frame(view))
            {
                view.Render();
                if (Opacity < 1) Dim();
            }
            else
            {
                var active = RenderTexture.active;
                RenderTexture.active = Texture;
                GL.Clear(false, true, Color.clear);
                RenderTexture.active = active;
            }
            Frames++;
        }

        // The outfit fade with an empty picture lowers color and alpha alike.
        void Dim()
        {
            if (!dim)
            {
                var shader = Shader.Find("Hidden/Konekeba/OutfitFade");
                // Without the shader, the avatar simply disappears at once.
                if (!shader || !shader.isSupported) return;
                dim = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, mainTexture = Texture2D.blackTexture };
            }
            dim.SetFloat("_Weight", 1 - Opacity);
            var active = RenderTexture.active;
            RenderTexture.active = Texture;
            for (int pass = 0; pass < dim.passCount; pass++)
            {
                dim.SetPass(pass);
                GL.Begin(GL.QUADS);
                GL.Vertex3(-1, -1, 0);
                GL.Vertex3(-1, 1, 0);
                GL.Vertex3(1, 1, 0);
                GL.Vertex3(1, -1, 0);
                GL.End();
            }
            RenderTexture.active = active;
        }

        public void Close()
        {
            Release();
            if (this) Destroy(gameObject);
        }

        void Release()
        {
            sender?.Dispose();
            sender = null;
            if (view) view.targetTexture = null;
            if (Texture) Destroy(Texture);
            Texture = null;
            if (dim) Destroy(dim);
        }

        void OnDestroy() => Release();
    }

    public partial class AvatarPreview
    {
        AvatarOutput output;
        OutputViewLink viewLink;
        OutputView outputView = OutputView.Default;
        bool viewFailed;
        protected virtual string ViewLinkName => OutputViewLink.Name;
        public bool Outputting => output && output.Texture;
        public AvatarOutput Output => output;
        // Only for the audience. The Game View, tracking and the sender go on.
        bool outputHidden;
        // 0 is hidden, 1 is shown.
        float outputShown = 1;
        double outputFaded;
        public bool OutputHidden => Outputting && outputHidden;
        // Stopped while hidden. The next output starts in view, which is worth saying beforehand.
        public bool OutputWasHidden => !Outputting && outputHidden;

        public void HideOutput(bool hide)
        {
            if (Outputting) outputHidden = hide;
        }

        void FadeOutput()
        {
            double now = FadeClock;
            outputShown = Mathf.MoveTowards(outputShown, outputHidden ? 0 : 1, Mathf.Max(0, (float)((now - outputFaded) / OutfitFade.Duration)));
            outputFaded = now;
            if (output) output.Opacity = Mathf.SmoothStep(0, 1, outputShown);
        }

        // Belongs to the preview, so changing models does not interrupt OBS.
        public bool StartOutput()
        {
            if (Outputting) return true;
            if (!isActiveAndEnabled || !AvatarOutput.Available) return false;
            try
            {
                // Always starts with the avatar in view.
                (outputHidden, outputShown, outputFaded) = (false, 1, FadeClock);
                output = AvatarOutput.Open(body, FrameOutput);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Output failed: " + ex.GetType().Name, this);
                return false;
            }
        }

        public void StopOutput()
        {
            if (output)
            {
                fade?.Forget(output.GetComponent<Camera>());
                output.Close();
            }
            output = null;
            viewLink?.Dispose();
            viewLink = null;
            viewFailed = false;
        }

        // Shared with the mouse in the output window. The Game View has its own framing.
        void ReadView()
        {
            try
            {
                if (viewLink == null)
                {
                    viewLink = OutputViewLink.Create(ViewLinkName);
                    // An open window keeps what it shows. A new one starts with the chosen framing.
                    if (!pushView && viewLink.Poll(out var shown)) outputView = shown;
                    else pushView |= daily.shot > 0;
                }
                if (pushView) viewLink.Write(outputView);
                else if (viewLink.Poll(out var next)) outputView = next;
                pushView = false;
            }
            catch (Exception ex)
            {
                // Keep sending with the last framing.
                if (!viewFailed) Debug.LogWarning("Output framing unavailable: " + ex.GetType().Name, this);
                viewFailed = true;
            }
        }

        bool FrameOutput(Camera camera)
        {
            FadeOutput();
            if (model == null) return false;
            ReadView();
            if (outputShown <= 0) return false;
            var layout = new PreviewLayout(AvatarOutput.Width, AvatarOutput.Height, BodySize);
            FrameBody(camera, layout, AvatarOutput.Height, outputView.zoom, outputView.Rotation,
                Quaternion.LookRotation(-front) * outputView.pan * layout.HalfHeight);
            fade?.Draw(camera);
            return true;
        }
    }
}
