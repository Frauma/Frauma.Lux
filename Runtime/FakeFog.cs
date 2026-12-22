using UnityEngine;
using UnityEngine.Rendering;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="FakeFog"]/*'/>
	[ExecuteAlways]
	[DisallowMultipleComponent]
	public class FakeFog : MonoBehaviour {
		private static readonly int ColorId = Shader.PropertyToID("_FakeFogColor");
		private static readonly int DensityId = Shader.PropertyToID("_FakeFogDensity");
		private static readonly int ProbeBlendId = Shader.PropertyToID("_FakeFogProbeBlend");
		private static readonly int LightingId = Shader.PropertyToID("_FakeFogLighting");
		private static readonly int ObjectToWorldId = Shader.PropertyToID("_FakeFogObjectToWorld");
		private static readonly Vector3Int LightingSize = new Vector3Int(32, 16, 32);

		private static readonly Vector3[] Corners = {
			new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f),
			new Vector3(-0.5f, 0.5f, -0.5f), new Vector3(0.5f, 0.5f, -0.5f),
			new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f),
			new Vector3(-0.5f, 0.5f, 0.5f), new Vector3(0.5f, 0.5f, 0.5f)
		};
		private static readonly int[] Faces = {
			0, 3, 1, 3, 0, 2,
			4, 5, 7, 4, 7, 6,
			0, 4, 6, 0, 6, 2,
			1, 3, 7, 1, 7, 5,
			0, 1, 5, 0, 5, 4,
			2, 6, 7, 2, 7, 3
		};

		public Color color = new Color(0.6f, 0.6f, 0.65f);
		[Range(0f, 1f)] public float density = 0.2f;
		[Range(0f, 1f)] public float probeBlend;

		private Material material;
		private Mesh mesh;
		private MaterialPropertyBlock properties;
		private ComputeShader lightingShader;
		private int lightingKernel;
		private RenderTexture lighting;

		void OnEnable() {
			material = new Material(Shader.Find("Frauma/Lux/FakeFog")) { hideFlags = HideFlags.DontSave };
			mesh = new Mesh { name = "Fake Fog", hideFlags = HideFlags.DontSave };
			mesh.SetVertices(Corners);
			mesh.SetTriangles(Faces, 0);
			mesh.RecalculateBounds();
			properties = new MaterialPropertyBlock();
			lightingShader = Resources.Load<ComputeShader>("FakeFogLighting");
			lightingKernel = lightingShader.FindKernel("Fill");
			lighting = new RenderTexture(LightingSize.x, LightingSize.y, 0, RenderTextureFormat.ARGBHalf) {
				name = "Fake Fog Lighting",
				hideFlags = HideFlags.DontSave,
				dimension = TextureDimension.Tex3D,
				volumeDepth = LightingSize.z,
				enableRandomWrite = true
			};
			lighting.Create();
			RenderPipelineManager.beginCameraRendering += Draw;
		}

		void OnDisable() {
			RenderPipelineManager.beginCameraRendering -= Draw;
			if (Application.isPlaying) {
				Destroy(material);
				Destroy(mesh);
				Destroy(lighting);
			}
			else {
				DestroyImmediate(material);
				DestroyImmediate(mesh);
				DestroyImmediate(lighting);
			}
			material = null;
			mesh = null;
			lighting = null;
		}

		void Draw(ScriptableRenderContext context, Camera camera) {
			if (camera.cameraType == CameraType.Preview)
				return;

			Matrix4x4 matrix = transform.localToWorldMatrix;
			Vector3 extents = new Vector3(
				Mathf.Abs(matrix.m00) + Mathf.Abs(matrix.m01) + Mathf.Abs(matrix.m02),
				Mathf.Abs(matrix.m10) + Mathf.Abs(matrix.m11) + Mathf.Abs(matrix.m12),
				Mathf.Abs(matrix.m20) + Mathf.Abs(matrix.m21) + Mathf.Abs(matrix.m22)
			) * 0.5f;

			properties.SetVector(ColorId, color.linear);
			properties.SetFloat(DensityId, density);
			properties.SetFloat(ProbeBlendId, probeBlend);
			properties.SetTexture(LightingId, lighting);
			if (probeBlend > 0f) {
				CommandBuffer cmd = CommandBufferPool.Get("Fake Fog Lighting");
				ProbeReferenceVolume.instance.BindAPVRuntimeResources(cmd, true);
				cmd.SetComputeTextureParam(lightingShader, lightingKernel, LightingId, lighting);
				cmd.SetComputeMatrixParam(lightingShader, ObjectToWorldId, matrix);
				cmd.SetComputeVectorParam(lightingShader, ColorId, color.linear);
				cmd.SetComputeFloatParam(lightingShader, ProbeBlendId, probeBlend);
				cmd.DispatchCompute(lightingShader, lightingKernel, LightingSize.x / 4, LightingSize.y / 4, LightingSize.z / 4);
				context.ExecuteCommandBuffer(cmd);
				CommandBufferPool.Release(cmd);
			}
			RenderParams renderParams = new RenderParams(material) {
				camera = camera,
				layer = gameObject.layer,
				worldBounds = new Bounds(matrix.GetColumn(3), extents * 2f),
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
			Graphics.RenderMesh(renderParams, mesh, 0, matrix);
		}

		void OnDrawGizmosSelected() {
			Gizmos.color = color;
			Gizmos.matrix = transform.localToWorldMatrix;
			Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
		}
	}
}
