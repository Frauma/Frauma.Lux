using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudsFeature"]/*'/>
	[DisallowMultipleRendererFeature("Frauma Volumetric Clouds")]
	public sealed class VolumetricCloudsFeature : ScriptableRendererFeature {
		public const string ShaderName = "Hidden/Frauma/Lux/VolumetricClouds";

		[SerializeField] Shader shader;
		[SerializeField] Texture3D noise;
		[SerializeField] RenderPassEvent passEvent = RenderPassEvent.AfterRenderingSkybox;

		public Shader Shader { get => shader; set => shader = value; }
		public Texture3D Noise { get => noise; set => noise = value; }

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudsFeature.PassEvent"]/*'/>
		public RenderPassEvent PassEvent {
			get => passEvent;
			set {
				passEvent = value;
				if (pass != null) {
					pass.renderPassEvent = value;
				}
				if (stylisedPass != null) {
					stylisedPass.renderPassEvent = TraceEvent(value);
					stylisedComposite.renderPassEvent = value;
				}
			}
		}

		Material material;
		VolumetricCloudsPass pass;
		StylisedCloudsPass stylisedPass;
		StylisedCloudsCompositePass stylisedComposite;
		StylisedCloudShadowsPass stylisedShadows;
		StylisedCloudShapes shapes;

		// The sky hides its stars behind the clouds, so they are traced before it is drawn.
		static RenderPassEvent TraceEvent(RenderPassEvent composite) => composite < RenderPassEvent.BeforeRenderingSkybox ? composite : RenderPassEvent.BeforeRenderingSkybox;

		public override void Create() {
			stylisedShadows?.Dispose();
			shapes?.Dispose();
			shapes = new StylisedCloudShapes();
			var field = new StylisedCloudField();
			// By default clouds are far: a fog pass that should lie over them must run after this event.
			pass = new VolumetricCloudsPass {
				renderPassEvent = passEvent
			};
			stylisedPass = new StylisedCloudsPass(field, shapes) {
				renderPassEvent = TraceEvent(passEvent)
			};
			stylisedComposite = new StylisedCloudsCompositePass {
				renderPassEvent = passEvent
			};
			stylisedShadows = new StylisedCloudShadowsPass(field, shapes) {
				renderPassEvent = RenderPassEvent.BeforeRenderingPrePasses
			};
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData) {
			bool stylised = VolumetricClouds.Current.Type == CloudType.Stylised;
			// Only the volumetric clouds sample the noise.
			if (!VolumetricClouds.Active || pass == null || (noise == null && !stylised)) {
				return;
			}
			var cameraType = renderingData.cameraData.cameraType;
			if (cameraType != CameraType.Game && cameraType != CameraType.SceneView) {
				return;
			}
			if (renderingData.cameraData.renderType == CameraRenderType.Overlay || renderingData.cameraData.camera.orthographic) {
				return;
			}
			if (!EnsureMaterial()) {
				return;
			}
			if (stylised) {
				if (!stylisedPass.Setup(material)) {
					return;
				}
				if (stylisedShadows.Setup(material)) {
					renderer.EnqueuePass(stylisedShadows);
				}
				stylisedPass.ConfigureInput(ScriptableRenderPassInput.Depth);
				stylisedPass.requiresIntermediateTexture = true;
				renderer.EnqueuePass(stylisedPass);
				stylisedComposite.Setup(material);
				stylisedComposite.requiresIntermediateTexture = true;
				renderer.EnqueuePass(stylisedComposite);
				return;
			}
			pass.Setup(material, noise);
			pass.ConfigureInput(ScriptableRenderPassInput.Depth);
			pass.requiresIntermediateTexture = true;
			renderer.EnqueuePass(pass);
		}

		protected override void Dispose(bool disposing) {
			stylisedShadows?.Dispose();
			shapes?.Dispose();
			CoreUtils.Destroy(material);
			material = null;
		}

		bool EnsureMaterial() {
			if (material != null) {
				return true;
			}
			if (shader == null || !shader.isSupported) {
				return false;
			}
			material = CoreUtils.CreateEngineMaterial(shader);
			return material != null;
		}
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudsPass"]/*'/>
	sealed class VolumetricCloudsPass : ScriptableRenderPass {
		const int MarchPass = 0;
		const int CompositePass = 1;

		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
		static class Ids {
			public static readonly int BlitScaleBias = Shader.PropertyToID("_BlitScaleBias");
			public static readonly int CameraDepth = Shader.PropertyToID("_CameraDepthTexture");
			public static readonly int DepthSize = Shader.PropertyToID("_FraumaVCDepthSize");
			public static readonly int Noise = Shader.PropertyToID("_FraumaVCNoise");
			public static readonly int Shell = Shader.PropertyToID("_FraumaVCShell");
			public static readonly int Shape = Shader.PropertyToID("_FraumaVCShape");
			public static readonly int Cover = Shader.PropertyToID("_FraumaVCCover");
			public static readonly int Scatter = Shader.PropertyToID("_FraumaVCScatter");
			public static readonly int Phase = Shader.PropertyToID("_FraumaVCPhase");
			public static readonly int AmbientTop = Shader.PropertyToID("_FraumaVCAmbientTop");
			public static readonly int AmbientBottom = Shader.PropertyToID("_FraumaVCAmbientBottom");
			public static readonly int March = Shader.PropertyToID("_FraumaVCMarch");
			public static readonly int Area = Shader.PropertyToID("_FraumaVCArea");
			public static readonly int AreaFade = Shader.PropertyToID("_FraumaVCAreaFade");
			public static readonly int Evolve = Shader.PropertyToID("_FraumaVCEvolve");
			public static readonly int Rotation = Shader.PropertyToID("_FraumaVCRotation");
			public static readonly int CloudTex = Shader.PropertyToID("_FraumaVCTex");
			public static readonly int CloudTexSize = Shader.PropertyToID("_FraumaVCTexSize");
		}

		sealed class MarchData {
			public Material Material;
			public MaterialPropertyBlock Block;
			public Texture3D Noise;
			public VolumetricCloudParams Clouds;
			public Vector4 Evolve;
			public Matrix4x4 Rotation;
			public TextureHandle Depth;
			public Vector4 DepthSize;
		}

		sealed class CompositeData {
			public Material Material;
			public MaterialPropertyBlock Block;
			public TextureHandle Clouds;
			public TextureHandle Depth;
			public Vector4 CloudSize;
			public Vector4 DepthSize;
		}

		readonly MaterialPropertyBlock marchBlock = new MaterialPropertyBlock();
		readonly MaterialPropertyBlock compositeBlock = new MaterialPropertyBlock();
		Material material;
		Texture3D noise;

		public VolumetricCloudsPass() {
			profilingSampler = new ProfilingSampler("Frauma Volumetric Clouds");
		}

		public void Setup(Material cloudMaterial, Texture3D cloudNoise) {
			material = cloudMaterial;
			noise = cloudNoise;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData) {
			var resources = frameData.Get<UniversalResourceData>();
			if (material == null || noise == null || resources.isActiveTargetBackBuffer || !resources.cameraDepthTexture.IsValid() || !resources.activeColorTexture.IsValid()) {
				return;
			}
			var clouds = VolumetricClouds.Current;
			if (!clouds.Enabled) {
				return;
			}

			var depthInfo = renderGraph.GetRenderTargetInfo(resources.cameraDepthTexture);
			if (depthInfo.width <= 0 || depthInfo.height <= 0) {
				return;
			}
			int width = Mathf.Max(1, depthInfo.width / clouds.Downsample);
			int height = Mathf.Max(1, depthInfo.height / clouds.Downsample);
			var depthSize = new Vector4(depthInfo.width, depthInfo.height, 1f / depthInfo.width, 1f / depthInfo.height);
			var cloudSize = new Vector4(width, height, 1f / width, 1f / height);
			var evolve = VolumetricClouds.EvolveOffset;

			var desc = new TextureDesc(width, height) {
				name = "_FraumaVolumetricClouds",
				format = GraphicsFormat.R16G16B16A16_SFloat,
				filterMode = FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp,
				clearBuffer = false
			};
			var cloudTexture = renderGraph.CreateTexture(desc);

			using (var builder = renderGraph.AddRasterRenderPass<MarchData>("Frauma Volumetric Clouds March", out var data, profilingSampler)) {
				data.Material = material;
				data.Block = marchBlock;
				data.Noise = noise;
				data.Clouds = clouds;
				data.Evolve = new Vector4(evolve.x, evolve.y, evolve.z, clouds.FadeEnd);
				// The shader samples the noise in pattern space: world positions turned (or moved) back by the wind.
				data.Rotation = VolumetricClouds.WorldToPattern;
				data.Depth = resources.cameraDepthTexture;
				data.DepthSize = depthSize;

				builder.UseTexture(resources.cameraDepthTexture);
				builder.SetRenderAttachment(cloudTexture, 0, AccessFlags.WriteAll);
				builder.SetRenderFunc(static (MarchData d, RasterGraphContext context) => {
					var c = d.Clouds;
					d.Block.Clear();
					d.Block.SetVector(Ids.BlitScaleBias, new Vector4(1f, 1f, 0f, 0f));
					d.Block.SetTexture(Ids.Noise, d.Noise);
					d.Block.SetVector(Ids.Shell, c.Shell);
					d.Block.SetVector(Ids.Shape, c.Shape);
					d.Block.SetVector(Ids.Cover, c.Cover);
					d.Block.SetVector(Ids.Scatter, c.Scatter);
					d.Block.SetVector(Ids.Phase, c.Phase);
					d.Block.SetVector(Ids.AmbientTop, c.AmbientTop);
					d.Block.SetVector(Ids.AmbientBottom, c.AmbientBottom);
					d.Block.SetVector(Ids.March, c.March);
					d.Block.SetVector(Ids.Area, c.Area);
					d.Block.SetFloat(Ids.AreaFade, c.AreaFade);
					d.Block.SetVector(Ids.Evolve, d.Evolve);
					d.Block.SetMatrix(Ids.Rotation, d.Rotation);
					d.Block.SetTexture(Ids.CameraDepth, (RTHandle)d.Depth);
					d.Block.SetVector(Ids.DepthSize, d.DepthSize);
					context.cmd.DrawProcedural(Matrix4x4.identity, d.Material, MarchPass, MeshTopology.Triangles, 3, 1, d.Block);
				});
			}

			using (var builder = renderGraph.AddRasterRenderPass<CompositeData>("Frauma Volumetric Clouds Composite", out var data, profilingSampler)) {
				data.Material = material;
				data.Block = compositeBlock;
				data.Clouds = cloudTexture;
				data.Depth = resources.cameraDepthTexture;
				data.CloudSize = cloudSize;
				data.DepthSize = depthSize;

				builder.UseTexture(cloudTexture);
				builder.UseTexture(resources.cameraDepthTexture);
				builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
				builder.SetRenderFunc(static (CompositeData d, RasterGraphContext context) => {
					d.Block.Clear();
					d.Block.SetVector(Ids.BlitScaleBias, new Vector4(1f, 1f, 0f, 0f));
					d.Block.SetTexture(Ids.CloudTex, (RTHandle)d.Clouds);
					d.Block.SetVector(Ids.CloudTexSize, d.CloudSize);
					d.Block.SetTexture(Ids.CameraDepth, (RTHandle)d.Depth);
					d.Block.SetVector(Ids.DepthSize, d.DepthSize);
					context.cmd.DrawProcedural(Matrix4x4.identity, d.Material, CompositePass, MeshTopology.Triangles, 3, 1, d.Block);
				});
			}
		}
	}
}
