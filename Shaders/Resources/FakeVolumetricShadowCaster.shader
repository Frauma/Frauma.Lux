Shader "Frauma/Lux/FakeVolumetricShadowCaster" {
	SubShader {
		Pass {
			Name "FakeVolumetricShadowCaster"
			Tags { "LightMode" = "FakeVolumetricShadowCaster" }

			BlendOp Min
			Blend One One
			ZWrite Off
			ZTest Always
			Cull Off

			HLSLPROGRAM
			#pragma vertex Vert
			#pragma fragment Frag
			#pragma target 4.5
			#pragma multi_compile_instancing

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

			float4x4 _FakeVolumetricShadowWorldToLight;
			float4 _FakeVolumetricShadowProjection;

			struct Attributes {
				float3 positionOS : POSITION;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct Varyings {
				float4 positionCS : SV_POSITION;
				float3 positionLS : TEXCOORD0;
			};

			Varyings Vert(Attributes input) {
				UNITY_SETUP_INSTANCE_ID(input);
				Varyings output;
				float3 positionWS = GetAbsolutePositionWS(TransformObjectToWorld(input.positionOS));
				output.positionLS = mul(_FakeVolumetricShadowWorldToLight, float4(positionWS, 1.0)).xyz;
				output.positionCS = float4(output.positionLS.xy * _FakeVolumetricShadowProjection.x, 0.5 * output.positionLS.z, output.positionLS.z);
			#if UNITY_UV_STARTS_AT_TOP
				output.positionCS.y = -output.positionCS.y;
			#endif
				return output;
			}

			float4 Frag(Varyings input) : SV_Target {
				return length(input.positionLS) * _FakeVolumetricShadowProjection.y;
			}
			ENDHLSL
		}
	}
}
