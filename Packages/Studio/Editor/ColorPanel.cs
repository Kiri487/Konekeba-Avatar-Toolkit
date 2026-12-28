using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using static Studio.Words;

namespace Studio.Validation
{
    // Other colors for the picture of a material, on every object that uses it or on one.
    public sealed partial class StudioWindow
    {
        // In the order and with the names of Photoshop. Dissolve is left out, since it only sprinkles pixels.
        static readonly (DyeBlend blend, string name)[] Blends =
        {
            (DyeBlend.Normal, "正常|混色"),
            (DyeBlend.Darken, "變暗"), (DyeBlend.Multiply, "色彩增值"), (DyeBlend.ColorBurn, "加深顏色"),
            (DyeBlend.LinearBurn, "線性加深"), (DyeBlend.DarkerColor, "顏色變暗"),
            (DyeBlend.Lighten, "變亮"), (DyeBlend.Screen, "濾色"), (DyeBlend.ColorDodge, "加亮顏色"),
            (DyeBlend.LinearDodge, "線性加亮"), (DyeBlend.LighterColor, "顏色變亮"),
            (DyeBlend.Overlay, "覆蓋"), (DyeBlend.SoftLight, "柔光"), (DyeBlend.HardLight, "實光"), (DyeBlend.VividLight, "強烈光源"),
            (DyeBlend.LinearLight, "線性光源"), (DyeBlend.PinLight, "小光源"), (DyeBlend.HardMix, "實色疊印混合"),
            (DyeBlend.Difference, "差異化"), (DyeBlend.Exclusion, "排除"), (DyeBlend.Subtract, "減去"), (DyeBlend.Divide, "分割"),
            (DyeBlend.Hue, "色相"), (DyeBlend.Saturation, "飽和度"), (DyeBlend.Color, "顏色"), (DyeBlend.Luminosity, "明度")
        };

        void BuildColor(VisualElement panel, MaterialSlot slot)
        {
            var part = openPart;
            var color = preview.ColorOf(slot, part);
            Level(T("色相"), "color-hue", -180, 180, color.hue, v => color.hue = v, T("轉換所有顏色，黑白灰除外。"));
            Level(T("鮮豔"), "color-saturation", -100, 100, color.saturation, v => color.saturation = v, "");
            Level(T("亮度"), "color-brightness", -100, 100, color.brightness, v => color.brightness = v, "");
            var dye = new ColorField(T("染色")) { name = "color-dye", showAlpha = false, value = color.dye };
            dye.AddToClassList("shape");
            panel.Add(dye);
            var blend = Choice(panel, T("模式"), "color-blend");
            blend.AddToClassList("shape");
            blend.choices = Blends.Select(b => T(b.name)).ToList();
            blend.SetValueWithoutNotify(T(Blends.First(b => b.blend == color.blend).name));
            blend.tooltip = T("淺色用色彩增值，深色用濾色。");
            var strength = Level(T("濃淡"), "color-strength", 0, 100, color.strength, v => color.strength = v, T("染色強度，0 為停用。"));
            dye.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                color.dye = e.newValue;
                Dye();
            });
            blend.RegisterValueChangedCallback(e =>
            {
                e.StopPropagation();
                color.blend = Blends.First(b => T(b.name) == e.newValue).blend;
                Send();
            });
            // A color that was picked should be seen at once.
            void Dye()
            {
                if (color.strength == 0)
                {
                    color.strength = 100;
                    strength.SetValueWithoutNotify(100);
                }
                Send();
            }

            void Send()
            {
                if (!Changing(slot)) return;
                if (preview.SetColor(slot, part, color)) Changed(slot, true);
                RefreshMaterials();
            }

            Slider Level(string title, string id, float from, float to, float value, Action<float> write, string tooltip)
            {
                var slider = new Slider(title, from, to) { name = id, showInputField = true, tooltip = tooltip };
                slider.SetValueWithoutNotify(value);
                slider.AddToClassList("shape");
                slider.RegisterValueChangedCallback(e =>
                {
                    e.StopPropagation();
                    // Text may leave the range before the slider corrects it.
                    write(Mathf.Round(Mathf.Clamp(e.newValue, from, to)));
                    Send();
                });
                panel.Add(slider);
                return slider;
            }
        }
    }
}
