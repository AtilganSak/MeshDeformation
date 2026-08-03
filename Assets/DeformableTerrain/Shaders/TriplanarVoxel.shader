Shader "DeformableTerrain/TriplanarVoxel"
{
    // Triplanar terrain shader for marching-cubes meshes (no UV unwrap needed).
    // Texture is chosen by WORLD HEIGHT: each layer = one Texture2DArray slice, blended
    // into the next over _TransitionBand. Feed _LayerHeights/_LayerCount from TerrainLayers.
    // ponytail: albedo-only triplanar + constant smoothness/metallic. Add a normal-map
    // array with whiteout blending when you need surface detail.
    Properties
    {
        _AlbedoArray ("Albedo Array", 2DArray) = "" {}
        _Tiling ("World Tiling", Float) = 0.2
        _BlendSharpness ("Triplanar Sharpness", Range(1,16)) = 4
        _TransitionBand ("Layer Transition Band", Float) = 2.0
        _Smoothness ("Smoothness", Range(0,1)) = 0.2
        _Metallic ("Metallic", Range(0,1)) = 0.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        LOD 200

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D_ARRAY(_AlbedoArray);
            SAMPLER(sampler_AlbedoArray);

            #define MAX_LAYERS 8

            CBUFFER_START(UnityPerMaterial)
                float _Tiling;
                float _BlendSharpness;
                float _TransitionBand;
                float _Smoothness;
                float _Metallic;
                int _LayerCount;
                float _LayerHeights[MAX_LAYERS]; // boundary Y to blend INTO layer i (i>=1)
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0; // x = material id
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float  matId      : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs n = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.normalWS = n.normalWS;
                OUT.matId = IN.uv.x;
                OUT.fogFactor = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            float3 SampleTriplanar(float3 wpos, float3 blend, float idx)
            {
                float2 uvX = wpos.zy * _Tiling;
                float2 uvY = wpos.xz * _Tiling;
                float2 uvZ = wpos.xy * _Tiling;
                float3 cx = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, uvX, idx).rgb;
                float3 cy = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, uvY, idx).rgb;
                float3 cz = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, uvZ, idx).rgb;
                return cx * blend.x + cy * blend.y + cz * blend.z;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 nrm = normalize(IN.normalWS);
                float3 blend = pow(abs(nrm), _BlendSharpness);
                blend /= max(dot(blend, 1.0), 1e-4);

                // height-based layering: start at deepest layer, blend into each higher
                // layer as world Y crosses its boundary (smoothstep = soft transition)
                float y = IN.positionWS.y;
                float3 albedo = SampleTriplanar(IN.positionWS, blend, 0);
                [loop] for (int li = 1; li < _LayerCount; li++)
                {
                    float t = smoothstep(_LayerHeights[li] - _TransitionBand,
                                         _LayerHeights[li] + _TransitionBand, y);
                    albedo = lerp(albedo, SampleTriplanar(IN.positionWS, blend, li), t);
                }

                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo;
                s.metallic = _Metallic;
                s.smoothness = _Smoothness;
                s.occlusion = 1.0;
                s.alpha = 1.0;

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalWS = nrm;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = IN.fogFactor;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                half4 color = UniversalFragmentPBR(inputData, s);
                color.rgb = MixFog(color.rgb, IN.fogFactor);
                return color;
            }
            ENDHLSL
        }

        // Shadow casting
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0

            HLSLPROGRAM
            #pragma vertex shadowVert
            #pragma fragment shadowFrag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct V { float4 positionCS : SV_POSITION; };

            V shadowVert(A IN)
            {
                V OUT;
                float3 wpos = TransformObjectToWorld(IN.positionOS.xyz);
                float3 wnrm = TransformObjectToWorldNormal(IN.normalOS);
                float4 cs = TransformWorldToHClip(ApplyShadowBias(wpos, wnrm, _LightDirection));
                #if UNITY_REVERSED_Z
                    cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                OUT.positionCS = cs;
                return OUT;
            }

            half4 shadowFrag(V IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
