Shader "GhostParty/WallOcclusionTransparent"
{
    Properties
    {
        _MainTex ("Wall Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 0.3)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        [Header(Emission)]
        [Toggle(_GHOST_EMISSION)] _GhostEmissionEnabled ("Emission", Float) = 0
        [HDR] _GhostEmissionColor ("Emission Color", Color) = (0.4, 0.4, 0.4, 1)
        [NoScaleOffset] _GhostEmissionMap ("Emission Mask", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            sampler2D _MainTex;
            sampler2D _GhostEmissionMap;
            float4 _MainTex_ST;
            fixed4 _Color;
            half _Cutoff;
            half _GhostEmissionEnabled;
            half4 _GhostEmissionColor;

            v2f vert(appdata input)
            {
                v2f output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                fixed4 wall = tex2D(_MainTex, input.uv) * _Color;
                clip(wall.a - _Cutoff * _Color.a);
                wall.rgb += tex2D(_GhostEmissionMap, input.uv).rgb *
                    _GhostEmissionColor.rgb * step(0.5h, _GhostEmissionEnabled);
                return wall;
            }
            ENDCG
        }
    }
    Fallback Off
}
