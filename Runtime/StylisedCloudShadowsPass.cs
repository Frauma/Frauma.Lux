using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudShadowsPass"]/*'/>
	sealed class StylisedCloudShadowsPass : ScriptableRenderPass {
		const int ShadowPass = 4;
		const int BoxVertices = 36;

		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
		static class Ids {
			public static readonly int Shadow = Shader.PropertyToID("_FraumaCloudShadow");
			public static readonly int Rect = Shader.PropertyToID("_FraumaCloudShadowRect");
			public static readonly int Sun = Shader.PropertyToID("_FraumaSCShadowSun");
			public static readonly int Softness = Shader.PropertyToID("_FraumaSCShadowSoftness");
		}

		sealed class DrawData {
			public Material Material;
			public MaterialPropertyBlock Block;
			public StylisedCloudField Field;
			public StylisedCloudShapes Shapes;
			public StylisedCloudParams Clouds;
			public Vector4 Area;
			public float AreaFade;
			public Vector3 Drift;
			public float Churn;
			public Vector4 Rect;
			public Vector4 Sun;
			public RenderTexture Target;
		}

		readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
		readonly StylisedCloudField field;
		readonly StylisedCloudShapes shapes;
		Material material;
		// Kept between frames, so cameras without clouds of their own still see the shadows.
		RenderTexture shadow;
		RTHandle handle;

		public StylisedCloudShadowsPass(StylisedCloudField cloudField, StylisedCloudShapes cloudShapes) {
			field = cloudField;
			shapes = cloudShapes;
			profilingSampler = new ProfilingSampler("Frauma Cloud Shadows");
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudShadowsPass.Setup"]/*'/>
		public bool Setup(Material cloudMaterial) {
			material = cloudMaterial;
			var clouds = VolumetricClouds.Current;
			int width = clouds.Stylised.ShadowSize;
			if (width <= 0 || clouds.Area.z <= 0f) {
				return false;
			}
			var rect = Covered(clouds);
			int height = Mathf.Clamp(Mathf.RoundToInt(width * rect.w / rect.z), 1, 8192);
			if (shadow == null || !shadow.IsCreated() || shadow.width != width || shadow.height != height) {
				Dispose();
				shadow = new RenderTexture(new RenderTextureDescriptor(width, height, GraphicsFormat.R8_UNorm, GraphicsFormat.None)) {
					name = "_FraumaCloudShadow",
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Clamp,
					hideFlags = HideFlags.HideAndDontSave
				};
				shadow.Create();
				handle = RTHandles.Alloc(shadow);
			}
			return true;
		}

		public void Dispose() {
			handle?.Release();
			handle = null;
			if (shadow == null) {
				return;
			}
			Shader.SetGlobalVector(Ids.Rect, Vector4.zero);
			shadow.Release();
			CoreUtils.Destroy(shadow);
			shadow = null;
		}

		// Least x and z, then the size: the area and as much again as a shadow can reach out of it.
		static Vector4 Covered(in VolumetricCloudParams clouds) {
			float margin = clouds.Stylised.Layout.MaxLength;
			return new Vector4(clouds.Area.x - clouds.Area.z - margin, clouds.Area.y - clouds.Area.w - margin, 2f * (clouds.Area.z + margin), 2f * (clouds.Area.w + margin));
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData) {
			var clouds = VolumetricClouds.Current;
			var lights = frameData.Get<UniversalLightData>();
			if (material == null || handle == null) {
				return;
			}
			var toSun = lights.mainLightIndex >= 0 ? -(Vector3)lights.visibleLights[lights.mainLightIndex].localToWorldMatrix.GetColumn(2) : Vector3.up;
			// A sun near the horizon would throw shadows across the whole map.
			toSun.y = Mathf.Max(toSun.y, 0.2f);
			toSun.Normalize();
			field.Build(clouds.Stylised.Layout);
			using (var builder = renderGraph.AddUnsafePass<DrawData>("Frauma Cloud Shadows", out var data, profilingSampler)) {
				data.Material = material;
				data.Block = block;
				data.Field = field;
				data.Shapes = shapes;
				data.Clouds = clouds.Stylised;
				data.Area = clouds.Area;
				data.AreaFade = clouds.AreaFade;
				data.Drift = VolumetricClouds.Drift;
				data.Churn = VolumetricClouds.Churn;
				data.Rect = Covered(clouds);
				data.Sun = new Vector4(toSun.x, toSun.y, toSun.z, clouds.GroundHeight);
				data.Target = shadow;
				builder.UseTexture(renderGraph.ImportTexture(handle), AccessFlags.Write);
				builder.AllowGlobalStateModification(true);
				builder.AllowPassCulling(false);
				builder.SetRenderFunc(static (DrawData d, UnsafeGraphContext context) => {
					context.cmd.SetRenderTarget(d.Target);
					context.cmd.ClearRenderTarget(false, true, Color.clear);
					context.cmd.SetGlobalVector(Ids.Rect, d.Rect);
					var c = d.Clouds;
					var middle = new Vector3(d.Area.x, 0f, d.Area.y);
					int count = d.Field.Gather(middle, Quaternion.identity, d.Drift, d.Area, d.AreaFade, 1e9f, 0f, 1f, c.Share, StylisedCloudField.MaxClouds);
					d.Block.Clear();
					StylisedCloudIds.SetBodies(d.Block, d.Shapes, c, d.Churn);
					d.Block.SetVector(Ids.Sun, d.Sun);
					d.Block.SetFloat(Ids.Softness, c.ShadowSoftness);
					for (int start = 0; start < count; start += StylisedCloudField.MaxDrawn) {
						int batch = d.Field.Batch(start);
						StylisedCloudIds.SetBatch(d.Block, d.Field);
						context.cmd.DrawProcedural(Matrix4x4.identity, d.Material, ShadowPass, MeshTopology.Triangles, BoxVertices, batch, d.Block);
					}
					context.cmd.SetGlobalTexture(Ids.Shadow, d.Target);
				});
			}
		}
	}
}
