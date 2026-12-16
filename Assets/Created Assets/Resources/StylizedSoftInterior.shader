Shader "Arni/StylizedSoftInterior"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)

        [Header(Normal Map)]
        [NoScaleOffset] _BumpMap("Normal Map", 2D) = "bump" {}
        _BumpScale("Normal Scale", Range(0, 2)) = 0.75

        [Header(Soft Stylized Shading)]
        _LightWrap("Light Wrap (Softens Low-Poly Corners)", Range(0, 1)) = 0.62
        _ShadowThreshold("Shadow Threshold", Range(0, 1)) = 0.42
        _ShadowSoftness("Shadow Ramp Softness", Range(0.02, 1)) = 0.55
        _RampInfluence("Soft Ramp Blend", Range(0, 1)) = 0.45
        _UpwardNormalBias("Soft Upward Bounce Bias", Range(0, 0.5)) = 0.14
        _ReceiveShadowStrength("Directional Shadow Strength", Range(0, 1)) = 0.65

        [Header(Warm Shadows and Indirect Bounce)]
        _ShadowTint("Shadow Tint", Color) = (0.76, 0.71, 0.80, 1)
        _ShadowTintStrength("Shadow Tint Blend", Range(0, 1)) = 0.55
        _BounceTopColor("Sky / Ceiling Bounce Color", Color) = (1.0, 0.96, 0.90, 1)
        _BounceBottomColor("Floor Warm Bounce Color", Color) = (0.94, 0.80, 0.72, 1)
        _BounceStrength("Trilight Bounce Strength", Range(0, 1.5)) = 0.26
        _AmbientBoost("Ambient Fill Boost", Range(0, 1.5)) = 0.05

        [Header(Anti Plastic Satin Finish)]
        _Smoothness("Smoothness", Range(0, 1)) = 0.16
        _MatteSoftness("Anti-Plastic Matte Factor", Range(0, 1)) = 0.82
        _SpecularColor("Warm Specular Tint", Color) = (1.0, 0.95, 0.88, 1)
        _SpecularStrength("Soft Sheen Strength", Range(0, 1)) = 0.18

        [Header(Edge Softening and Rim)]
        _EdgeHighlightColor("Bevel Edge Lift Color", Color) = (1.0, 0.96, 0.90, 1)
        _EdgeSoftenStrength("Procedural Edge Softening", Range(0, 1)) = 0.24
        _RimColor("Soft Room Rim Color", Color) = (1.0, 0.93, 0.84, 1)
        _RimStrength("Soft Rim Strength", Range(0, 1)) = 0.18
        _RimPower("Soft Rim Falloff", Range(1, 8)) = 3.2

        [Header(Emission)]
        [HDR] _EmissionColor("Emission Color", Color) = (0, 0, 0, 1)
        [NoScaleOffset] _EmissionMap("Emission Map", 2D) = "white" {}
        _UseEmissionMap("Use Emission Map", Float) = 0

        [HideInInspector] _Cutoff("Alpha Cutoff", Range(0, 1)) = 0.5
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }
        LOD 200

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _BumpScale;
            half _LightWrap;
            half _ShadowThreshold;
            half _ShadowSoftness;
            half _RampInfluence;
            half _UpwardNormalBias;
            half _ReceiveShadowStrength;
            half4 _ShadowTint;
            half _ShadowTintStrength;
            half4 _BounceTopColor;
            half4 _BounceBottomColor;
            half _BounceStrength;
            half _AmbientBoost;
            half _Smoothness;
            half _MatteSoftness;
            half4 _SpecularColor;
            half _SpecularStrength;
            half4 _EdgeHighlightColor;
            half _EdgeSoftenStrength;
            half4 _RimColor;
            half _RimStrength;
            half _RimPower;
            half4 _EmissionColor;
            half _UseEmissionMap;
            half _Cutoff;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_EmissionMap);
            SAMPLER(sampler_EmissionMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                float2 lightmapUV : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float4 tangentWS : TEXCOORD3;
                float fogCoord : TEXCOORD4;
                DECLARE_LIGHTMAP_OR_SH(lightmapUV, vertexSH, 5);
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionHCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = NormalizeNormalPerVertex(normInputs.normalWS);
                output.tangentWS = float4(normInputs.tangentWS, input.tangentOS.w);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fogCoord = ComputeFogFactor(posInputs.positionCS.z);

                OUTPUT_LIGHTMAP_UV(input.lightmapUV, unity_LightmapST, output.lightmapUV);
                OUTPUT_SH(output.normalWS, output.vertexSH);
                return output;
            }

            half3 ComputeStylizedLightContribution(
                Light light,
                half3 shadedNormalWS,
                half3 viewDirWS,
                half3 albedo,
                bool isMainLight)
            {
                half rawNdotL = dot(shadedNormalWS, light.direction);
                half wrap = saturate(_LightWrap);
                half wrappedNdotL = saturate((rawNdotL + wrap) / (1.0h + wrap));

                half halfSoft = max(_ShadowSoftness * 0.5h, 0.01h);
                half ramped = smoothstep(_ShadowThreshold - halfSoft, _ShadowThreshold + halfSoft, wrappedNdotL);
                half diffuseTerm = lerp(wrappedNdotL, ramped, _RampInfluence);

                half shadowAtten = lerp(1.0h, light.shadowAttenuation, _ReceiveShadowStrength);
                half attenuation = light.distanceAttenuation * shadowAtten;
                half litAmount = diffuseTerm * attenuation;

                // Tint shadow falloff warmly on the main light so faces stay cohesive instead of turning grey.
                half3 lightTint = isMainLight
                    ? lerp(lerp(half3(1.0h, 1.0h, 1.0h), _ShadowTint.rgb, _ShadowTintStrength), half3(1.0h, 1.0h, 1.0h), litAmount)
                    : half3(1.0h, 1.0h, 1.0h);

                half3 diffuse = albedo * light.color * (isMainLight ? lightTint * lerp(0.18h, 1.0h, litAmount) : litAmount);

                // Wide satin sheen instead of harsh plastic GGX highlight.
                half3 halfVec = SafeNormalize(light.direction + viewDirWS);
                half NdotH = saturate(dot(shadedNormalWS, halfVec));
                half effectiveSmoothness = saturate(_Smoothness * (1.0h - _MatteSoftness * 0.65h));
                half specPower = exp2(lerp(1.8h, 5.2h, effectiveSmoothness));
                half sheen = pow(NdotH, specPower) * _SpecularStrength * (1.0h - _MatteSoftness * 0.75h);
                half3 specular = _SpecularColor.rgb * light.color * sheen * attenuation * smoothstep(0.05h, 0.55h, wrappedNdotL);

                return diffuse + specular;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 albedo = baseSample.rgb * _BaseColor.rgb;

                half3 geomNormalWS = normalize(input.normalWS);
                half3 bitangentWS = cross(geomNormalWS, input.tangentWS.xyz) * input.tangentWS.w;
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                half3 normalWS = normalize(
                    normalTS.x * input.tangentWS.xyz +
                    normalTS.y * bitangentWS +
                    normalTS.z * geomNormalWS);

                // Gentle upward bounce tilt reduces dark vertical cliffs across low-poly right-angle seams.
                half3 shadedNormalWS = normalize(lerp(normalWS, normalize(normalWS + half3(0.0h, 0.35h, 0.0h)), _UpwardNormalBias));
                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // Shadow coordinate for main light cascades.
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #else
                    float4 shadowCoord = float4(0, 0, 0, 0);
                #endif

                Light mainLight = GetMainLight(shadowCoord);
                half3 directLighting = ComputeStylizedLightContribution(mainLight, shadedNormalWS, viewDirWS, albedo, true);

                // Support URP Additional Lights & Forward+ cleanly.
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = input.positionWS;
                    inputData.normalWS = shadedNormalWS;
                    inputData.viewDirectionWS = viewDirWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionHCS);

                    uint pixelLightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light addLight = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                        directLighting += ComputeStylizedLightContribution(addLight, shadedNormalWS, viewDirWS, albedo, false);
                    LIGHT_LOOP_END
                #endif

                // Indirect baked SH/Lightmap + warm ceiling/floor bounce.
                half3 bakedGI = SAMPLE_GI(input.lightmapUV, input.vertexSH, shadedNormalWS);
                half hemiT = shadedNormalWS.y * 0.5h + 0.5h;
                half3 trilightBounce = lerp(_BounceBottomColor.rgb, _BounceTopColor.rgb, hemiT) * _BounceStrength;
                half3 ambientLighting = albedo * (bakedGI * (1.0h + _AmbientBoost) + trilightBounce);

                // Subtle soft rim glow so round characters and kitchen props share soft silhouette readability.
                half fresnel = pow(1.0h - saturate(dot(shadedNormalWS, viewDirWS)), _RimPower);
                half3 rim = _RimColor.rgb * fresnel * _RimStrength * albedo;

                // Subtle screen-space derivative bevel lift softly bridges hard geometric creases.
                float3 dNdx = ddx(geomNormalWS);
                float3 dNdy = ddy(geomNormalWS);
                half normalChange = saturate((length(dNdx) + length(dNdy)) * 0.75h);
                half edgeSoftMask = smoothstep(0.06h, 0.70h, normalChange) * 0.22h * _EdgeSoftenStrength;
                half3 edgeSoftLift = _EdgeHighlightColor.rgb * albedo * edgeSoftMask;

                half3 emission = _EmissionColor.rgb;
                if (_UseEmissionMap > 0.5h)
                {
                    emission *= SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb;
                }

                half3 finalColor = directLighting + ambientLighting + rim + edgeSoftLift + emission;
                finalColor = MixFog(finalColor, input.fogCoord);

                return half4(finalColor, baseSample.a * _BaseColor.a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            ShadowVaryings ShadowVert(ShadowAttributes input)
            {
                ShadowVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.positionCS = positionCS;
                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return 0;
            }
            ENDHLSL
        }
    }
}
