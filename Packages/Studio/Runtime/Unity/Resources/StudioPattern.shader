Shader "Hidden/StudioPattern"
{
    Properties { _Frame ("Frame", Float) = 0
                 _Left ("Left", Float) = 0 }
    SubShader
    {
        Pass
        {
            ZWrite Off ZTest Always Cull Off Blend Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            float _Frame, _Left;
            float4 frag(v2f_img i) : SV_Target
            {
                float2 p = i.uv;
                if (p.y < .2)
                {
                    float bit = floor(p.x * 16);
                    return float4(1,1,1,1) * fmod(floor(_Frame / exp2(bit)), 2);
                }
                if (p.y > .75)
                {
                    float height = p.x < .5 ? 1 - _Left : .7;
                    return abs(frac(p.x*2)-.5)<.25 && abs(p.y-.875)<height*.1
                        ? float4(1,1,1,1) : 0;
                }
                if (p.x < .2) return 0;
                if (p.x < .4) return float4(1,0,0,1);
                if (p.x < .6) return float4(0,1,0,.5);
                return float4(0,0,1,saturate((1-p.x)*2.5));
            }
            ENDCG
        }
    }
}
