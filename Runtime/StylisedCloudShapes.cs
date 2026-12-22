using System;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudShapes"]/*'/>
	public sealed class StylisedCloudShapes : IDisposable {
		public const string ShaderResource = "StylisedCloudBake";
		// As SC_VARIANTS in StylisedCloudShapes.hlsl.
		public const int Variants = 20;
		public const int Width = 160;
		public const int Height = 64;
		public const int Depth = 80;
		public const int DetailSize = 128;
		const int Group = 4;

		[NoAutoStaticsCleanup]
		static class Ids {
			public static readonly int Shapes = Shader.PropertyToID("_Shapes");
			public static readonly int Detail = Shader.PropertyToID("_Detail");
			public static readonly int Cell = Shader.PropertyToID("_Cell");
			public static readonly int Box = Shader.PropertyToID("_Box");
		}

		RenderTexture shapes;
		RenderTexture detail;
		Vector2 baked;
		bool failed;

		public RenderTexture Shapes => shapes;
		public RenderTexture Detail => detail;

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudShapes.Ensure"]/*'/>
		public bool Ensure(Vector2 box) {
			if (shapes != null && detail != null && shapes.IsCreated() && detail.IsCreated() && baked == box) {
				return true;
			}
			if (failed) {
				return false;
			}
			var shader = SystemInfo.supportsComputeShaders ? Resources.Load<ComputeShader>(ShaderResource) : null;
			if (shader == null || !shader.HasKernel("BakeShapes") || !shader.HasKernel("BakeDetail")) {
				failed = true;
				Debug.LogWarning($"[Frauma.Lux] Stylised clouds need compute shaders and Resources/{ShaderResource}.compute; they stay off.");
				return false;
			}
			if (shapes == null) {
				shapes = Volume("StylisedCloudShapes", Width, Height, Depth * Variants, GraphicsFormat.R16_SFloat, TextureWrapMode.Clamp);
			}
			if (detail == null) {
				detail = Volume("StylisedCloudDetail", DetailSize, DetailSize, DetailSize, GraphicsFormat.R16G16_SFloat, TextureWrapMode.Repeat);
			}
			if (!shapes.Create() || !detail.Create()) {
				failed = true;
				Debug.LogWarning("[Frauma.Lux] Could not create the stylised clouds' volumes; the clouds stay off.");
				return false;
			}
			int kernel = shader.FindKernel("BakeShapes");
			shader.SetVector(Ids.Box, box);
			shader.SetTexture(kernel, Ids.Shapes, shapes);
			for (int i = 0; i < Variants; i++) {
				shader.SetInts(Ids.Cell, Width, Height, Depth, i);
				shader.Dispatch(kernel, Width / Group, Height / Group, Depth / Group);
			}
			kernel = shader.FindKernel("BakeDetail");
			shader.SetTexture(kernel, Ids.Detail, detail);
			shader.Dispatch(kernel, DetailSize / Group, DetailSize / Group, DetailSize / Group);
			baked = box;
			return true;
		}

		public void Dispose() {
			Release(ref shapes);
			Release(ref detail);
			failed = false;
		}

		static RenderTexture Volume(string name, int width, int height, int depth, GraphicsFormat format, TextureWrapMode wrap) {
			return new RenderTexture(new RenderTextureDescriptor(width, height) {
				dimension = TextureDimension.Tex3D,
				volumeDepth = depth,
				graphicsFormat = format,
				depthStencilFormat = GraphicsFormat.None,
				msaaSamples = 1,
				enableRandomWrite = true
			}) {
				name = name,
				wrapMode = wrap,
				filterMode = FilterMode.Bilinear,
				hideFlags = HideFlags.HideAndDontSave
			};
		}

		static void Release(ref RenderTexture texture) {
			if (texture == null) {
				return;
			}
			texture.Release();
			CoreUtils.Destroy(texture);
			texture = null;
		}
	}
}
