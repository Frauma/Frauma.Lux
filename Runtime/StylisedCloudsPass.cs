using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudsFrame"]/*'/>
	sealed class StylisedCloudsFrame : ContextItem {
		public TextureHandle Picture;
		public TextureHandle Cover;

		public override void Reset() {
			Picture = TextureHandle.nullHandle;
			Cover = TextureHandle.nullHandle;
		}
	}

	// Shader values of the clouds' bodies, shared by the picture and the shadows.
	[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
	static class StylisedCloudIds {
		public static readonly int Place = Shader.PropertyToID("_FraumaSCPlace");
		public static readonly int Along = Shader.PropertyToID("_FraumaSCAlong");
		public static readonly int Up = Shader.PropertyToID("_FraumaSCUp");
		public static readonly int Size = Shader.PropertyToID("_FraumaSCSize");
		public static readonly int State = Shader.PropertyToID("_FraumaSCState");
		public static readonly int Shapes = Shader.PropertyToID("_FraumaSCShapes");
		public static readonly int Detail = Shader.PropertyToID("_FraumaSCDetail");
		public static readonly int Box = Shader.PropertyToID("_FraumaSCBox");
		public static readonly int Edge = Shader.PropertyToID("_FraumaSCEdge");

		public static void SetBatch(MaterialPropertyBlock block, StylisedCloudField field) {
			block.SetVectorArray(Place, field.Place);
			block.SetVectorArray(Along, field.Along);
			block.SetVectorArray(Up, field.Up);
			block.SetVectorArray(Size, field.Size);
			block.SetVectorArray(State, field.State);
		}

		public static void SetBodies(MaterialPropertyBlock block, StylisedCloudShapes shapes, in StylisedCloudParams clouds, float churn) {
			block.SetTexture(Shapes, shapes.Shapes);
			block.SetTexture(Detail, shapes.Detail);
			block.SetVector(Box, new Vector4(clouds.Box.x, clouds.Box.y, clouds.Box.z, churn));
			block.SetVector(Edge, clouds.Edge);
		}
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudsPass"]/*'/>
	sealed class StylisedCloudsPass : ScriptableRenderPass {
		const int StylisedPass = 2;
		const int BoxVertices = 36;

		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
		static class Ids {
			public static readonly int CameraDepth = Shader.PropertyToID("_CameraDepthTexture");
			public static readonly int DepthSize = Shader.PropertyToID("_FraumaVCDepthSize");
			public static readonly int Opacity = Shader.PropertyToID("_FraumaSCOpacity");
			public static readonly int Sun = Shader.PropertyToID("_FraumaSCSun");
			public static readonly int Top = Shader.PropertyToID("_FraumaSCTop");
			public static readonly int Base = Shader.PropertyToID("_FraumaSCBase");
			public static readonly int Light = Shader.PropertyToID("_FraumaSCLight");
			public static readonly int March = Shader.PropertyToID("_FraumaSCMarch");
			public static readonly int Planet = Shader.PropertyToID("_FraumaSCPlanet");
			public static readonly int Cover = Shader.PropertyToID("_FraumaCloudCover");
			public static readonly int CoverSize = Shader.PropertyToID("_FraumaCloudCoverSize");
		}

		sealed class DrawData {
			public Material Material;
			public MaterialPropertyBlock Block;
			public StylisedCloudField Field;
			public StylisedCloudShapes Shapes;
			public StylisedCloudParams Clouds;
			public Vector3 Camera;
			public Quaternion PatternToWorld;
			public Vector3 Drift;
			public Vector4 Area;
			public float AreaFade;
			public float Churn;
			public TextureHandle Depth;
			public Vector4 DepthSize;
			public LocalKeyword Morph;
		}

		sealed class CoverData {
			public TextureHandle Cover;
			public Vector4 Size;
		}

		readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
		readonly StylisedCloudField field;
		readonly StylisedCloudShapes shapes;
		readonly ProfilingSampler coverSampler = new ProfilingSampler("Frauma Cloud Cover");
		Material material;
		LocalKeyword morph;

		public StylisedCloudsPass(StylisedCloudField cloudField, StylisedCloudShapes cloudShapes) {
			field = cloudField;
			shapes = cloudShapes;
			profilingSampler = new ProfilingSampler("Frauma Stylised Clouds");
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudsPass.Setup"]/*'/>
		public bool Setup(Material cloudMaterial) {
			if (material != cloudMaterial) {
				material = cloudMaterial;
				morph = new LocalKeyword(cloudMaterial.shader, "FRAUMA_SC_MORPH");
			}
			return shapes.Ensure(VolumetricClouds.Current.Stylised.Box);
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData) {
			var resources = frameData.Get<UniversalResourceData>();
			if (material == null || resources.isActiveTargetBackBuffer || !resources.cameraDepthTexture.IsValid() || !resources.activeColorTexture.IsValid()) {
				return;
			}
			var clouds = VolumetricClouds.Current;
			if (!clouds.Enabled || clouds.Type != CloudType.Stylised || clouds.Stylised.Opacity <= 0f) {
				return;
			}
			var depthInfo = renderGraph.GetRenderTargetInfo(resources.cameraDepthTexture);
			if (depthInfo.width <= 0 || depthInfo.height <= 0) {
				return;
			}
			field.Build(clouds.Stylised.Layout);
			var cameraData = frameData.Get<UniversalCameraData>();
			// Only the player's view: the clouds would never come to rest between it and the Scene view.
			if (cameraData.cameraType == CameraType.Game && cameraData.renderType == CameraRenderType.Base && cameraData.targetTexture == null) {
				var camera = cameraData.camera;
				// Out to the corners of the picture.
				float half = Mathf.Tan(0.5f * camera.fieldOfView * Mathf.Deg2Rad);
				float viewAngle = Mathf.Atan(half * Mathf.Sqrt(1f + camera.aspect * camera.aspect));
				field.Follow(cameraData.worldSpaceCameraPos, camera.transform.forward, viewAngle, VolumetricClouds.PatternToWorld, VolumetricClouds.Elapsed, clouds.Stylised);
			}

			var desc = new TextureDesc(depthInfo.width, depthInfo.height) {
				name = "_FraumaStylisedClouds",
				format = GraphicsFormat.R16G16B16A16_SFloat,
				filterMode = FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp,
				clearBuffer = true,
				clearColor = Color.clear
			};
			var frame = frameData.GetOrCreate<StylisedCloudsFrame>();
			frame.Picture = renderGraph.CreateTexture(desc);
			desc.name = "_FraumaCloudCover";
			desc.format = GraphicsFormat.R8_UNorm;
			frame.Cover = renderGraph.CreateTexture(desc);
			var depthSize = new Vector4(depthInfo.width, depthInfo.height, 1f / depthInfo.width, 1f / depthInfo.height);

			using (var builder = renderGraph.AddRasterRenderPass<DrawData>("Frauma Stylised Clouds", out var data, profilingSampler)) {
				data.Material = material;
				data.Block = block;
				data.Field = field;
				data.Shapes = shapes;
				data.Clouds = clouds.Stylised;
				data.Camera = cameraData.worldSpaceCameraPos;
				data.PatternToWorld = VolumetricClouds.PatternToWorld;
				data.Drift = VolumetricClouds.Drift;
				data.Area = clouds.Area;
				data.AreaFade = clouds.AreaFade;
				data.Churn = VolumetricClouds.Churn;
				data.Depth = resources.cameraDepthTexture;
				data.DepthSize = depthSize;
				data.Morph = morph;

				builder.UseTexture(resources.cameraDepthTexture);
				builder.SetRenderAttachment(frame.Picture, 0, AccessFlags.ReadWrite);
				builder.SetRenderAttachment(frame.Cover, 1, AccessFlags.ReadWrite);
				builder.AllowGlobalStateModification(true);
				builder.SetRenderFunc(static (DrawData d, RasterGraphContext context) => {
					var c = d.Clouds;
					int count = d.Field.Gather(d.Camera, d.PatternToWorld, d.Drift, d.Area, d.AreaFade, c.Base.w, c.March.z, c.FarScale, c.Share, c.MaxDrawn);
					if (count == 0) {
						return;
					}
					d.Block.Clear();
					StylisedCloudIds.SetBodies(d.Block, d.Shapes, c, d.Churn);
					d.Block.SetFloat(Ids.Opacity, c.Opacity);
					d.Block.SetVector(Ids.Sun, c.Sun);
					d.Block.SetVector(Ids.Top, c.Top);
					d.Block.SetVector(Ids.Base, c.Base);
					d.Block.SetVector(Ids.Light, c.Light);
					d.Block.SetVector(Ids.March, c.March);
					d.Block.SetVector(Ids.Planet, new Vector4(c.PlanetRadius, 0f, 0f, 0f));
					d.Block.SetTexture(Ids.CameraDepth, (RTHandle)d.Depth);
					d.Block.SetVector(Ids.DepthSize, d.DepthSize);
					context.cmd.SetKeyword(d.Material, d.Morph, d.Field.Morphing > 0);
					for (int start = 0; start < count; start += StylisedCloudField.MaxDrawn) {
						int batch = d.Field.Batch(start);
						StylisedCloudIds.SetBatch(d.Block, d.Field);
						context.cmd.DrawProcedural(Matrix4x4.identity, d.Material, StylisedPass, MeshTopology.Triangles, BoxVertices, batch, d.Block);
					}
				});
			}

			// Not a raster pass on purpose: the graph would join those before and after into one native pass, as nothing tells it
			// that the sky reads the cover.
			using (var builder = renderGraph.AddUnsafePass<CoverData>("Frauma Cloud Cover", out var data, coverSampler)) {
				data.Cover = frame.Cover;
				data.Size = depthSize;
				builder.UseTexture(frame.Cover);
				builder.AllowGlobalStateModification(true);
				builder.SetRenderFunc(static (CoverData d, UnsafeGraphContext context) => {
					context.cmd.SetGlobalTexture(Ids.Cover, d.Cover);
					context.cmd.SetGlobalVector(Ids.CoverSize, d.Size);
				});
			}
		}
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudsCompositePass"]/*'/>
	sealed class StylisedCloudsCompositePass : ScriptableRenderPass {
		const int CompositePass = 3;

		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
		static class Ids {
			public static readonly int BlitScaleBias = Shader.PropertyToID("_BlitScaleBias");
			public static readonly int Picture = Shader.PropertyToID("_FraumaSCPicture");
			public static readonly int CoverSize = Shader.PropertyToID("_FraumaCloudCoverSize");
		}

		sealed class CompositeData {
			public Material Material;
			public MaterialPropertyBlock Block;
			public TextureHandle Picture;
		}

		readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
		Material material;

		public StylisedCloudsCompositePass() {
			profilingSampler = new ProfilingSampler("Frauma Stylised Clouds Composite");
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudsCompositePass.Setup"]/*'/>
		public void Setup(Material cloudMaterial) => material = cloudMaterial;

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData) {
			if (!frameData.Contains<StylisedCloudsFrame>()) {
				return;
			}
			var frame = frameData.Get<StylisedCloudsFrame>();
			if (!frame.Picture.IsValid()) {
				return;
			}
			var resources = frameData.Get<UniversalResourceData>();
			using (var builder = renderGraph.AddRasterRenderPass<CompositeData>("Frauma Stylised Clouds Composite", out var data, profilingSampler)) {
				data.Material = material;
				data.Block = block;
				data.Picture = frame.Picture;
				builder.UseTexture(frame.Picture);
				// Not read here, but this keeps it from being reused before the sky has been drawn.
				builder.UseTexture(frame.Cover);
				builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
				builder.AllowGlobalStateModification(true);
				builder.SetRenderFunc(static (CompositeData d, RasterGraphContext context) => {
					// From here on no camera has a cover until the next one has drawn its own.
					context.cmd.SetGlobalVector(Ids.CoverSize, Vector4.zero);
					d.Block.Clear();
					d.Block.SetVector(Ids.BlitScaleBias, new Vector4(1f, 1f, 0f, 0f));
					d.Block.SetTexture(Ids.Picture, (RTHandle)d.Picture);
					context.cmd.DrawProcedural(Matrix4x4.identity, d.Material, CompositePass, MeshTopology.Triangles, 3, 1, d.Block);
				});
			}
			frame.Reset();
		}
	}
}
