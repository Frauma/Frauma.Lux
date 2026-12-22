Shader "Frauma/Lux/FakeFog" {
	SubShader {
		Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }

		Pass {
			Name "FakeFog"
			Tags { "LightMode" = "UniversalForward" }

			Blend One SrcAlpha, Zero One
			ZWrite Off
			ZTest Always
			Cull Front

			HLSLPROGRAM
			#pragma vertex Vert
			#pragma fragment Frag
			#pragma target 4.5

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

			#define PROBE_STEPS 16

			CBUFFER_START(UnityPerMaterial)
				float4 _FakeFogColor;
				float _FakeFogDensity;
				float _FakeFogProbeBlend;
			CBUFFER_END

			TEXTURE3D(_FakeFogLighting);

			struct Attributes {
				float3 positionOS : POSITION;
			};

			struct Varyings {
				float4 positionCS : SV_POSITION;
				float3 positionWS : TEXCOORD0;
			};

			Varyings Vert(Attributes input) {
				Varyings output;
				output.positionWS = TransformObjectToWorld(input.positionOS);
				output.positionCS = TransformWorldToHClip(output.positionWS);
				return output;
			}

			float4 Frag(Varyings input) : SV_Target {
				float3 direction = -GetWorldSpaceNormalizeViewDir(input.positionWS);
				float3 origin = input.positionWS - direction * dot(input.positionWS - GetCameraPositionWS(), direction);
				float deviceDepth = LoadSceneDepth(uint2(input.positionCS.xy));
			#if !UNITY_REVERSED_Z
				deviceDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, deviceDepth);
			#endif
				float3 scenePosition = ComputeWorldSpacePosition(input.positionCS.xy / _ScaledScreenParams.xy, deviceDepth, UNITY_MATRIX_I_VP);

				float3 originOS = TransformWorldToObject(origin);
				float3 directionOS = TransformWorldToObjectDir(direction, false);
				float3 slabA = (-0.5 - originOS) / directionOS;
				float3 slabB = (0.5 - originOS) / directionOS;
				float3 slabNear = min(slabA, slabB);
				float3 slabFar = max(slabA, slabB);
				float tStart = max(max(max(slabNear.x, slabNear.y), slabNear.z), 0.0);
				float tEnd = min(min(min(slabFar.x, slabFar.y), slabFar.z), dot(scenePosition - origin, direction));
				if (tEnd <= tStart)
					return float4(0.0, 0.0, 0.0, 1.0);

				[branch]
				if (_FakeFogProbeBlend > 0.0) {
					float stepLength = (tEnd - tStart) / PROBE_STEPS;
					float t = tStart + stepLength * InterleavedGradientNoise(input.positionCS.xy, 0);
					float3 radiance = 0.0;
					float transmittance = 1.0;
					for (int i = 0; i < PROBE_STEPS; i++) {
						float3 uvw = originOS + t * directionOS + 0.5;
						float stepTransmittance = exp(-_FakeFogDensity * stepLength * saturate(1.0 - uvw.y));
						float3 lighting = SAMPLE_TEXTURE3D_LOD(_FakeFogLighting, sampler_LinearClamp, uvw, 0).rgb;
						radiance += transmittance * (1.0 - stepTransmittance) * lighting;
						transmittance *= stepTransmittance;
						t += stepLength;
					}
					return float4(radiance, transmittance);
				}

				float heightMid = originOS.y + 0.5 * (tStart + tEnd) * directionOS.y + 0.5;
				float transmittance = exp(-_FakeFogDensity * (tEnd - tStart) * saturate(1.0 - heightMid));
				return float4(_FakeFogColor.rgb * (1.0 - transmittance), transmittance);
			}
			ENDHLSL
		}
	}
}
