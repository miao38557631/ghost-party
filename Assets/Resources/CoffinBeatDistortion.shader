Shader "Hidden/GhostParty/CoffinBeatDistortion"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Warp ("Warp", Float) = 0
        _Chromatic ("Chromatic Offset", Float) = 0
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Warp;
            float _Chromatic;

            fixed4 frag(v2f_img input) : SV_Target
            {
                float2 fromCenter = input.uv - 0.5;
                float2 uv = saturate(input.uv + fromCenter * dot(fromCenter, fromCenter) * _Warp);
                float2 split = fromCenter * _Chromatic;
                fixed r = tex2D(_MainTex, saturate(uv + split)).r;
                fixed g = tex2D(_MainTex, uv).g;
                fixed b = tex2D(_MainTex, saturate(uv - split)).b;
                return fixed4(r, g, b, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
