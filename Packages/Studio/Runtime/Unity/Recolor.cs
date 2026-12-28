using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Studio.Validation
{
    // How a dye mixes with the picture below, as in paint programs. The numbers are stored and known to the
    // shader, so new ones go to the end.
    public enum DyeBlend
    {
        Multiply, Screen, Overlay, LinearLight, Normal, Darken, ColorBurn, LinearBurn, DarkerColor, Lighten, ColorDodge,
        LinearDodge, LighterColor, SoftLight, HardLight, VividLight, PinLight, HardMix, Difference, Exclusion, Subtract,
        Divide, Hue, Saturation, Color, Luminosity
    }

    // Other colors for a picture. The picture itself stays as it is.
    [Serializable]
    public sealed class Recolor
    {
        // Without any difference this still says that one object keeps its colors while the others change.
        public bool on;
        // Degrees, then percent.
        public float hue, saturation, brightness, strength;
        public Color32 dye = new Color32(255, 255, 255, 255);
        public DyeBlend blend;

        public bool Plain => hue == 0 && saturation == 0 && brightness == 0 && strength == 0;

        public Recolor Copy() => (Recolor)MemberwiseClone();

        public string Id => !on || Plain ? "" : string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:x2}{5:x2}{6:x2},{7}",
            hue, saturation, brightness, strength, dye.r, dye.g, dye.b, (int)blend);

        internal bool Valid() => Mathf.Abs(hue) <= 180 && Mathf.Abs(saturation) <= 100 && Mathf.Abs(brightness) <= 100 &&
            strength >= 0 && strength <= 100 && Enum.IsDefined(typeof(DyeBlend), blend);

        // Every painted picture and the one it was made from.
        static readonly Dictionary<Texture, Texture> sources = new Dictionary<Texture, Texture>();
        static Material brush;

        // The picture below the colors, or null for pictures that were not made here.
        public static Texture Source(Texture picture) => picture && sources.TryGetValue(picture, out var source) ? source : null;

        // Null without the shader. The original then stays visible.
        public RenderTexture Paint(Texture picture)
        {
            if (!brush)
            {
                var shader = Shader.Find("Hidden/Konekeba/Recolor");
                if (!shader || !shader.isSupported) return null;
                brush = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            // Dragging a slider paints many times, so the memory is used again.
            var result = RenderTexture.GetTemporary(new RenderTextureDescriptor(picture.width, picture.height, RenderTextureFormat.ARGB32, 0)
                { sRGB = true, useMipMap = true, autoGenerateMips = true });
            result.name = picture.name;
            result.wrapModeU = picture.wrapModeU;
            result.wrapModeV = picture.wrapModeV;
            result.filterMode = picture.filterMode;
            result.anisoLevel = picture.anisoLevel;
            brush.SetVector("_Shift", new Vector4(hue / 360, saturation / 100, brightness / 100));
            // Vectors are passed as they are, colors would be converted.
            brush.SetVector("_Dye", new Vector4(dye.r / 255f, dye.g / 255f, dye.b / 255f, strength / 100));
            brush.SetInt("_Blend", (int)blend);
            var active = RenderTexture.active;
            Graphics.Blit(picture, result, brush);
            RenderTexture.active = active;
            sources[result] = picture;
            return result;
        }

        public static void Release(RenderTexture picture)
        {
            sources.Remove(picture);
            RenderTexture.ReleaseTemporary(picture);
        }
    }
}
