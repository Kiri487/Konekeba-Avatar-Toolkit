// Changes the colors of a picture. Works on the stored values like paint programs do, not on light.
Shader "Hidden/Konekeba/Recolor"
{
    Properties { _MainTex ("Picture", 2D) = "white" {} }
    SubShader
    {
        Cull Off
        ZTest Always
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            // Hue in turns, saturation and brightness from -1 to 1.
            float4 _Shift;
            // Alpha is the strength.
            float4 _Dye;
            int _Blend;

            float3 ToHsv(float3 c)
            {
                float4 k = float4(0, -1.0 / 3, 2.0 / 3, -1);
                float4 p = lerp(float4(c.bg, k.wz), float4(c.gb, k.xy), step(c.b, c.g));
                float4 q = lerp(float4(p.xyw, c.r), float4(c.r, p.yzx), step(p.x, c.r));
                float d = q.x - min(q.w, q.y);
                return float3(abs(q.z + (q.w - q.y) / (6 * d + 1e-6)), d / (q.x + 1e-6), q.x);
            }

            float3 ToRgb(float3 c)
            {
                float3 p = abs(frac(c.xxx + float3(1, 2.0 / 3, 1.0 / 3)) * 6 - 3);
                return c.z * lerp(1, saturate(p - 1), c.y);
            }

            float Light(float3 c) { return dot(c, float3(.3, .59, .11)); }
            float Range(float3 c) { return max(c.r, max(c.g, c.b)) - min(c.r, min(c.g, c.b)); }

            // The same color with another lightness, kept inside what can be shown.
            float3 WithLight(float3 c, float light)
            {
                c += light - Light(c);
                float low = min(c.r, min(c.g, c.b)), high = max(c.r, max(c.g, c.b));
                if (low < 0) c = light + (c - light) * light / max(light - low, 1e-6);
                if (high > 1) c = light + (c - light) * (1 - light) / max(high - light, 1e-6);
                return c;
            }

            float3 WithRange(float3 c, float range)
            {
                float low = min(c.r, min(c.g, c.b));
                return (c - low) * range / max(Range(c), 1e-6);
            }

            float3 Burn(float3 c, float3 dye) { return c >= 1 ? 1 : 1 - min(1, (1 - c) / max(dye, 1e-6)); }
            float3 Dodge(float3 c, float3 dye) { return c <= 0 ? 0 : min(1, c / max(1 - dye, 1e-6)); }
            float3 Overlay(float3 c, float3 dye) { return lerp(2 * c * dye, 1 - 2 * (1 - c) * (1 - dye), step(.5, c)); }
            float3 Vivid(float3 c, float3 dye) { return dye <= .5 ? Burn(c, 2 * dye) : Dodge(c, 2 * dye - 1); }

            // The numbers of DyeBlend.
            float3 Blend(float3 c, float3 dye)
            {
                switch (_Blend)
                {
                    case 1: return 1 - (1 - c) * (1 - dye);
                    case 2: return Overlay(c, dye);
                    case 3: return c + 2 * dye - 1;
                    case 4: return dye;
                    case 5: return min(c, dye);
                    case 6: return Burn(c, dye);
                    case 7: return c + dye - 1;
                    case 8: return Light(c) <= Light(dye) ? c : dye;
                    case 9: return max(c, dye);
                    case 10: return Dodge(c, dye);
                    case 11: return c + dye;
                    case 12: return Light(c) >= Light(dye) ? c : dye;
                    case 13: return dye <= .5 ? 2 * c * dye + c * c * (1 - 2 * dye) : 2 * c * (1 - dye) + sqrt(max(c, 0)) * (2 * dye - 1);
                    case 14: return Overlay(dye, c);
                    case 15: return Vivid(c, dye);
                    case 16: return dye <= .5 ? min(c, 2 * dye) : max(c, 2 * dye - 1);
                    // Half a step of a stored color, since both were rounded.
                    case 17: return step(1 - .5 / 255, c + dye);
                    case 18: return abs(c - dye);
                    case 19: return c + dye - 2 * c * dye;
                    case 20: return c - dye;
                    case 21: return c <= 0 ? 0 : c / max(dye, 1e-6);
                    case 22: return WithLight(WithRange(dye, Range(c)), Light(c));
                    case 23: return WithLight(WithRange(c, Range(dye)), Light(c));
                    case 24: return WithLight(dye, Light(c));
                    case 25: return WithLight(c, Light(dye));
                    default: return c * dye;
                }
            }

            float4 frag(v2f_img i) : SV_Target
            {
                float4 pixel = tex2D(_MainTex, i.uv);
                float3 c = pixel.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                c = LinearToGammaSpace(c);
                #endif
                float3 hsv = ToHsv(c);
                hsv.x = frac(hsv.x + _Shift.x + 1);
                hsv.y = saturate(hsv.y * (1 + _Shift.y));
                c = ToRgb(hsv);
                // Black becomes gray, so that it can take a color.
                c = _Shift.z < 0 ? c * (1 + _Shift.z) : lerp(pow(max(c, 0), 1 / (1 + _Shift.z)), 1, _Shift.z * .5);
                c = lerp(c, saturate(Blend(c, _Dye.rgb)), _Dye.a);
                #ifndef UNITY_COLORSPACE_GAMMA
                c = GammaToLinearSpace(c);
                #endif
                return float4(c, pixel.a);
            }
            ENDCG
        }
    }
}
