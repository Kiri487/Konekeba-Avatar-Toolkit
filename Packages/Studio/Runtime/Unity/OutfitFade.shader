// Lays the picture from before an outfit change over the current one. All passes keep
// color times alpha intact, so soft edges stay correct over a transparent background.
Shader "Hidden/Konekeba/OutfitFade"
{
    Properties { _MainTex ("Before", 2D) = "black" {} }
    SubShader
    {
        Cull Off
        ZTest Always
        ZWrite Off

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float _Weight;

        struct Corner { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

        Corner vert(float4 vertex : POSITION)
        {
            Corner o;
            o.pos = float4(vertex.xy, UNITY_NEAR_CLIP_VALUE, 1);
            o.uv = vertex.xy * .5 + .5;
            // Textures are upside down compared with the screen.
            if (_ProjectionParams.x < 0) o.uv.y = 1 - o.uv.y;
            return o;
        }

        float4 color(Corner i) : SV_Target { return float4(tex2D(_MainTex, i.uv).rgb, _Weight); }
        float4 keep(Corner i) : SV_Target { return _Weight; }
        float4 add(Corner i) : SV_Target { return tex2D(_MainTex, i.uv).a * _Weight; }
        ENDCG

        Pass
        {
            ColorMask RGB
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment color
            ENDCG
        }
        Pass
        {
            ColorMask A
            Blend Zero OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment keep
            ENDCG
        }
        Pass
        {
            ColorMask A
            Blend One One
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment add
            ENDCG
        }
    }
}
