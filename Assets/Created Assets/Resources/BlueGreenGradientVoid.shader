Shader "Arni/BlueGreenGradientVoid"
{
    Properties
    {
        _TopBlue("Zenith Deep Blue", Color) = (0.04, 0.16, 0.36, 1.0)
        _UpperBlue("Upper Ocean Blue", Color) = (0.08, 0.38, 0.68, 1.0)
        _HorizonTeal("Horizon Cyan-Teal", Color) = (0.08, 0.62, 0.56, 1.0)
        _LowerGreen("Lower Emerald Green", Color) = (0.05, 0.44, 0.32, 1.0)
        _BottomDeepGreen("Nadir Deep Teal", Color) = (0.02, 0.18, 0.20, 1.0)
        _SideAccentBlue("Side Cool Accent", Color) = (0.10, 0.46, 0.78, 1.0)
        _SideAccentGreen("Side Mint Accent", Color) = (0.11, 0.68, 0.48, 1.0)
        _SideBlendStrength("360 Azimuth Shimmer", Range(0.0, 0.5)) = 0.16
        _HorizonHeight("Horizon Offset", Range(-0.5, 0.5)) = -0.02
        _HorizonWidth("Horizon Blend Softness", Range(0.1, 1.5)) = 0.55
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode("Cull Mode (Front for Dome / Off for Skybox)", Float) = 1
        [Enum(Off, 0, On, 1)] _ZWrite("Write Depth (On blocks Skybox over Dome without changing Lighting)", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "BlueGreenVoidPass"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_CullMode]
            ZWrite [_ZWrite]
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _TopBlue;
                float4 _UpperBlue;
                float4 _HorizonTeal;
                float4 _LowerGreen;
                float4 _BottomDeepGreen;
                float4 _SideAccentBlue;
                float4 _SideAccentGreen;
                float _SideBlendStrength;
                float _HorizonHeight;
                float _HorizonWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirOS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.dirOS = input.positionOS.xyz;
                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(posWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 dir = normalize(input.dirOS);
                float y = clamp(dir.y - _HorizonHeight, -1.0, 1.0);

                // Smooth 5-stop vertical gradient across Zenith -> Upper Blue -> Horizon Teal -> Lower Green -> Nadir.
                float upperT = saturate(y / max(0.05, _HorizonWidth));
                float skyHighT = saturate((y - _HorizonWidth * 0.45) / max(0.05, 1.0 - _HorizonWidth * 0.45));
                half3 upperCol = lerp(_HorizonTeal.rgb, _UpperBlue.rgb, smoothstep(0.0, 1.0, upperT));
                upperCol = lerp(upperCol, _TopBlue.rgb, smoothstep(0.0, 1.0, skyHighT));

                float lowerT = saturate((-y) / max(0.05, _HorizonWidth));
                float groundDeepT = saturate(((-y) - _HorizonWidth * 0.45) / max(0.05, 1.0 - _HorizonWidth * 0.45));
                half3 lowerCol = lerp(_HorizonTeal.rgb, _LowerGreen.rgb, smoothstep(0.0, 1.0, lowerT));
                lowerCol = lerp(lowerCol, _BottomDeepGreen.rgb, smoothstep(0.0, 1.0, groundDeepT));

                float hemi = smoothstep(-0.08, 0.08, y);
                half3 baseGrad = lerp(lowerCol, upperCol, hemi);

                // Seamless 360-degree azimuth accent (no UV seam) so turning in VR feels expansive.
                float horizWeight = 1.0 - saturate(abs(y) * 1.15);
                float azim = 0.5 + 0.5 * dir.x;
                half3 sideTint = lerp(_SideAccentGreen.rgb, _SideAccentBlue.rgb, smoothstep(0.0, 1.0, azim));
                half3 finalRgb = lerp(baseGrad, sideTint, horizWeight * _SideBlendStrength);

                return half4(finalRgb, 1.0);
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Cull [_CullMode]
            ZWrite [_ZWrite]

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _TopBlue;
            float4 _UpperBlue;
            float4 _HorizonTeal;
            float4 _LowerGreen;
            float4 _BottomDeepGreen;
            float4 _SideAccentBlue;
            float4 _SideAccentGreen;
            float _SideBlendStrength;
            float _HorizonHeight;
            float _HorizonWidth;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dirOS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.dirOS = v.vertex.xyz;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 dir = normalize(i.dirOS);
                float y = clamp(dir.y - _HorizonHeight, -1.0, 1.0);

                float upperT = saturate(y / max(0.05, _HorizonWidth));
                float skyHighT = saturate((y - _HorizonWidth * 0.45) / max(0.05, 1.0 - _HorizonWidth * 0.45));
                fixed3 upperCol = lerp(_HorizonTeal.rgb, _UpperBlue.rgb, smoothstep(0.0, 1.0, upperT));
                upperCol = lerp(upperCol, _TopBlue.rgb, smoothstep(0.0, 1.0, skyHighT));

                float lowerT = saturate((-y) / max(0.05, _HorizonWidth));
                float groundDeepT = saturate(((-y) - _HorizonWidth * 0.45) / max(0.05, 1.0 - _HorizonWidth * 0.45));
                fixed3 lowerCol = lerp(_HorizonTeal.rgb, _LowerGreen.rgb, smoothstep(0.0, 1.0, lowerT));
                lowerCol = lerp(lowerCol, _BottomDeepGreen.rgb, smoothstep(0.0, 1.0, groundDeepT));

                fixed3 baseGrad = lerp(lowerCol, upperCol, smoothstep(-0.08, 0.08, y));
                float horizWeight = 1.0 - saturate(abs(y) * 1.15);
                fixed3 sideTint = lerp(_SideAccentGreen.rgb, _SideAccentBlue.rgb, smoothstep(0.0, 1.0, 0.5 + 0.5 * dir.x));
                return fixed4(lerp(baseGrad, sideTint, horizWeight * _SideBlendStrength), 1.0);
            }
            ENDCG
        }
    }
}
