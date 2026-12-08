// The wooden pieces: a slab of wood with the mural on its front (the mesh's second UV tells them apart: x = 1 on wood).
// Lit by URP's PBR lighting, with:
// - solid wood: the grain is worked out in 3D from the piece's own position (mural metres, so it travels with the
//   piece and turns with it), as if every piece were cut from one panel of planks glued side by side with their fibres
//   running up the mural. Growth rings are cylinders round each plank's pith (behind the panel); the fibres are fine
//   noise stretched along them. A face across the fibres (a piece's top and bottom edges) shows end grain: ring arcs,
//   pores as dots, darker; a face along them (its left and right edges) shows long grain: stripes along the edge; any
//   slanted edge shows the mix in between,
// - _Placed: the wood is flat matte white instead (a correctly placed piece's edges),
// - seams: the front darkens in a thin line along the outline (the texture's alpha is the distance to it, 0 to
//   PieceArt.SeamReach), so the cuts between pieces show until a finished section's seamless picture covers them,
// - the band's gilt frame (second UV x = 2, FrameArt): textures shared by every piece (_FrameColor, _FrameNormal,
//   _FrameArm: occlusion, roughness, metallic; set globally), its normal map in the mesh's tangent frame; flat where
//   the second UV's y is 1 (its ends and back: no normal map),
// - a glow for effects, a highlight (the whole piece tinted toward _Highlight.rgb by _Highlight.a),
Shader "StickerGame/Piece"
{
    Properties
    {
        _BaseMap ("Front", 2D) = "white" {}
        _Smoothness ("Front smoothness", Range(0, 1)) = 0.3
        _Glow ("Glow", Range(0, 2)) = 0
        _Highlight ("Highlight (rgb, strength in a)", Color) = (1, 0.2, 0.15, 0)
        _Placed ("Placed (white edges)", Range(0, 1)) = 0
        _WoodOffset ("Wood offset along the strip (m)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_FrameColor);
        SAMPLER(sampler_FrameColor);
        TEXTURE2D(_FrameNormal);
        TEXTURE2D(_FrameArm);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half _Smoothness;
            half _Glow;
            half4 _Highlight;
            half _Placed;
            float _WoodOffset;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                float2 surface : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 positionOS : TEXCOORD3;
                float3 normalOS : TEXCOORD4;
                float2 surface : TEXCOORD5;
                float4 tangentWS : TEXCOORD6;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.positionOS = input.positionOS.xyz + float3(_WoodOffset, 0, 0);
                output.normalOS = input.normalOS;
                output.surface = input.surface;
                output.tangentWS = float4(TransformObjectToWorldDir(input.tangentOS.xyz), input.tangentOS.w * GetOddNegativeScale());
                return output;
            }

            float Hash(float n)
            {
                return frac(sin(n) * 43758.5453);
            }

            float Hash3(float3 p)
            {
                return frac(sin(dot(p, float3(127.1, 311.7, 74.7))) * 43758.5453);
            }

            // Value noise in 3D, 0..1.
            float Noise3(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = lerp(Hash3(i), Hash3(i + float3(1, 0, 0)), f.x);
                float b = lerp(Hash3(i + float3(0, 1, 0)), Hash3(i + float3(1, 1, 0)), f.x);
                float c = lerp(Hash3(i + float3(0, 0, 1)), Hash3(i + float3(1, 0, 1)), f.x);
                float d = lerp(Hash3(i + float3(0, 1, 1)), Hash3(i + float3(1, 1, 1)), f.x);
                return lerp(lerp(a, b, f.y), lerp(c, d, f.y), f.z);
            }

            static const float PlankWidth = 0.18;
            static const half3 Earlywood = half3(0.62, 0.38, 0.19); // linear
            static const half3 Latewood = half3(0.29, 0.14, 0.055);
            static const half3 PlacedWhite = half3(0.8, 0.8, 0.78); // linear: a white paint, not a light

            // The wood's colour at p (mural metres; y along the fibres, z into the wall) on a face with normal n.
            half3 Wood(float3 p, float3 n)
            {
                float plank = floor(p.x / PlankWidth);
                float h1 = Hash(plank * 12.9898 + 1.0), h2 = Hash(plank * 78.233 + 2.0), h3 = Hash(plank * 37.719 + 3.0);
                // Each plank's pith: behind the panel, off to one side or the other.
                float2 pith = float2((plank + 0.5 + (h1 - 0.5) * 1.6) * PlankWidth, 0.05 + 0.25 * h2);
                float wobble = (Noise3(p * float3(6, 1.2, 6)) - 0.5) * 0.006 + (Noise3(p * float3(25, 3, 25)) - 0.5) * 0.0015;
                float r = length(p.xz - pith) + wobble;
                float spacing = 0.0032 + 0.0018 * h3;
                float t = frac(r / spacing);
                float late = smoothstep(0.5, 0.85, t) * (1.0 - smoothstep(0.9, 1.0, t));
                // Far away the rings would shimmer: fade them to their average.
                float ringsVisible = saturate(1.5 - fwidth(r) / spacing * 2.0);
                late = lerp(0.3, late, ringsVisible);
                // Fibres: fine streaks along y; across them (end grain), pores.
                float fibre = Noise3(p * float3(700, 18, 700));
                float fibresVisible = saturate(1.5 - length(fwidth(p)) * 500.0);
                fibre = lerp(0.5, fibre, fibresVisible);

                half3 c = lerp(Earlywood, Latewood, late * 0.8);
                c *= 0.85 + 0.3 * fibre;
                c *= 0.9 + 0.2 * h2; // plank to plank
                // End grain soaks up more finish: darker.
                c *= lerp(1.0, 0.62, abs(normalize(n).y));
                return c;
            }

            static const float SeamEdge = 0.34; // alpha: 1 mm of 3 mm
            static const half SeamDepth = 0.75;

            half4 Frag(Varyings input) : SV_Target
            {
                bool frame = input.surface.x > 1.5;
                bool wood = !frame && input.surface.x > 0.5;
                float3 normal = normalize(input.normalWS);
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);

                half3 albedo;
                half smoothness = _Smoothness, metallic = 0, occlusion = 1;
                half3 emission = 0;
                if (frame)
                {
                    albedo = SAMPLE_TEXTURE2D(_FrameColor, sampler_FrameColor, input.uv).rgb;
                    half3 arm = SAMPLE_TEXTURE2D(_FrameArm, sampler_FrameColor, input.uv).rgb;
                    occlusion = arm.r;
                    smoothness = 1 - arm.g;
                    metallic = arm.b;
                    if (input.surface.y < 0.5)
                    {
                        half3 n = SAMPLE_TEXTURE2D(_FrameNormal, sampler_FrameColor, input.uv).rgb * 2 - 1;
                        float3 tangent = normalize(input.tangentWS.xyz - normal * dot(input.tangentWS.xyz, normal));
                        float3 bitangent = cross(normal, tangent) * input.tangentWS.w;
                        normal = normalize(n.x * tangent + n.y * bitangent + n.z * normal);
                    }
                }
                else if (wood)
                {
                    albedo = Wood(input.positionOS, input.normalOS);
                    smoothness = 0.35;
                    if (_Placed > 0.5)
                    {
                        albedo = PlacedWhite;
                        smoothness = 0;
                    }
                }
                else
                {
                    half4 front = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                    // A groove about 1 mm wide on each side of the cut (alpha 1 = 3 mm away), smoothed over a pixel.
                    float w = max(fwidth(front.a), 1e-4);
                    half seam = 1 - smoothstep(SeamEdge - w, SeamEdge + w, front.a);
                    albedo = front.rgb * (1 - SeamDepth * seam);
                    smoothness *= 1 - seam;
                }
                albedo = lerp(albedo, _Highlight.rgb, _Highlight.a);
                emission += (albedo * 0.85 + 0.15) * _Glow + _Highlight.rgb * (_Highlight.a * 0.6);

                InputData lighting = (InputData)0;
                lighting.positionWS = input.positionWS;
                lighting.normalWS = normal;
                lighting.viewDirectionWS = view;
                lighting.shadowCoord = float4(0, 0, 0, 0);
                lighting.bakedGI = SampleSH(normal);
                lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                lighting.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.metallic = metallic;
                surface.smoothness = smoothness;
                surface.occlusion = occlusion;
                surface.alpha = 1;
                surface.normalTS = half3(0, 0, 1);
                surface.emission = emission;

                half4 color = UniversalFragmentPBR(lighting, surface);
                if (frame)
                {
                    // The room has no reflection probe (its light is all baked): the gilt reflects the light probes'
                    // light from the direction it mirrors, rougher where it's rough.
                    float3 mirrored = reflect(-view, normal);
                    half3 env = lerp(SampleSH(normal), SampleSH(mirrored), smoothness);
                    half3 specular = lerp(half3(0.04, 0.04, 0.04), albedo, metallic);
                    half fresnel = pow(1 - saturate(dot(normal, view)), 5);
                    color.rgb += env * lerp(specular, 1, fresnel * smoothness) * occlusion;
                }
                color.a = 1;
                return color;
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
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Vert(float4 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(positionOS.xyz);
            }

            half4 Frag() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
