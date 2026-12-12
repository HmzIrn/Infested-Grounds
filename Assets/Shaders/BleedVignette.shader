Shader "UI/BleedVignette"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0, 0, 1)
        _Intensity ("Intensity", Range(0, 1)) = 0.05
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; };
            fixed4 _Color;
            float _Intensity;

            v2f vert(appdata input)
            {
                v2f output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                return output;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                float2 distanceFromCenter = abs(input.uv - 0.5) * 2.0;
                float edge = max(distanceFromCenter.x, distanceFromCenter.y);
                float vignette = smoothstep(0.34, 1.0, edge) * _Intensity;
                return fixed4(_Color.rgb, vignette);
            }
            ENDCG
        }
    }
}
