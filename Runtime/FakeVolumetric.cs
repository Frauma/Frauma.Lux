using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Frauma.Lux {
	public enum FakeVolumetricSamples {
		[InspectorName("8")] Eight = 8,
		[InspectorName("16")] Sixteen = 16,
		[InspectorName("32")] ThirtyTwo = 32,
		[InspectorName("64")] SixtyFour = 64
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="FakeVolumetric"]/*'/>
	[ExecuteAlways]
	[DisallowMultipleComponent]
	[RequireComponent(typeof(Light))]
	public partial class FakeVolumetric : MonoBehaviour {
		private const int Segments = 32;
		private const int Rings = 8;
		private const int ShadowResolution = 1024;

		private static readonly int ColorId = Shader.PropertyToID("_FakeVolumetricColor");
		private static readonly int ShapeId = Shader.PropertyToID("_FakeVolumetricShape");
		private static readonly int DensityId = Shader.PropertyToID("_FakeVolumetricDensity");
		private static readonly int NearClipId = Shader.PropertyToID("_FakeVolumetricNearClip");
		private static readonly int CookieId = Shader.PropertyToID("_FakeVolumetricCookie");
		private static readonly int SampleCountId = Shader.PropertyToID("_FakeVolumetricSampleCount");
		private static readonly int FrameIndexId = Shader.PropertyToID("_FakeVolumetricFrameIndex");
		private static readonly int ShadowMapId = Shader.PropertyToID("_FakeVolumetricShadowMap");
		private static readonly int ShadowWorldToLightId = Shader.PropertyToID("_FakeVolumetricShadowWorldToLight");
		private static readonly int ShadowProjectionId = Shader.PropertyToID("_FakeVolumetricShadowProjection");

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="FakeVolumetric.OnDrawShadowCasters"]/*'/>
		[AutoStaticsCleanup]
		public static System.Action<CommandBuffer, Material> OnDrawShadowCasters;

		[Min(0f)] public float density = 0.03f;
		[Min(0f)] public float nearClip;
		public Texture2D cookie;
		public FakeVolumetricSamples samples = FakeVolumetricSamples.Eight;
		public bool shadows;

		private Material material;
		private Material casterMaterial;
		private Mesh mesh;
		private RenderTexture shadowMap;
		private MaterialPropertyBlock properties;
		private Vector3 boundsCenter;
		private float boundsSize;
		private Vector4 shadowProjection;
		private bool baked;

		void OnEnable() {
			material = new Material(Shader.Find("Frauma/Lux/FakeVolumetric")) { hideFlags = HideFlags.DontSave };
			Bake();
			RenderPipelineManager.beginContextRendering += RenderShadows;
			RenderPipelineManager.beginCameraRendering += Draw;
		}

		void OnDisable() {
			RenderPipelineManager.beginContextRendering -= RenderShadows;
			RenderPipelineManager.beginCameraRendering -= Draw;
			baked = false;
			Release(material);
			Release(casterMaterial);
			Release(mesh);
			Release(shadowMap);
			material = null;
			casterMaterial = null;
			mesh = null;
			shadowMap = null;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="FakeVolumetric.Bake"]/*'/>
		public void Bake() {
			if (!enabled || !gameObject.activeInHierarchy)
				return;

			Light source = GetComponent<Light>();
			bool spot = source.type == LightType.Spot;
			baked = spot || source.type == LightType.Point;
			if (!baked) {
				Debug.LogWarning($"[FakeVolumetric] {source.type} lights are not supported, so nothing is baked for {name}. Use a Spot or Point light.", this);
				return;
			}

			Color color = source.color.linear * source.intensity;
			if (source.useColorTemperature)
				color *= Mathf.CorrelatedColorTemperatureToRGB(source.colorTemperature);

			float halfAngle = source.spotAngle * 0.5f * Mathf.Deg2Rad;
			float cosOuter = Mathf.Cos(halfAngle);
			float cosInner = Mathf.Cos(source.innerSpotAngle * 0.5f * Mathf.Deg2Rad);
			float angleScale = spot ? 1f / Mathf.Max(0.0001f, cosInner - cosOuter) : 0f;
			float angleOffset = spot ? -cosOuter * angleScale : 1f;

			if (properties == null)
				properties = new MaterialPropertyBlock();
			properties.SetVector(ColorId, color);
			properties.SetVector(ShapeId, new Vector4(source.range, cosOuter, angleScale, angleOffset));

			bool useCookie = spot && cookie != null;
			material.SetKeyword(new LocalKeyword(material.shader, "_COOKIE"), useCookie);
			if (useCookie)
				properties.SetTexture(CookieId, cookie);
			else if (cookie != null)
				Debug.LogWarning($"[FakeVolumetric] Cookies only work on Spot lights, so {cookie.name} is ignored on {name}.", this);

			bool useShadows = spot && shadows;
			material.SetKeyword(new LocalKeyword(material.shader, "_SHADOWS"), useShadows);
			if (useShadows) {
				if (shadowMap == null) {
					shadowMap = new RenderTexture(ShadowResolution, ShadowResolution, 0, RenderTextureFormat.RHalf) { name = "Fake Volumetric Shadows", hideFlags = HideFlags.DontSave };
					casterMaterial = new Material(Shader.Find("Frauma/Lux/FakeVolumetricShadowCaster")) { hideFlags = HideFlags.DontSave, enableInstancing = true };
				}
				properties.SetTexture(ShadowMapId, shadowMap);
				shadowProjection = new Vector4(1f / Mathf.Tan(halfAngle), 1f / source.range);
			}
			else {
				if (shadows)
					Debug.LogWarning($"[FakeVolumetric] Shadows only work on Spot lights, so {name} has none.", this);
				Release(shadowMap);
				Release(casterMaterial);
				shadowMap = null;
				casterMaterial = null;
			}

			if (mesh == null)
				mesh = new Mesh { name = "Fake Volumetric", hideFlags = HideFlags.DontSave };
			BuildHull(source.range, spot, halfAngle);
			boundsCenter = mesh.bounds.center;
			boundsSize = mesh.bounds.extents.magnitude * 2f;
		}

		void RenderShadows(ScriptableRenderContext context, List<Camera> cameras) {
			if (!baked || shadowMap == null)
				return;

			transform.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
			CommandBuffer cmd = CommandBufferPool.Get("Fake Volumetric Shadows");
			cmd.SetRenderTarget(shadowMap);
			cmd.ClearRenderTarget(false, true, Color.white);
			cmd.SetGlobalMatrix(ShadowWorldToLightId, Matrix4x4.TRS(position, rotation, Vector3.one).inverse);
			cmd.SetGlobalVector(ShadowProjectionId, shadowProjection);
			OnDrawShadowCasters?.Invoke(cmd, casterMaterial);
			context.ExecuteCommandBuffer(cmd);
			CommandBufferPool.Release(cmd);
		}

		void Draw(ScriptableRenderContext context, Camera camera) {
			if (!baked || camera.cameraType == CameraType.Preview)
				return;

			transform.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
			properties.SetFloat(DensityId, density);
			properties.SetFloat(NearClipId, nearClip);
			properties.SetFloat(SampleCountId, (int)samples);
			bool temporal = camera.TryGetComponent(out UniversalAdditionalCameraData cameraData) && cameraData.antialiasing == AntialiasingMode.TemporalAntiAliasing;
			properties.SetFloat(FrameIndexId, temporal ? Time.frameCount % 8 : 0);
			RenderParams renderParams = new RenderParams(material) {
				camera = camera,
				layer = gameObject.layer,
				worldBounds = new Bounds(position + rotation * boundsCenter, Vector3.one * boundsSize),
				matProps = properties,
				shadowCastingMode = ShadowCastingMode.Off,
				receiveShadows = false,
				motionVectorMode = MotionVectorGenerationMode.ForceNoMotion,
				lightProbeUsage = LightProbeUsage.Off,
				reflectionProbeUsage = ReflectionProbeUsage.Off,
				renderingLayerMask = 0xFFFFFFFF,
#if UNITY_EDITOR
				overrideSceneCullingMask = true,
				sceneCullingMask = gameObject.sceneCullingMask,
#endif
			};
			Graphics.RenderMesh(renderParams, mesh, 0, Matrix4x4.TRS(position, rotation, Vector3.one));
		}

		void BuildHull(float range, bool spot, float halfAngle) {
			float firstPolar;
			float polarStep;
			Vector3 start;
			if (spot) {
				firstPolar = Mathf.Atan(Mathf.Tan(halfAngle) / Mathf.Cos(Mathf.PI / Segments));
				polarStep = firstPolar / Rings;
				start = Vector3.zero;
			}
			else {
				polarStep = Mathf.PI / (Rings + 1);
				firstPolar = Mathf.PI - polarStep;
				start = new Vector3(0f, 0f, -range);
			}

			List<Vector3> vertices = new List<Vector3>(Rings * Segments + 2) { start };
			for (int ring = 0; ring < Rings; ring++) {
				float polar = firstPolar - ring * polarStep;
				float radius = Mathf.Sin(polar) * range;
				float z = Mathf.Cos(polar) * range;
				for (int segment = 0; segment < Segments; segment++) {
					float azimuth = segment * 2f * Mathf.PI / Segments;
					vertices.Add(new Vector3(Mathf.Cos(azimuth) * radius, Mathf.Sin(azimuth) * radius, z));
				}
			}
			int pole = vertices.Count;
			vertices.Add(new Vector3(0f, 0f, range));

			List<int> triangles = new List<int>(Rings * Segments * 6);
			int lastRing = 1 + (Rings - 1) * Segments;
			for (int segment = 0; segment < Segments; segment++) {
				int next = (segment + 1) % Segments;
				triangles.Add(0);
				triangles.Add(1 + next);
				triangles.Add(1 + segment);

				for (int ring = 0; ring < Rings - 1; ring++) {
					int a = 1 + ring * Segments + segment;
					int b = 1 + ring * Segments + next;
					triangles.Add(a);
					triangles.Add(b);
					triangles.Add(b + Segments);
					triangles.Add(a);
					triangles.Add(b + Segments);
					triangles.Add(a + Segments);
				}

				triangles.Add(lastRing + segment);
				triangles.Add(lastRing + next);
				triangles.Add(pole);
			}

			mesh.Clear();
			mesh.SetVertices(vertices);
			mesh.SetTriangles(triangles, 0);
			mesh.RecalculateBounds();
		}

		static void Release(Object owned) {
			if (owned == null)
				return;

			if (Application.isPlaying)
				Destroy(owned);
			else
				DestroyImmediate(owned);
		}
	}
}
