using UnityEngine;

namespace Studio
{
    [RequireComponent(typeof(Camera))]
    public sealed class Pattern : MonoBehaviour
    {
        Material material;
        Camera output;
        public RenderTexture Texture { get; private set; }
        public int Frame { get; private set; }

        void Awake()
        {
            output = GetComponent<Camera>();
            output.enabled = false;
            output.cullingMask = 0;
            output.clearFlags = CameraClearFlags.SolidColor;
            output.backgroundColor = Color.clear;
            output.allowHDR = output.allowMSAA = false;
            material = new Material(Resources.Load<Shader>("StudioPattern"));
        }

        public void Draw(int width, float left)
        {
            if (!Texture || Texture.width != width)
            {
                Release();
                Texture = new RenderTexture(width, width / 2, 16, RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
                Texture.Create();
                output.targetTexture = Texture;
            }
            material.SetFloat("_Frame", ++Frame & 65535);
            material.SetFloat("_Left", left);
            output.Render();
        }

        void OnRenderImage(RenderTexture source, RenderTexture destination)
            => Graphics.Blit(source, destination, material);

        public Color Pixel(float x, float y)
        {
            var old = RenderTexture.active;
            var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            try
            {
                RenderTexture.active = Texture;
                pixel.ReadPixels(new Rect((int)(Texture.width*x), (int)(Texture.height*y), 1, 1), 0, 0);
                return pixel.GetPixel(0, 0);
            }
            finally
            {
                RenderTexture.active = old;
                Destroy(pixel);
            }
        }

        void Release()
        {
            if (!Texture) return;
            if (output) output.targetTexture = null;
            Texture.Release();
            Destroy(Texture);
            Texture = null;
        }

        void OnDisable() => Release();
        void OnDestroy() => Destroy(material);
    }
}
