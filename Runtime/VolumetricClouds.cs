using System;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="CloudSettings"]/*'/>
	[Serializable]
	public sealed class CloudSettings {
		public bool enabled = true;
		public CloudType type = CloudType.Volumetric;
		public float baseAltitude = 50f;
		public float thickness = 40f;
		public float coverage = 0.5f;
		public float weatherStrength = 0.12f;
		public float density = 0.4f;
		public float shapeSize = 220f;
		public float detailSize = 35f;
		public float detailErosion = 0.2f;
		public float weatherSize = 1000f;
		public string albedo = "#FFFFFF";
		public float forwardAnisotropy = 0.7f;
		public float backAnisotropy = -0.25f;
		public float backWeight = 0.25f;
		public float sunScale = 1f;
		public float ambientScale = 1f;
		public float powder = 0.5f;
		public float windSpeed = 0.6f;
		public float windAngleDegrees = 30f;
		public float evolveSpeed = 0.1f;
		public float fadeStart = 120f;
		public float fadeEnd = 210f;
		public float lightDistance = 40f;
		public int steps = 48;
		public int lightSteps = 6;
		public int downsample = 2;
		public StylisedCloudSettings stylised = new StylisedCloudSettings();
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams"]/*'/>
	public struct VolumetricCloudParams {
		public const int MinSteps = 8;
		public const int MaxSteps = 128;
		public const int MaxLightSteps = 16;
		public const int MaxDownsample = 8;

		public bool Enabled;
		public CloudType Type;
		public bool Flat;
		public float GroundHeight;
		public Vector4 Shell;
		public Vector4 Shape;
		public Vector4 Cover;
		public Vector4 Scatter;
		public Vector4 Phase;
		public Vector4 AmbientTop;
		public Vector4 AmbientBottom;
		public Vector4 March;
		public float FadeEnd;
		public Vector4 Area;
		public float AreaFade;
		public Vector3 WindAxis;
		public float AngularSpeed;
		public Vector3 WindVelocity;
		public Vector3 EvolveVelocity;
		public int Downsample;
		public StylisedCloudParams Stylised;

		public float DetailTile => Shape.y > 0f ? 1f / Shape.y : 0f;

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams.From"]/*'/>
		public static VolumetricCloudParams From(CloudSettings clouds, Color ambientTopLinear, Color ambientBottomLinear, float planetRadius, Vector3 referenceUp) {
			float thickness = Mathf.Max(1f, clouds.thickness);
			float inner = Mathf.Max(0f, planetRadius) + Mathf.Max(0f, clouds.baseAltitude);
			var values = Common(clouds, ambientTopLinear, ambientBottomLinear, referenceUp);
			values.Enabled &= planetRadius > 0f;
			values.Shell = new Vector4(Mathf.Max(0f, planetRadius), inner, inner + thickness, 1f / thickness);
			values.WindAxis = WindAxisAt(referenceUp, clouds.windAngleDegrees);
			values.AngularSpeed = Mathf.Max(0f, clouds.windSpeed) / (inner + 0.5f * thickness);
			if (values.Type == CloudType.Stylised) {
				values.Stylised = StylisedCloudParams.From(clouds, ambientTopLinear, ambientBottomLinear, false, inner, planetRadius, values.WindAxis);
			}
			return values;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams.FromFlat"]/*'/>
		public static VolumetricCloudParams FromFlat(CloudSettings clouds, Color ambientTopLinear, Color ambientBottomLinear, float groundHeight) {
			float thickness = Mathf.Max(1f, clouds.thickness);
			float bottom = groundHeight + Mathf.Max(0f, clouds.baseAltitude);
			var values = Common(clouds, ambientTopLinear, ambientBottomLinear, Vector3.up);
			values.Flat = true;
			values.GroundHeight = groundHeight;
			// A planet radius of 0 tells the shader the layer is flat.
			values.Shell = new Vector4(0f, bottom, bottom + thickness, 1f / thickness);
			values.WindVelocity = WindDirectionAt(Vector3.up, clouds.windAngleDegrees) * Mathf.Max(0f, clouds.windSpeed);
			if (values.Type == CloudType.Stylised) {
				values.Stylised = StylisedCloudParams.From(clouds, ambientTopLinear, ambientBottomLinear, true, bottom, 0f, WindDirectionAt(Vector3.up, clouds.windAngleDegrees));
			}
			return values;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams.WithArea"]/*'/>
		public VolumetricCloudParams WithArea(Rect area, float edgeFade) {
			var copy = this;
			copy.Area = new Vector4(area.center.x, area.center.y, Mathf.Max(0.01f, area.width * 0.5f), Mathf.Max(0.01f, area.height * 0.5f));
			copy.AreaFade = Mathf.Max(0.01f, edgeFade);
			copy.Stylised = copy.Stylised.WithArea(copy.Area);
			return copy;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams.WithFade"]/*'/>
		public VolumetricCloudParams WithFade(float start, float end) {
			var copy = this;
			start = Mathf.Max(0f, start);
			end = Mathf.Max(start + 1f, end);
			copy.FadeEnd = end;
			copy.March.z = copy.Stylised.March.z = start;
			copy.March.w = copy.Stylised.March.w = 1f / (end - start);
			copy.Stylised.Base.w = end;
			return copy;
		}

		// Everything that does not depend on the layer's shape.
		static VolumetricCloudParams Common(CloudSettings clouds, Color ambientTopLinear, Color ambientBottomLinear, Vector3 referenceUp) {
			float fadeStart = Mathf.Max(0f, clouds.fadeStart);
			float fadeEnd = Mathf.Max(fadeStart + 1f, clouds.fadeEnd);
			var albedo = (ColorUtility.TryParseHtmlString(clouds.albedo, out var parsed) ? parsed : Color.white).linear;
			float ambientScale = Mathf.Max(0f, clouds.ambientScale);
			var windDirection = WindDirectionAt(referenceUp, clouds.windAngleDegrees);
			return new VolumetricCloudParams {
				Enabled = clouds.enabled && clouds.coverage > 0f && (clouds.density > 0f || clouds.type == CloudType.Stylised),
				Type = clouds.type,
				Shape = new Vector4(Frequency(clouds.shapeSize), Frequency(clouds.detailSize), Frequency(clouds.weatherSize), Mathf.Clamp01(clouds.detailErosion)),
				Cover = new Vector4(Mathf.Clamp01(clouds.coverage), Mathf.Clamp01(clouds.weatherStrength), Mathf.Max(0f, clouds.density), Mathf.Clamp01(clouds.powder)),
				Scatter = new Vector4(Mathf.Clamp01(albedo.r), Mathf.Clamp01(albedo.g), Mathf.Clamp01(albedo.b), Mathf.Max(0f, clouds.sunScale)),
				Phase = new Vector4(Mathf.Clamp(clouds.forwardAnisotropy, -0.95f, 0.95f), Mathf.Clamp(clouds.backAnisotropy, -0.95f, 0.95f), Mathf.Clamp01(clouds.backWeight), Mathf.Max(0.1f, clouds.lightDistance)),
				AmbientTop = (Vector4)(ambientTopLinear * ambientScale),
				AmbientBottom = (Vector4)(ambientBottomLinear * ambientScale),
				March = new Vector4(Mathf.Clamp(clouds.steps, MinSteps, MaxSteps), Mathf.Clamp(clouds.lightSteps, 1, MaxLightSteps), fadeStart, 1f / (fadeEnd - fadeStart)),
				FadeEnd = fadeEnd,
				EvolveVelocity = windDirection * Mathf.Max(0f, clouds.evolveSpeed),
				Downsample = Mathf.Clamp(clouds.downsample, 1, MaxDownsample)
			};
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams.WithQuality"]/*'/>
		public VolumetricCloudParams WithQuality(int quality) {
			var copy = this;
			copy.Stylised = copy.Stylised.WithQuality(quality);
			switch (quality) {
				case <= 0:
					copy.Enabled = false;
					break;
				case 1:
					copy.Downsample = Mathf.Clamp(Mathf.Max(copy.Downsample, 4), 1, MaxDownsample);
					copy.March.x = Mathf.Clamp(Mathf.Min(copy.March.x, 20f), MinSteps, MaxSteps);
					copy.March.y = Mathf.Clamp(Mathf.Min(copy.March.y, 3f), 1, MaxLightSteps);
					break;
				case 2:
					copy.Downsample = Mathf.Clamp(Mathf.Max(copy.Downsample, 3), 1, MaxDownsample);
					copy.March.x = Mathf.Clamp(Mathf.Min(copy.March.x, 32f), MinSteps, MaxSteps);
					copy.March.y = Mathf.Clamp(Mathf.Min(copy.March.y, 4f), 1, MaxLightSteps);
					break;
			}
			return copy;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams.WithBrightness"]/*'/>
		public VolumetricCloudParams WithBrightness(float brightness) {
			var copy = this;
			float b = Mathf.Max(0f, brightness);
			var light = new Vector4(b, b, b, 1f);
			copy.Scatter.w *= b;
			copy.AmbientTop *= b;
			copy.AmbientBottom *= b;
			copy.Stylised.Sun = Vector4.Scale(copy.Stylised.Sun, light);
			copy.Stylised.Top = Vector4.Scale(copy.Stylised.Top, light);
			copy.Stylised.Base = Vector4.Scale(copy.Stylised.Base, light);
			return copy;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams.WindDirectionAt"]/*'/>
		public static Vector3 WindDirectionAt(Vector3 referenceUp, float windAngleDegrees) {
			var up = referenceUp.sqrMagnitude > 1e-8f ? referenceUp.normalized : Vector3.up;
			float a = windAngleDegrees * Mathf.Deg2Rad;
			return Quaternion.FromToRotation(Vector3.up, up) * new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricCloudParams.WindAxisAt"]/*'/>
		public static Vector3 WindAxisAt(Vector3 referenceUp, float windAngleDegrees) {
			var up = referenceUp.sqrMagnitude > 1e-8f ? referenceUp.normalized : Vector3.up;
			return Vector3.Cross(up, WindDirectionAt(up, windAngleDegrees)).normalized;
		}

		static float Frequency(float size) => 1f / Mathf.Max(0.1f, size);
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricClouds"]/*'/>
	[AutoStaticsCleanup]
	public static partial class VolumetricClouds {
		static VolumetricCloudParams current;
		static float angle;
		static Vector3 evolveOffset;
		static Vector3 drift;
		static float churn;
		static double elapsed;
		static object owner;

		public static bool Active => current.Enabled;
		public static VolumetricCloudParams Current => current;
		public static float Angle => angle;
		public static Vector3 EvolveOffset => evolveOffset;
		public static Vector3 Drift => drift;
		public static float Churn => churn;

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricClouds.Elapsed"]/*'/>
		public static double Elapsed => elapsed;

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricClouds.PatternToWorld"]/*'/>
		public static Quaternion PatternToWorld => current.WindAxis.sqrMagnitude > 0.5f
			? Quaternion.AngleAxis(angle * Mathf.Rad2Deg, current.WindAxis)
			: Quaternion.identity;

		// The noise tiles, so a flat layer cuts through it at an angle that lines up with no axis: the slice never repeats.
		[NoAutoStaticsCleanup]
		static readonly Quaternion flatTilt = Quaternion.Euler(31.7f, 47.3f, 19.1f);

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricClouds.WorldToPattern"]/*'/>
		public static Matrix4x4 WorldToPattern => current.Flat
			? Matrix4x4.Rotate(flatTilt) * Matrix4x4.Translate(-drift)
			: Matrix4x4.Rotate(Quaternion.Inverse(PatternToWorld));

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricClouds.Publish"]/*'/>
		public static void Publish(object source, VolumetricCloudParams values) {
			owner = source;
			current = values;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricClouds.Advance"]/*'/>
		public static void Advance(float deltaTime) {
			if (!current.Enabled || deltaTime <= 0f) {
				return;
			}
			elapsed += deltaTime;
			angle = Mathf.Repeat(angle + current.AngularSpeed * deltaTime, 2f * Mathf.PI);
			drift += current.WindVelocity * deltaTime;
			churn = Mathf.Repeat(churn + current.Stylised.ChurnSpeed * deltaTime, 1f);
			float tile = current.DetailTile;
			var next = evolveOffset + current.EvolveVelocity * deltaTime;
			evolveOffset = tile > 0f
				? new Vector3(Mathf.Repeat(next.x, tile), Mathf.Repeat(next.y, tile), Mathf.Repeat(next.z, tile))
				: next;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="VolumetricClouds.Clear"]/*'/>
		public static void Clear(object source) {
			if (owner != source) {
				return;
			}
			owner = null;
			current = default;
		}
	}
}
