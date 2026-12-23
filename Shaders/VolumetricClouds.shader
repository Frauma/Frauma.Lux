// Volumetric clouds around a planet or over flat ground, drawn by Frauma.Lux.VolumetricCloudsFeature.
// Pass 0 (March), at reduced resolution: intersects each view ray with a spherical cloud shell around the planet
// (or a horizontal slab when the planet radius is 0), stopping at the planet, the scene depth and the fade end, and
// marches it. Density: the Perlin-Worley shape (R of
// the noise volume), its coverage varied by a low-frequency weather sample of the same channel, shaped by a cumulus
// height profile and eroded by Worley detail (GBA). Light: a short march toward the main light (Beer's law, three
// multiple-scattering octaves after Hillaire 2016, dual-lobe Henyey-Greenstein, powder), the planet's shadow, and an
// ambient gradient from ground bounce at the base to sky at the top. Writes in-scattered light (rgb) and transmittance
// (a), faded out with distance. Pass 1 (Composite), at full resolution: depth-aware upsample, then colour * T + scatter.
// Pass 2 (Stylised) is the other cloud type, drawn by StylisedCloudsPass instead of the first two: one box per cloud, far
// to near, marched through a baked distance field at full resolution (StylisedClouds.hlsl), into a picture of their own and
// a mask of what they hide (CloudCover.hlsl), before the sky is drawn. Pass 3 (StylisedComposite) lays that over the camera's.
// Pass 4 (StylisedShadow) throws the same clouds' shadows onto flat ground, into a map of an area seen from above (CloudShadow.hlsl).
Shader "Hidden/Frauma/Lux/VolumetricClouds"
{
	SubShader
	{
		Tags { "RenderPipeline" = "UniversalPipeline" }
		ZWrite Off
		ZTest Always
		Cull Off

		HLSLINCLUDE
		#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
		#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
		#include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

		float4 _FraumaVCDepthSize; // xy depth texture size in pixels, zw 1 / size

		// Explicit pixel lookup: SampleSceneDepth maps through _ScreenSize, which is not this pass's target size.
		float LoadDepthAt(float2 uv)
		{
			uint2 pixel = min((uint2)(uv * _FraumaVCDepthSize.xy), (uint2)_FraumaVCDepthSize.xy - 1);
			return LoadSceneDepth(pixel);
		}
		ENDHLSL

		Pass
		{
			Name "March"
			Blend Off

			HLSLPROGRAM
			#pragma target 3.5
			#pragma vertex Vert
			#pragma fragment FragMarch

			TEXTURE3D(_FraumaVCNoise);
			SAMPLER(sampler_FraumaVCNoise);

			float4 _FraumaVCShell;         // x planet radius, y cloud base radius, z cloud top radius, w 1 / thickness; flat layer: x 0, y and z heights
			float4 _FraumaVCShape;         // x shape, y detail, z weather frequency (1/m), w detail erosion
			float4 _FraumaVCCover;         // x coverage, y weather strength, z extinction (1/m) at full density, w powder
			float4 _FraumaVCScatter;       // rgb albedo (linear), w sun scale
			float4 _FraumaVCPhase;         // x forward g, y back g, z back-lobe weight, w light march distance (m)
			float4 _FraumaVCAmbientTop;    // rgb ambient radiance at the cloud top (linear)
			float4 _FraumaVCAmbientBottom; // rgb ambient radiance at the cloud base (linear)
			float4 _FraumaVCMarch;         // x steps, y light steps, z fade start (m), w 1 / (fade end - fade start)
			float4 _FraumaVCEvolve;        // xyz detail drift (m, pattern space), w fade end (m)
			float4 _FraumaVCArea;          // flat layer: xy centre, zw half size (world xz) of the area with clouds; half size 0: everywhere
			float _FraumaVCAreaFade;       // distance over which clouds thin out inside the area's edge
			float4x4 _FraumaVCRotation;    // world -> pattern space (undoes the wind's turn or drift of the cloud field)

			// Ray against a sphere at the origin: (near, far) distances, or (1, -1) when it misses.
			float2 RaySphere(float3 origin, float3 direction, float radius)
			{
				float b = dot(origin, direction);
				float c = dot(origin, origin) - radius * radius;
				float discriminant = b * b - c;
				if (discriminant < 0.0)
				{
					return float2(1.0, -1.0);
				}
				float s = sqrt(discriminant);
				return float2(-b - s, -b + s);
			}

			bool IsFlat()
			{
				return _FraumaVCShell.x <= 0.0;
			}

			// Ray against the flat layer: (near, far) distances to its two planes.
			float2 RaySlab(float3 origin, float3 direction)
			{
				float y = abs(direction.y) < 1e-5 ? 1e-5 : direction.y;
				float2 t = (_FraumaVCShell.yz - origin.y) / y;
				return float2(min(t.x, t.y), max(t.x, t.y));
			}

			// 1 inside the area with clouds, falling to 0 at its edge.
			float AreaMask(float3 positionWS)
			{
				if (!IsFlat() || _FraumaVCArea.z <= 0.0)
				{
					return 1.0;
				}
				float2 inside = _FraumaVCArea.zw - abs(positionWS.xz - _FraumaVCArea.xy);
				return saturate(min(inside.x, inside.y) / _FraumaVCAreaFade);
			}

			float3 ToPattern(float3 positionWS)
			{
				return mul(_FraumaVCRotation, float4(positionWS, 1.0)).xyz;
			}

			float RemapRange(float x, float a, float b, float c, float d)
			{
				return c + (x - a) * (d - c) / (b - a);
			}

			float HeightFraction(float3 positionWS)
			{
				float altitude = IsFlat() ? positionWS.y : length(positionWS);
				return saturate((altitude - _FraumaVCShell.y) * _FraumaVCShell.w);
			}

			// Cumulus profile: a quick rise off a flat base, rounded off toward the top.
			float HeightProfile(float h)
			{
				return saturate(RemapRange(h, 0.0, 0.12, 0.0, 1.0)) * saturate(RemapRange(h, 0.3, 1.0, 1.0, 0.0));
			}

			float4 Noise(float3 p)
			{
				return SAMPLE_TEXTURE3D_LOD(_FraumaVCNoise, sampler_FraumaVCNoise, p, 0);
			}

			// Shape only (two samples): used by the light march and to skip empty space before the detail sample.
			float BaseDensity(float3 q, float h)
			{
				float weather = Noise(q * _FraumaVCShape.z).r;
				// At least a sliver of coverage, so the remap below never divides by zero.
				float wanted = _FraumaVCCover.x + (weather - 0.5) * 2.0 * _FraumaVCCover.y;
				float coverage = clamp(wanted, 1e-3, 1.0);
				// A negative base coverage asks for open sky between weather patches: drop the specks that sliver leaves.
				float patchMask = _FraumaVCCover.x < 0.0 ? saturate(wanted * 20.0) : 1.0;
				float shape = Noise(q * _FraumaVCShape.x).r * HeightProfile(h);
				return saturate(RemapRange(shape, 1.0 - coverage, 1.0, 0.0, 1.0)) * patchMask;
			}

			// Erodes the shape's edges with Worley detail: wispy near the base, billowy toward the top.
			float DetailDensity(float3 q, float h, float base)
			{
				float3 detail = Noise((q + _FraumaVCEvolve.xyz) * _FraumaVCShape.y).gba;
				float fbm = dot(detail, float3(0.625, 0.25, 0.125));
				float erosion = min(lerp(fbm, 1.0 - fbm, saturate(h * 5.0)) * _FraumaVCShape.w, 0.99);
				return saturate(RemapRange(base, erosion, 1.0, 0.0, 1.0));
			}

			// Henyey-Greenstein scaled by 4 pi, so the isotropic phase is 1 and sunScale reads as a plain multiplier.
			float HG(float cosTheta, float g)
			{
				float g2 = g * g;
				float denom = max(1.0 + g2 - 2.0 * g * cosTheta, 1e-4);
				return (1.0 - g2) / (denom * sqrt(denom));
			}

			float Phase(float cosTheta, float eccentricity)
			{
				return lerp(HG(cosTheta, _FraumaVCPhase.x * eccentricity), HG(cosTheta, _FraumaVCPhase.y * eccentricity), _FraumaVCPhase.z);
			}

			// Optical depth from p toward the light through the cloud shape; very large inside the planet's shadow.
			float LightOpticalDepth(float3 p, float3 lightDirection)
			{
				float exitDistance;
				if (IsFlat())
				{
					exitDistance = RaySlab(p, lightDirection).y;
				}
				else
				{
					float2 planet = RaySphere(p, lightDirection, _FraumaVCShell.x);
					if (planet.x > 0.0 && planet.x <= planet.y)
					{
						return 1e4;
					}
					exitDistance = RaySphere(p, lightDirection, _FraumaVCShell.z).y;
				}
				float marchLength = min(max(exitDistance, 0.0), _FraumaVCPhase.w);
				int steps = max((int)_FraumaVCMarch.y, 1);
				float stepLength = marchLength / steps;
				float sum = 0.0;
				[loop]
				for (int i = 0; i < steps; i++)
				{
					float3 s = p + lightDirection * ((i + 0.5) * stepLength);
					sum += BaseDensity(ToPattern(s), HeightFraction(s));
				}
				return sum * stepLength * _FraumaVCCover.z;
			}

			float InterleavedGradient(float2 pixel)
			{
				return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
			}

			float4 FragMarch(Varyings input) : SV_Target
			{
				float2 uv = input.texcoord;
				float deviceDepth = LoadDepthAt(uv);
			#if UNITY_REVERSED_Z
				bool sky = deviceDepth <= 1e-7;
			#else
				bool sky = deviceDepth >= 1.0 - 1e-7;
				deviceDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, deviceDepth);
			#endif
				float3 positionWS = ComputeWorldSpacePosition(uv, deviceDepth, UNITY_MATRIX_I_VP);
				float3 origin = _WorldSpaceCameraPos.xyz;
				float3 toSurface = positionWS - origin;
				float sceneDistance = length(toSurface);
				float3 direction = toSurface / max(sceneDistance, 1e-5);
				if (sky)
				{
					sceneDistance = 1e9;
				}

				// The part of the ray inside the layer, in front of the planet and the scene.
				float tStart;
				float tEnd;
				if (IsFlat())
				{
					float2 slab = RaySlab(origin, direction);
					tStart = max(slab.x, 0.0);
					tEnd = slab.y;
				}
				else
				{
					float2 top = RaySphere(origin, direction, _FraumaVCShell.z);
					if (top.y <= 0.0 || top.x > top.y)
					{
						return float4(0.0, 0.0, 0.0, 1.0);
					}
					tStart = max(top.x, 0.0);
					tEnd = top.y;
					float2 base = RaySphere(origin, direction, _FraumaVCShell.y);
					if (base.y > 0.0 && base.x <= base.y)
					{
						if (base.x <= 0.0)
						{
							tStart = max(tStart, base.y); // below the base: start where the ray leaves the inner sphere
						}
						else
						{
							tEnd = min(tEnd, base.x);     // above the base: stop at it (the far side lies behind the planet's limb)
						}
					}
					float2 planet = RaySphere(origin, direction, _FraumaVCShell.x);
					if (planet.x > 0.0 && planet.x <= planet.y)
					{
						tEnd = min(tEnd, planet.x);       // sky seen through culled chunks below the horizon
					}
				}
				tEnd = min(tEnd, min(sceneDistance, _FraumaVCEvolve.w));
				if (tEnd <= tStart)
				{
					return float4(0.0, 0.0, 0.0, 1.0);
				}

				int steps = max((int)_FraumaVCMarch.x, 1);
				float stepLength = (tEnd - tStart) / steps;
				float jitter = InterleavedGradient(input.positionCS.xy);

				float3 lightDirection = normalize(_MainLightPosition.xyz);
				float cosTheta = dot(direction, lightDirection);
				float phase0 = Phase(cosTheta, 1.0);
				float phase1 = Phase(cosTheta, 0.5);
				float phase2 = Phase(cosTheta, 0.25);
				float3 sunRadiance = _MainLightColor.rgb * _FraumaVCScatter.w;
				// Powder darkens thin, sunlit edges; strongest looking away from the sun, where silver lining does not hide it.
				float powderMix = _FraumaVCCover.w * saturate(0.5 - 0.5 * cosTheta);

				float3 scattered = 0.0;
				float transmittance = 1.0;
				float distanceSum = 0.0;
				float weightSum = 0.0;
				[loop]
				for (int i = 0; i < steps; i++)
				{
					float t = tStart + (i + jitter) * stepLength;
					float3 p = origin + direction * t;
					float h = HeightFraction(p);
					float3 q = ToPattern(p);
					float density = BaseDensity(q, h) * AreaMask(p);
					if (density <= 0.0)
					{
						continue;
					}
					density = DetailDensity(q, h, density);
					if (density <= 0.0)
					{
						continue;
					}
					float sigma = density * _FraumaVCCover.z;
					float od = LightOpticalDepth(p, lightDirection);
					// Multiple-scattering octaves (Hillaire 2016): each weaker, less absorbed and less forward-peaked.
					float sun = phase0 * exp(-od) + 0.5 * phase1 * exp(-0.5 * od) + 0.25 * phase2 * exp(-0.25 * od);
					sun *= lerp(1.0, 1.0 - exp(-4.0 * density), powderMix);
					float3 ambient = lerp(_FraumaVCAmbientBottom.rgb, _FraumaVCAmbientTop.rgb, h);
					float3 radiance = _FraumaVCScatter.rgb * (sunRadiance * sun + ambient);

					// Energy-conserving integration over the step (Hillaire 2015).
					float stepTransmittance = exp(-sigma * stepLength);
					float weight = transmittance * (1.0 - stepTransmittance);
					scattered += weight * radiance;
					distanceSum += weight * t;
					weightSum += weight;
					transmittance *= stepTransmittance;
					if (transmittance < 0.01)
					{
						transmittance = 0.0;
						break;
					}
				}

				// Distant clouds fade into the sky, judged at their opacity-weighted distance.
				float cloudDistance = weightSum > 0.0 ? distanceSum / weightSum : tEnd;
				float fade = 1.0 - saturate((cloudDistance - _FraumaVCMarch.z) * _FraumaVCMarch.w);
				return float4(scattered * fade, lerp(1.0, transmittance, fade));
			}
			ENDHLSL
		}

		Pass
		{
			Name "Composite"
			// dst = scatter + dst * transmittance
			Blend One SrcAlpha
			ColorMask RGB

			HLSLPROGRAM
			#pragma target 3.5
			#pragma vertex Vert
			#pragma fragment FragComposite

			TEXTURE2D_FLOAT(_FraumaVCTex);
			float4 _FraumaVCTexSize; // xy cloud texture size, zw 1 / size

			float4 FragComposite(Varyings input) : SV_Target
			{
				float2 uv = input.texcoord;
				float depth = LinearEyeDepth(LoadDepthAt(uv), _ZBufferParams);

				// Joint bilateral upsample: bilinear weights over the 2x2 low-res texels, scaled down where a texel's depth
				// (read at the same pixel the march used) differs from this pixel's, so clouds do not bleed onto terrain.
				float2 lowPosition = uv * _FraumaVCTexSize.xy - 0.5;
				float2 base = floor(lowPosition);
				float2 f = lowPosition - base;
				float4 sum = 0.0;
				float weightSum = 0.0;
				[unroll]
				for (int i = 0; i < 4; i++)
				{
					float2 offset = float2(i & 1, i >> 1);
					float2 texel = clamp(base + offset, 0.0, _FraumaVCTexSize.xy - 1.0);
					float2 texelUv = (texel + 0.5) * _FraumaVCTexSize.zw;
					float texelDepth = LinearEyeDepth(LoadDepthAt(texelUv), _ZBufferParams);
					float2 bilinear = lerp(1.0 - f, f, offset);
					float weight = bilinear.x * bilinear.y / (1e-3 + abs(texelDepth - depth) / max(depth, 1e-3));
					sum += LOAD_TEXTURE2D(_FraumaVCTex, (uint2)texel) * weight;
					weightSum += weight;
				}
				float4 clouds = weightSum > 0.0 ? sum / weightSum : LOAD_TEXTURE2D(_FraumaVCTex, (uint2)clamp(base, 0.0, _FraumaVCTexSize.xy - 1.0));
				return float4(clouds.rgb, saturate(clouds.a));
			}
			ENDHLSL
		}

		Pass
		{
			Name "Stylised"
			// Premultiplied colour and coverage; the same for the mask.
			Blend One OneMinusSrcAlpha

			HLSLPROGRAM
			#pragma target 3.5
			#pragma vertex VertCloud
			#pragma fragment FragCloud
			#pragma multi_compile_local _ FRAUMA_SC_MORPH

			#include "StylisedClouds.hlsl"

			#define SC_MAX_CLOUDS 128

			float4 _FraumaSCPlace[SC_MAX_CLOUDS]; // xyz middle of the base (world), w seed
			float4 _FraumaSCAlong[SC_MAX_CLOUDS]; // xyz direction of its length, w half length
			float4 _FraumaSCUp[SC_MAX_CLOUDS];    // xyz its up, w height
			float4 _FraumaSCSize[SC_MAX_CLOUDS];  // x half depth, y opacity, z shape + SC_VARIANTS * mirrored (1 along, 2 across, 3 both), w 1 / radius of its sideways curl
			float4 _FraumaSCState[SC_MAX_CLOUDS]; // x how far it has morphed, 0 at rest, yz angles to the frames of its billows and of its old body, w how that was mirrored
			float4 _FraumaSCPlanet;               // x planet radius, 0 over flat ground
			float _FraumaSCOpacity;

			struct CloudVaryings
			{
				float4 positionCS : SV_POSITION;
				float3 positionWS : TEXCOORD0;
				nointerpolation float4 place : TEXCOORD1;
				nointerpolation float4 along : TEXCOORD2;
				nointerpolation float4 up : TEXCOORD3;
				nointerpolation float4 size : TEXCOORD4; // x half depth, y opacity, z how much of the light the planet lets by, w shape + SC_VARIANTS * mirrored
				nointerpolation float4 bend : TEXCOORD5; // 1 / radius: x down around the planet, y sideways; z how far it has morphed, w how its old body was mirrored
				nointerpolation float4 turns : TEXCOORD6; // cos and sin: xy to the frame of its billows, zw of its old body
			};

			CloudVaryings VertCloud(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
			{
				CloudVaryings output;
				output.place = _FraumaSCPlace[instanceID];
				output.along = _FraumaSCAlong[instanceID];
				output.up = _FraumaSCUp[instanceID];
				float4 size = _FraumaSCSize[instanceID];
				output.size = float4(size.xy, 1.0, size.z);
				float4 state = _FraumaSCState[instanceID];
				output.bend = float4(_FraumaSCPlanet.x > 0.0 ? 1.0 / max(length(output.place.xyz), 1.0) : 0.0, size.w, state.x, state.w);
				output.turns = float4(cos(state.y), sin(state.y), cos(state.z), sin(state.z));

				// Two triangles on each of six faces; the winding does not matter, as nothing is culled.
				uint face = vertexID / 6;
				uint corner = vertexID % 6;
				float2 quad = float2(corner == 1 || corner == 2 || corner == 4, corner == 2 || corner == 4 || corner == 5) * 2.0 - 1.0;
				float side = (face & 1) ? 1.0 : -1.0;
				float3 unit = face < 2 ? float3(side, quad) : (face < 4 ? float3(quad.x, side, quad.y) : float3(quad, side));
				float3 centre, halfBox;
				SCBounds(output.along.w, output.up.w, output.size.x, output.bend.x, output.bend.y, output.bend.z, output.turns.zw, centre, halfBox);
				float3 local = centre + unit * halfBox;
				float3 across = cross(output.along.xyz, output.up.xyz);
				output.positionWS = output.place.xyz + output.along.xyz * local.x + output.up.xyz * local.y + across * local.z;
				output.positionCS = TransformWorldToHClip(output.positionWS);
				// Clouds may lie past the far plane, which would cut them off; depth is only read from the texture here.
			#if UNITY_REVERSED_Z
				output.positionCS.z = max(output.positionCS.z, 0.0);
			#else
				output.positionCS.z = min(output.positionCS.z, output.positionCS.w);
			#endif

				if (_FraumaSCPlanet.x > 0.0)
				{
					float radius = max(length(output.place.xyz), _FraumaSCPlanet.x);
					float ratio = _FraumaSCPlanet.x / radius;
					float limb = -sqrt(saturate(1.0 - ratio * ratio));
					output.size.z = smoothstep(limb - 0.05, limb + 0.1, dot(output.place.xyz / radius, _MainLightPosition.xyz));
				}
				return output;
			}

			struct CloudTargets
			{
				float4 color : SV_Target0;
				float4 cover : SV_Target1; // r how much it hides of what lies behind; a the same, for the blend
			};

			CloudTargets FragCloud(CloudVaryings input)
			{
				float3 along = input.along.xyz;
				float3 up = input.up.xyz;
				float3 across = cross(along, up);
				float3 camera = _WorldSpaceCameraPos.xyz;
				float3 toBox = input.positionWS - camera;
				float boxDistance = length(toBox);
				float3 direction = toBox / max(boxDistance, 1e-5);
				float3 offset = camera - input.place.xyz;
				float3 origin = float3(dot(offset, along), dot(offset, up), dot(offset, across));
				float3 ray = float3(dot(direction, along), dot(direction, up), dot(direction, across));

				// Each ray crosses the box twice: draw at the far side only, which is there even with the camera inside.
				float3 centre, halfBox;
				SCBounds(input.along.w, input.up.w, input.size.x, input.bend.x, input.bend.y, input.bend.z, input.turns.zw, centre, halfBox);
				float2 box = SCRayBox(origin - centre, ray, halfBox);
				if (abs(boxDistance - box.x) < abs(boxDistance - box.y))
				{
					discard;
				}

				float limit = 1e9;
				uint2 pixel = min((uint2)input.positionCS.xy, (uint2)_FraumaVCDepthSize.xy - 1);
				float deviceDepth = LoadSceneDepth(pixel);
			#if UNITY_REVERSED_Z
				bool sky = deviceDepth <= 1e-7;
			#else
				bool sky = deviceDepth >= 1.0 - 1e-7;
			#endif
				if (!sky)
				{
					// Eye depth to distance along this ray.
					limit = LinearEyeDepth(deviceDepth, _ZBufferParams) / max(dot(direction, -UNITY_MATRIX_V[2].xyz), 1e-3);
				}
				if (_FraumaSCPlanet.x > 0.0)
				{
					// Sky seen through gaps in the ground below the horizon.
					float b = dot(camera, direction);
					float c = dot(camera, camera) - _FraumaSCPlanet.x * _FraumaSCPlanet.x;
					float discriminant = b * b - c;
					if (discriminant >= 0.0 && b < 0.0 && c > 0.0)
					{
						limit = min(limit, -b - sqrt(discriminant));
					}
				}
				if (max(box.x, 0.0) >= min(box.y, limit))
				{
					discard;
				}

				float pixelAngle = 2.0 / (abs(UNITY_MATRIX_P._m11) * _FraumaVCDepthSize.y);
				StylisedCloud cloud = SCMakeCloud(input.along.w, input.up.w, input.size.x, input.place.w, fmod(input.size.w, SC_VARIANTS), floor(input.size.w / SC_VARIANTS), input.bend.x, input.bend.y, input.turns.xy, input.bend.z, input.turns.zw, input.bend.w);
				float3 light = normalize(_MainLightPosition.xyz);
				float3 lightLocal = float3(dot(light, along), dot(light, up), dot(light, across));
				CloudTargets output;
				float hides;
				output.color = SCTrace(cloud, origin, ray, limit, pixelAngle, lightLocal, _MainLightColor.rgb * input.size.z, hides) * (input.size.y * _FraumaSCOpacity);
				output.cover = hides * input.size.y * _FraumaSCOpacity;
				return output;
			}
			ENDHLSL
		}

		Pass
		{
			Name "StylisedComposite"
			Blend One OneMinusSrcAlpha
			ColorMask RGB

			HLSLPROGRAM
			#pragma target 3.5
			#pragma vertex Vert
			#pragma fragment FragStylisedComposite

			TEXTURE2D_FLOAT(_FraumaSCPicture);

			float4 FragStylisedComposite(Varyings input) : SV_Target
			{
				return LOAD_TEXTURE2D(_FraumaSCPicture, (uint2)input.positionCS.xy);
			}
			ENDHLSL
		}

		Pass
		{
			Name "StylisedShadow"
			// Clouds one behind the other do not add up.
			Blend One One
			BlendOp Max

			HLSLPROGRAM
			#pragma target 3.5
			#pragma vertex VertShadow
			#pragma fragment FragShadow

			#include "StylisedClouds.hlsl"
			#include "CloudShadow.hlsl"

			#define SC_MAX_CLOUDS 128

			float4 _FraumaSCPlace[SC_MAX_CLOUDS]; // xyz middle of the base (world), w seed
			float4 _FraumaSCAlong[SC_MAX_CLOUDS]; // xyz direction of its length, w half length
			float4 _FraumaSCUp[SC_MAX_CLOUDS];    // xyz its up, w height
			float4 _FraumaSCSize[SC_MAX_CLOUDS];  // x half depth, y opacity, z shape + SC_VARIANTS * mirrored (1 along, 2 across, 3 both), w 1 / radius of its sideways curl
			float4 _FraumaSCShadowSun;     // xyz toward the sun, w height of the ground
			float _FraumaSCShadowSoftness; // in half lengths

			struct ShadowVaryings
			{
				float4 positionCS : SV_POSITION;
				float2 ground : TEXCOORD0;
				nointerpolation uint cloud : TEXCOORD1;
			};

			ShadowVaryings VertShadow(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
			{
				ShadowVaryings output;
				float3 along = _FraumaSCAlong[instanceID].xyz;
				float3 up = _FraumaSCUp[instanceID].xyz;
				float3 across = cross(along, up);
				uint face = vertexID / 6;
				uint corner = vertexID % 6;
				float2 quad = float2(corner == 1 || corner == 2 || corner == 4, corner == 2 || corner == 4 || corner == 5) * 2.0 - 1.0;
				float side = (face & 1) ? 1.0 : -1.0;
				float3 unit = face < 2 ? float3(side, quad) : (face < 4 ? float3(quad.x, side, quad.y) : float3(quad, side));
				float3 normal = side * (face < 2 ? along : (face < 4 ? up : across));
				float3 centre, halfBox;
				SCBounds(_FraumaSCAlong[instanceID].w, _FraumaSCUp[instanceID].w, _FraumaSCSize[instanceID].x, 0.0, _FraumaSCSize[instanceID].w, centre, halfBox);
				float3 local = centre + unit * halfBox;
				float3 position = _FraumaSCPlace[instanceID].xyz + along * local.x + up * local.y + across * local.z;
				float3 sun = _FraumaSCShadowSun.xyz;
				output.ground = position.xz - sun.xz * ((position.y - _FraumaSCShadowSun.w) / sun.y);
				output.cloud = instanceID;
				float2 ndc = (output.ground - _FraumaCloudShadowRect.xy) / _FraumaCloudShadowRect.zw * 2.0 - 1.0;
			#if UNITY_UV_STARTS_AT_TOP
				ndc.y = -ndc.y;
			#endif
				// The faces toward the sun cover the box's shadow exactly once; the others vanish.
				output.positionCS = dot(normal, sun) > 0.0 ? float4(ndc, 0.5, 1.0) : 0.0;
				return output;
			}

			float4 FragShadow(ShadowVaryings input) : SV_Target
			{
				uint i = input.cloud;
				float4 size = _FraumaSCSize[i];
				float3 along = _FraumaSCAlong[i].xyz;
				float3 up = _FraumaSCUp[i].xyz;
				float3 across = cross(along, up);
				float3 offset = float3(input.ground.x, _FraumaSCShadowSun.w, input.ground.y) - _FraumaSCPlace[i].xyz;
				float3 sun = _FraumaSCShadowSun.xyz;
				float3 origin = float3(dot(offset, along), dot(offset, up), dot(offset, across));
				float3 ray = float3(dot(sun, along), dot(sun, up), dot(sun, across));
				StylisedCloud cloud = SCMakeCloud(_FraumaSCAlong[i].w, _FraumaSCUp[i].w, size.x, _FraumaSCPlace[i].w, fmod(size.z, SC_VARIANTS), floor(size.z / SC_VARIANTS), 0.0, size.w, float2(1.0, 0.0), 0.0, float2(1.0, 0.0), 0.0);
				float3 centre, halfBox;
				SCBounds(_FraumaSCAlong[i].w, _FraumaSCUp[i].w, size.x, 0.0, size.w, centre, halfBox);
				float2 box = SCRayBox(origin - centre, ray, halfBox);
				// How deep into the cloud the ray gets is how dark its shadow is: soft at the edges without any blur.
				const int samples = 14;
				float deepest = 1.0;
				[loop]
				for (int n = 0; n < samples; n++)
				{
					deepest = min(deepest, SCBody(cloud, origin + ray * lerp(box.x, box.y, (n + 0.5) / samples)).x);
				}
				float soft = min(_FraumaSCShadowSoftness, SC_MARGIN);
				return smoothstep(soft * 0.5, -soft * 0.5, deepest) * size.y;
			}
			ENDHLSL
		}
	}
	Fallback Off
}
