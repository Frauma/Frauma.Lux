Shader "Frauma/Lux/Refractive Glass" {
	Properties {
		[MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
		[MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 0.1)
		_Metallic ("Metallic", Range(0, 1)) = 0
		_Smoothness ("Smoothness", Range(0, 1)) = 1
		_MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "white" {}
		_BumpScale ("Normal Scale", Float) = 1
		[Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
		_OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 1
		_OcclusionMap ("Occlusion", 2D) = "white" {}

		[Enum(None, 0, Planar, 1, Sphere, 2, Thin, 3)] _RefractionModel ("Refraction Model", Float) = 1
		_Ior ("Index Of Refraction", Range(1, 2.5)) = 1.5
		_Thickness ("Thickness", Range(0, 1)) = 0.05
		_TransmittanceColor ("Transmittance Color", Color) = (1, 1, 1, 1)
		_ATDistance ("Transmittance Absorption Distance", Float) = 1
	}

	SubShader {
		Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

		Pass {
			Name "RefractiveGlass"
			Tags { "LightMode" = "UniversalForward" }

			Blend One Zero
			ZWrite Off
			Cull Back

			HLSLPROGRAM
			#pragma target 2.0
			#pragma vertex LitPassVertex
			#pragma fragment GlassPassFragment

			#pragma shader_feature_local _NORMALMAP
			#pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
			#pragma shader_feature_local_fragment _OCCLUSIONMAP

			#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
			#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX
			#pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
			#pragma multi_compile _ _LIGHT_FALLOFF_QUADRATIC
			#pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
			#pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
			#pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
			#pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
			#pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
			#pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
			#pragma multi_compile_fragment _ _LIGHT_COOKIES
			#pragma multi_compile_fragment _FOG_ANALYTIC _FOG_VOLUMETRIC
			#pragma multi_compile _ _LIGHT_LAYERS
			#pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
			#pragma multi_compile _ _EXPOSURE

			#pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
			#pragma multi_compile _ SHADOWS_SHADOWMASK
			#pragma multi_compile _ DIRLIGHTMAP_COMBINED
			#pragma multi_compile _ LIGHTMAP_ON
			#pragma multi_compile _ DYNAMICLIGHTMAP_ON
			#pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
			#pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
			#pragma multi_compile _ USE_LEGACY_LIGHTMAPS
			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"

			#pragma multi_compile_instancing

			#define _SURFACE_TYPE_TRANSPARENT 1
			#define _ALPHAPREMULTIPLY_ON 1
			#define REFRACTION_THIN_DISTANCE 0.005

			#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Refraction.hlsl"

			float _RefractionModel;
			float _Ior;
			float _Thickness;
			half3 _TransmittanceColor;
			float _ATDistance;

			float2 WorldToScreenUV(float3 positionWS) {
				float4 positionCS = TransformWorldToHClip(positionWS);
				float2 pixel = positionCS.xy / positionCS.w * 0.5 + 0.5;
			#if UNITY_UV_STARTS_AT_TOP
				pixel.y = 1.0 - pixel.y;
			#endif
				return GetNormalizedScreenSpaceUV(pixel * GetScaledScreenParams().xy);
			}

			void GlassPassFragment(Varyings input, out half4 outColor : SV_Target0) {
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

				SurfaceData surfaceData;
				InitializeStandardLitSurfaceData(input.uv, surfaceData);

				InputData inputData;
				InitializeInputData(input, surfaceData.normalTS, inputData);
				InitializeBakedGIData(input, inputData);

				URP_LIGHT_ACCUM4 color = UniversalFragmentPBR(inputData, surfaceData,
					IsSpecularSetup(), UseSpecularHighlights(), true, false, ReceiveShadows(), true, UseEnvironmentReflections());
				URP_LIGHT_ACCUM3 fogColor = unity_FogColor.rgb * surfaceData.alpha;
				color.rgb = ClampExposed(inputData.preExposureMultiplier * BlendDistanceFogColor(color.rgb, input.positionCS, fogColor));

				float2 screenUV = inputData.normalizedScreenSpaceUV;
				if (_RefractionModel < 0.5) {
					color.rgb += SampleSceneColor(screenUV) * (1.0 - surfaceData.alpha);
					outColor = half4(color.rgb, 1.0);
					return;
				}

				bool thin = _RefractionModel > 2.5;
				float thickness = thin ? REFRACTION_THIN_DISTANCE : _Thickness;
				float atDistance = thin ? REFRACTION_THIN_DISTANCE : _ATDistance;

				RefractionModelResult refraction;
				if (_RefractionModel > 1.5 && !thin)
					refraction = RefractionModelSphere(inputData.viewDirectionWS, inputData.positionWS, inputData.normalWS, _Ior, thickness);
				else
					refraction = RefractionModelBox(inputData.viewDirectionWS, inputData.positionWS, inputData.normalWS, _Ior, thickness);

				float4x4 worldToView = GetWorldToViewMatrix();
				float behindDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
				float exitDepth = LinearEyeDepth(refraction.positionWS, worldToView);
				float3 hitWS = refraction.positionWS + refraction.rayWS * max(behindDepth - exitDepth, 0.0);
				float2 refractedUV = saturate(WorldToScreenUV(hitWS));
				if (LinearEyeDepth(SampleSceneDepth(refractedUV), _ZBufferParams) < LinearEyeDepth(inputData.positionWS, worldToView))
					refractedUV = screenUV;

				half3 absorption = -log(_TransmittanceColor + REAL_EPS) / max(atDistance, REAL_EPS);
				half3 transmittance = exp(-absorption * refraction.dist);

				BRDFData brdfData = InitializeBRDFData(surfaceData, IsSpecularSetup(), true);
				half3 fresnel = EnvironmentBRDFSpecular(brdfData, Pow4(1.0 - saturate(dot(inputData.normalWS, inputData.viewDirectionWS))));

				color.rgb += SampleSceneColor(refractedUV) * transmittance * (1.0 - fresnel) * (1.0 - surfaceData.alpha);
				outColor = half4(color.rgb, 1.0);
			}
			ENDHLSL
		}
	}
}
