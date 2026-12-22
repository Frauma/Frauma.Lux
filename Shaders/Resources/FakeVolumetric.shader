Shader "Frauma/Lux/FakeVolumetric" {
	SubShader {
		Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }

		Pass {
			Name "FakeVolumetric"
			Tags { "LightMode" = "UniversalForward" }

			Blend One One
			ZWrite Off
			ZTest Always
			Cull Front

			HLSLPROGRAM
			#pragma vertex Vert
			#pragma fragment Frag
			#pragma target 4.5
			#pragma multi_compile_local_fragment _ _COOKIE
			#pragma multi_compile_local_fragment _ _SHADOWS

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonLighting.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

			CBUFFER_START(UnityPerMaterial)
				float4 _FakeVolumetricColor;
				float4 _FakeVolumetricShape;
				float _FakeVolumetricDensity;
				float _FakeVolumetricNearClip;
				float _FakeVolumetricSampleCount;
				float _FakeVolumetricFrameIndex;
			CBUFFER_END

			TEXTURE2D(_FakeVolumetricCookie);
			TEXTURE2D(_FakeVolumetricShadowMap);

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

			float2 IntersectSphere(float3 origin, float3 direction, float3 center, float radius) {
				float3 offset = origin - center;
				float b = dot(offset, direction);
				float discriminant = b * b - dot(offset, offset) + radius * radius;
				if (discriminant < 0.0)
					return float2(0.0, -1.0);

				float root = sqrt(discriminant);
				return float2(-b - root, -b + root);
			}

			float2 IntersectCone(float3 origin, float3 direction, float3 apex, float3 axis, float cosAngle) {
				float3 offset = origin - apex;
				float directionAxis = dot(direction, axis);
				float offsetAxis = dot(offset, axis);
				float cosSquare = cosAngle * cosAngle;
				float a = directionAxis * directionAxis - cosSquare;
				a = a >= 0.0 ? max(a, 1e-6) : min(a, -1e-6);
				float b = offsetAxis * directionAxis - cosSquare * dot(offset, direction);
				float c = offsetAxis * offsetAxis - cosSquare * dot(offset, offset);
				float discriminant = b * b - a * c;
				if (discriminant < 0.0)
					return float2(0.0, -1.0);

				float root = sqrt(discriminant);
				float t0 = (-b - root) / a;
				float t1 = (-b + root) / a;
				float tMin = min(t0, t1);
				float tMax = max(t0, t1);
				if (a < 0.0)
					return offsetAxis + 0.5 * (tMin + tMax) * directionAxis > 0.0 ? float2(tMin, tMax) : float2(0.0, -1.0);
				return directionAxis > 0.0 ? float2(tMax, FLT_MAX) : float2(-FLT_MAX, tMin);
			}

			float2 ConeUV(float3 toSample) {
				float3 positionLS = TransformWorldToObjectDir(toSample, false);
				float cosOuter = _FakeVolumetricShape.y;
				float cotOuter = cosOuter * rsqrt(1.0 - cosOuter * cosOuter);
				return positionLS.xy / max(positionLS.z, FLT_MIN) * (0.5 * cotOuter) + 0.5;
			}

			float3 SampleCookie(float3 toSample) {
			#ifdef _COOKIE
				return SAMPLE_TEXTURE2D_LOD(_FakeVolumetricCookie, sampler_LinearClamp, ConeUV(toSample), 0.0).rgb;
			#else
				return 1.0;
			#endif
			}

			float SampleShadow(float3 toSample, float distanceSquare) {
			#ifdef _SHADOWS
				float occluder = SAMPLE_TEXTURE2D_LOD(_FakeVolumetricShadowMap, sampler_PointClamp, ConeUV(toSample), 0.0).r;
				return sqrt(distanceSquare) / _FakeVolumetricShape.x <= occluder ? 1.0 : 0.0;
			#else
				return 1.0;
			#endif
			}

			float4 Frag(Varyings input) : SV_Target {
				float3 apex = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
				float3 axis = TransformObjectToWorldDir(float3(0.0, 0.0, 1.0));
				float range = _FakeVolumetricShape.x;

				float3 direction = -GetWorldSpaceNormalizeViewDir(input.positionWS);
				float3 origin = input.positionWS - direction * dot(input.positionWS - GetCameraPositionWS(), direction);
				float deviceDepth = LoadSceneDepth(uint2(input.positionCS.xy));
			#if !UNITY_REVERSED_Z
				deviceDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, deviceDepth);
			#endif
				float3 scenePosition = ComputeWorldSpacePosition(input.positionCS.xy / _ScaledScreenParams.xy, deviceDepth, UNITY_MATRIX_I_VP);

				float2 segment = IntersectSphere(origin, direction, apex, range);
				segment.x = max(segment.x, _FakeVolumetricNearClip);
				segment.y = min(segment.y, dot(scenePosition - origin, direction));
				if (_FakeVolumetricShape.z > 0.0) {
					float2 cone = IntersectCone(origin, direction, apex, axis, _FakeVolumetricShape.y);
					segment.x = max(segment.x, cone.x);
					segment.y = min(segment.y, cone.y);
				}
				if (segment.y <= segment.x)
					return 0;

				float3 toApex = apex - origin;
				float closest = dot(toApex, direction);
				float height = max(length(cross(toApex, direction)), PUNCTUAL_LIGHT_THRESHOLD);
				float angleStart = atan((segment.x - closest) / height);
				float angleEnd = atan((segment.y - closest) / height);
				float rangeAttenuationScale = 1.0 / (range * range);
			#if defined(_COOKIE) || defined(_SHADOWS)
				float jitter = InterleavedGradientNoise(input.positionCS.xy, (int)_FakeVolumetricFrameIndex);
			#else
				float jitter = 0.5;
			#endif

				float3 attenuation = 0.0;
				for (int i = 0; i < _FakeVolumetricSampleCount; i++) {
					float t = closest + height * tan(lerp(angleStart, angleEnd, (i + jitter) / _FakeVolumetricSampleCount));
					float3 toSample = origin + direction * t - apex;
					float distanceSquare = dot(toSample, toSample);
					float cosAngle = dot(toSample, axis) * rsqrt(max(distanceSquare, FLT_MIN));
					attenuation += SmoothDistanceWindowing(distanceSquare, rangeAttenuationScale, 1.0) * SmoothAngleAttenuation(cosAngle, _FakeVolumetricShape.z, _FakeVolumetricShape.w) * SampleCookie(toSample) * SampleShadow(toSample, distanceSquare);
				}
				attenuation *= (angleEnd - angleStart) / (height * _FakeVolumetricSampleCount);

				float3 radiance = _FakeVolumetricColor.rgb * PI * _FakeVolumetricDensity * INV_FOUR_PI * attenuation;
				return float4(radiance * GetCurrentExposureMultiplier(), 0.0);
			}
			ENDHLSL
		}
	}
}
