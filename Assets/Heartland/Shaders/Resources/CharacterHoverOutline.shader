Shader "Heartland/CharacterHoverOutline"
{
    Properties
    {
        [HDR] _GlowColor("Glow Color", Color) = (0.25, 0.85, 1.0, 1.0)
        _OutlineWidth("Outline Width", Range(0.001, 0.05)) = 0.012
        _GlowIntensity("Outline Brightness", Range(0.2, 6.0)) = 2.0
        _PulseSpeed("Pulse Speed", Range(0.0, 10.0)) = 3.5
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+10"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "HoverOuterSilhouette"
            Tags { "LightMode" = "UniversalForward" }

            Cull Front
            ZWrite Off
            ZTest LEqual
            Offset 1, 1
            Blend SrcAlpha OneMinusSrcAlpha

            Stencil
            {
                Ref 32
                ReadMask 32
                Comp NotEqual
            }

            HLSLPROGRAM
            #pragma vertex vertOutline
            #pragma fragment fragOutline
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _GlowColor;
                float _OutlineWidth;
                float _GlowIntensity;
                float _PulseSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vertOutline(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                float pulse = 1.0 + 0.12 * sin(_Time.y * _PulseSpeed);
                posWS += normalWS * (_OutlineWidth * pulse);

                output.positionCS = TransformWorldToHClip(posWS);
                return output;
            }

            half4 fragOutline(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float pulse = 0.88 + 0.12 * sin(_Time.y * _PulseSpeed);
                half3 rgb = _GlowColor.rgb * (_GlowIntensity * pulse);
                return half4(rgb, _GlowColor.a);
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+10"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Cull Front
            ZWrite Off
            ZTest LEqual
            Offset 1, 1
            Blend SrcAlpha OneMinusSrcAlpha

            Stencil
            {
                Ref 32
                ReadMask 32
                Comp NotEqual
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _GlowColor;
            float _OutlineWidth;
            float _GlowIntensity;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 offset = normalize(v.normal) * _OutlineWidth;
                o.pos = UnityObjectToClipPos(v.vertex + float4(offset, 0));
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return fixed4(_GlowColor.rgb * _GlowIntensity, _GlowColor.a);
            }
            ENDCG
        }
    }
}
