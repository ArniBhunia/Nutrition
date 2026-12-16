Shader "Arni/BlueGreenStudioFloor"
{
    Properties
    {
        _InnerColor("Inner Floor Color", Color) = (0.06, 0.22, 0.28, 0.94)
        _OuterColor("Outer Blend Color", Color) = (0.04, 0.34, 0.30, 0.0)
        _GridColor("Subtle Grid Color", Color) = (0.18, 0.68, 0.62, 0.30)
        _RingColor("Distance Ring Accent", Color) = (0.24, 0.78, 0.86, 0.45)
        _FloorRadius("Disc World Radius", Float) = 12.0
        _GridSpacing("Grid Cell Meters", Float) = 1.0
        _RingSpacing("Ring Spacing Meters", Float) = 2.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-100"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "StudioFloorPass"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _InnerColor;
                float4 _OuterColor;
                float4 _GridColor;
                float4 _RingColor;
                float _FloorRadius;
                float _GridSpacing;
                float _RingSpacing;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 posWS : TEXCOORD0;
                float3 localPlane : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                output.posWS = posWS;
                float3 centerWS = TransformObjectToWorld(float3(0, 0, 0));
                output.localPlane = posWS - centerWS;
                output.positionCS = TransformWorldToHClip(posWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 p = input.localPlane.xz;
                float dist = length(p);
                float radiusNorm = saturate(dist / max(0.5, _FloorRadius));
                float edgeFade = 1.0 - smoothstep(0.45, 0.98, radiusNorm);
                if (edgeFade <= 0.002) discard;

                // Anti-aliased square grid in world meters (zero VR shimmer).
                float2 gridCoord = p / max(0.1, _GridSpacing);
                float2 gridDeriv = fwidth(gridCoord);
                float2 gridDist = abs(frac(gridCoord - 0.5) - 0.5) / max(gridDeriv, 0.0001);
                float gridLine = 1.0 - saturate(min(gridDist.x, gridDist.y));

                // Anti-aliased concentric orientation rings.
                float ringCoord = dist / max(0.25, _RingSpacing);
                float ringDeriv = fwidth(ringCoord);
                float ringDist = abs(frac(ringCoord - 0.5) - 0.5) / max(ringDeriv, 0.0001);
                float ringLine = 1.0 - saturate(ringDist);

                half3 col = lerp(_InnerColor.rgb, _OuterColor.rgb, radiusNorm);
                col = lerp(col, _GridColor.rgb, gridLine * _GridColor.a * (1.0 - radiusNorm * 0.65));
                col = lerp(col, _RingColor.rgb, ringLine * _RingColor.a * (1.0 - radiusNorm * 0.45));

                float alpha = lerp(_InnerColor.a, _OuterColor.a, radiusNorm) * edgeFade;
                alpha = saturate(alpha + (gridLine * 0.14 + ringLine * 0.22) * edgeFade);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent-100"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Cull Off
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _InnerColor;
            float4 _OuterColor;
            float4 _GridColor;
            float4 _RingColor;
            float _FloorRadius;
            float _GridSpacing;
            float _RingSpacing;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 localPlane : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posWS = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 centerWS = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                o.localPlane = posWS - centerWS;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = i.localPlane.xz;
                float dist = length(p);
                float radiusNorm = saturate(dist / max(0.5, _FloorRadius));
                float edgeFade = 1.0 - smoothstep(0.45, 0.98, radiusNorm);
                if (edgeFade <= 0.002) discard;

                float2 gridCoord = p / max(0.1, _GridSpacing);
                float2 gridDeriv = fwidth(gridCoord);
                float2 gridDist = abs(frac(gridCoord - 0.5) - 0.5) / max(gridDeriv, 0.0001);
                float gridLine = 1.0 - saturate(min(gridDist.x, gridDist.y));

                float ringCoord = dist / max(0.25, _RingSpacing);
                float ringDeriv = fwidth(ringCoord);
                float ringDist = abs(frac(ringCoord - 0.5) - 0.5) / max(ringDeriv, 0.0001);
                float ringLine = 1.0 - saturate(ringDist);

                fixed3 col = lerp(_InnerColor.rgb, _OuterColor.rgb, radiusNorm);
                col = lerp(col, _GridColor.rgb, gridLine * _GridColor.a * (1.0 - radiusNorm * 0.65));
                col = lerp(col, _RingColor.rgb, ringLine * _RingColor.a * (1.0 - radiusNorm * 0.45));

                float alpha = lerp(_InnerColor.a, _OuterColor.a, radiusNorm) * edgeFade;
                alpha = saturate(alpha + (gridLine * 0.14 + ringLine * 0.22) * edgeFade);
                return fixed4(col, alpha);
            }
            ENDCG
        }
    }
}
