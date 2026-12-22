using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudsPass"]/*'/>
	sealed class StylisedCloudsPass : ScriptableRenderPass {
		const int StylisedPass = 2;
		const int BoxVertices = 36;

		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
		static class Ids {
			public static readonly int CameraDepth = Shader.PropertyToID("_CameraDepthTexture");
			public static readonly int DepthSize = Shader.PropertyToID("_FraumaVCDepthSize");
			public static readonly int Place = Shader.PropertyToID("_FraumaSCPlace");
			public static readonly int Along = Shader.PropertyToID("_FraumaSCAlong");
			public static readonly int Up = Shader.PropertyToID("_FraumaSCUp");
			public static readonly int Size = Shader.PropertyToID("_FraumaSCSize");
			public static readonly int State = Shader.PropertyToID("_FraumaSCState");
			public static readonly int Shapes = Shader.PropertyToID("_FraumaSCShapes");
			public static readonly int Detail = Shader.PropertyToID("_FraumaSCDetail");
			public static readonly int Box = Shader.PropertyToID("_FraumaSCBox");
			public static readonly int Edge = Shader.PropertyToID("_FraumaSCEdge");
			public static readonly int Sun = Shader.PropertyToID("_FraumaSCSun");
			public static readonly int Top = Shader.PropertyToID("_FraumaSCTop");
			public static readonly int Base = Shader.PropertyToID("_FraumaSCBase");
			public static readonly int Light = Shader.PropertyToID("_FraumaSCLight");
			public static readonly int March = Shader.PropertyToID("_FraumaSCMarch");
			public static readonly int Planet = Shader.PropertyToID("_FraumaSCPlanet");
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
		}

		readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
		readonly StylisedCloudField field = new StylisedCloudField();
		readonly StylisedCloudShapes shapes = new StylisedCloudShapes();
		Material material;

		public StylisedCloudsPass() {
			profilingSampler = new ProfilingSampler("Frauma Stylised Clouds");
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudsPass.Setup"]/*'/>
		public bool Setup(Material cloudMaterial) {
			material = cloudMaterial;
			return shapes.Ensure(VolumetricClouds.Current.Stylised.Box);
		}

		public void Dispose() => shapes.Dispose();

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData) {
			var resources = frameData.Get<UniversalResourceData>();
			if (material == null || resources.isActiveTargetBackBuffer || !resources.cameraDepthTexture.IsValid() || !resources.activeColorTexture.IsValid()) {
				return;
			}
			var clouds = VolumetricClouds.Current;
			if (!clouds.Enabled || clouds.Type != CloudType.Stylised) {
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
				data.DepthSize = new Vector4(depthInfo.width, depthInfo.height, 1f / depthInfo.width, 1f / depthInfo.height);

				builder.UseTexture(resources.cameraDepthTexture);
				builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
				builder.SetRenderFunc(static (DrawData d, RasterGraphContext context) => {
					var c = d.Clouds;
					int count = d.Field.Gather(d.Camera, d.PatternToWorld, d.Drift, d.Area, d.AreaFade, c.Base.w, c.March.z, c.FarScale);
					if (count == 0) {
						return;
					}
					d.Block.Clear();
					d.Block.SetVectorArray(Ids.Place, d.Field.Place);
					d.Block.SetVectorArray(Ids.Along, d.Field.Along);
					d.Block.SetVectorArray(Ids.Up, d.Field.Up);
					d.Block.SetVectorArray(Ids.Size, d.Field.Size);
					d.Block.SetVectorArray(Ids.State, d.Field.State);
					d.Block.SetTexture(Ids.Shapes, d.Shapes.Shapes);
					d.Block.SetTexture(Ids.Detail, d.Shapes.Detail);
					d.Block.SetVector(Ids.Box, new Vector4(c.Box.x, c.Box.y, c.Box.z, d.Churn));
					d.Block.SetVector(Ids.Edge, c.Edge);
					d.Block.SetVector(Ids.Sun, c.Sun);
					d.Block.SetVector(Ids.Top, c.Top);
					d.Block.SetVector(Ids.Base, c.Base);
					d.Block.SetVector(Ids.Light, c.Light);
					d.Block.SetVector(Ids.March, c.March);
					d.Block.SetVector(Ids.Planet, new Vector4(c.PlanetRadius, 0f, 0f, 0f));
					d.Block.SetTexture(Ids.CameraDepth, (RTHandle)d.Depth);
					d.Block.SetVector(Ids.DepthSize, d.DepthSize);
					context.cmd.DrawProcedural(Matrix4x4.identity, d.Material, StylisedPass, MeshTopology.Triangles, BoxVertices, count, d.Block);
				});
			}
		}
	}
}
