Shader "ReBloom/Stage2 Stump HDR Outline"
{
    Properties
    {
        [HDR] _OutlineColor("HDR Outline", Color) = (4.4,8,0.64,1)
        _OutlineWidth("Outline Width", Range(0,10)) = 4
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+110" "RenderType"="Transparent" }
        Pass
        {
            Name "HDR Additive Outline"
            Cull Off
            ZTest LEqual
            ZWrite Off
            Blend SrcAlpha One, Zero One
            ColorMask RGB
            Stencil { Ref 1 Comp NotEqual }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _OutlineColor;
                float _OutlineWidth;
            CBUFFER_END
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float3 smoothNormal:TEXCOORD3; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS:SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 normalOS = any(input.smoothNormal) ? input.smoothNormal : input.normalOS;
                float3 positionVS = TransformWorldToView(TransformObjectToWorld(input.positionOS.xyz));
                float3 normalVS = normalize(TransformWorldToViewDir(TransformObjectToWorldNormal(normalOS)));
                output.positionCS = mul(UNITY_MATRIX_P, float4(positionVS + normalVS * -positionVS.z * _OutlineWidth / 1000.0, 1));
                return output;
            }
            float4 frag(Varyings input):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return _OutlineColor;
            }
            ENDHLSL
        }
    }
}
