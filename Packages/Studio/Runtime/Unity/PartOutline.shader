// Outlines one part of the avatar in the Game View. The first pass marks its area,
// the second draws shifted copies everywhere else, each pixel only once.
Shader "Hidden/Konekeba/PartOutline"
{
    SubShader
    {
        Cull Off
        ZTest Always
        ZWrite Off

        CGINCLUDE
        #include "UnityCG.cginc"
        float2 _Shift;

        // Two and a half pixels on small views, a little more on large ones.
        float LineWidth() { return max(2.5, _ScreenParams.y / 450); }

        float4 area(float4 vertex : POSITION) : SV_POSITION { return UnityObjectToClipPos(vertex); }

        // Shifting the whole shape gives an even line on open cloth edges too, where normals do not point outward.
        float4 moved(float4 vertex : POSITION) : SV_POSITION
        {
            float4 pos = UnityObjectToClipPos(vertex);
            pos.xy += _Shift * LineWidth() * 2 / _ScreenParams.xy * pos.w;
            return pos;
        }

        // Moving dashes like the selection border of an image editor. The dark gaps keep it visible on white.
        fixed4 dashes(float4 pixel : SV_POSITION) : SV_Target
        {
            float along = frac((pixel.x + pixel.y) / (LineWidth() * 6) - _Time.y * 1.2);
            return along < .55 ? fixed4(1, 1, 1, .65) : fixed4(.08, .09, .11, .4);
        }
        ENDCG

        Pass
        {
            // The highest bit is rarely used by avatar shaders.
            Stencil { Ref 128 ReadMask 128 WriteMask 128 Comp Always Pass Replace }
            ColorMask 0
            CGPROGRAM
            #pragma vertex area
            #pragma fragment dashes
            ENDCG
        }

        Pass
        {
            Stencil { Ref 128 ReadMask 128 WriteMask 128 Comp NotEqual Pass Replace }
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex moved
            #pragma fragment dashes
            ENDCG
        }
    }
}
