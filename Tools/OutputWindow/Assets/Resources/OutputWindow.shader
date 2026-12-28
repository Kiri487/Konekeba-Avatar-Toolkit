Shader "Hidden/OutputWindow"
{
    Properties { _MainTex ("Image", 2D) = "black" {} }
    SubShader
    {
        Pass
        {
            ZWrite Off ZTest Always Cull Off Blend Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            // Received edges carry color times alpha. OBS expects the plain color.
            float4 frag(v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                return c.a > 0 ? float4(saturate(c.rgb / c.a), c.a) : 0;
            }
            ENDCG
        }
    }
}
