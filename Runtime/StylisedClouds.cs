using System;
using UnityEngine;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="CloudType"]/*'/>
	public enum CloudType {
		Volumetric = 0,
		Stylised = 1
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudSettings"]/*'/>
	[Serializable]
	public sealed class StylisedCloudSettings {
		public float spacing = 40f;
		public float smallGap = 0f;
		public float minLength = 16f;
		public float maxLength = 105f;
		public float smallShare = 2.2f;
		public float heightRatio = 0.32f;
		public float depthRatio = 0.56f;
		public float altitudeSpread = 14f;
		public float headingSpreadDegrees = 24f;
		public float curlDegrees = 50f;
		public float longCurlDegrees = 65f;
		public float levelSlackDegrees = 25f;
		public float morphSeconds = 20f;
		public float farScale = 1f;
		public float billowSize = 18f;
		public float billowDepth = 0.15f;
		public float wispShare = 0.34f;
		public float wispWidth = 0.09f;
		public float edgePixels = 1.25f;
		public string sunTint = "#E2EEFF";
		public string shadeTint = "#B4EAFF";
		public string baseTint = "#98D2FF";
		public float shadeBrightness = 2.7f;
		public float groundBounce = 0.05f;
		public float lightReach = 0.12f;
		public float softness = 0.22f;
		public float edgeLight = 0.5f;
		public float glow = 0.04f;
		public float halo = 0.1f;
		public int steps = 96;
		public int lightSteps = 6;
		public int maxDrawn = StylisedCloudField.MaxDrawn;
		public int shadowSize = 0;
		public float shadowSoftness = 0.12f;
		public int seed = 7;
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudLayout"]/*'/>
	public struct StylisedCloudLayout : IEquatable<StylisedCloudLayout> {
		public bool Flat;
		public float Level;
		public float Spread;
		public float Tile;
		public float TileZ;
		public int Count;
		public float MinLength;
		public float MaxLength;
		public float SmallShare;
		public float HeightRatio;
		public float DepthRatio;
		public float HeadingSpread;
		public float Curl;
		public float LongCurl;
		public float SmallGap;
		public Vector3 Wind;
		public int Seed;

		public bool Equals(StylisedCloudLayout other) {
			return Flat == other.Flat && Level == other.Level && Spread == other.Spread && Tile == other.Tile && TileZ == other.TileZ && Count == other.Count
				&& MinLength == other.MinLength && MaxLength == other.MaxLength && SmallShare == other.SmallShare && HeightRatio == other.HeightRatio
				&& DepthRatio == other.DepthRatio && HeadingSpread == other.HeadingSpread && Curl == other.Curl && LongCurl == other.LongCurl && SmallGap == other.SmallGap && Wind.Equals(other.Wind) && Seed == other.Seed;
		}

		public override bool Equals(object obj) => obj is StylisedCloudLayout other && Equals(other);

		public override int GetHashCode() => HashCode.Combine(Level, Tile, Count, MinLength, MaxLength, Wind, Seed);
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudParams"]/*'/>
	public struct StylisedCloudParams {
		public const int MinSteps = 12;
		public const int MaxSteps = 160;
		public const int MaxLightSteps = 12;

		public StylisedCloudLayout Layout;
		public float Density;
		public float Share;
		public float Opacity;
		public int MaxDrawn;
		public int ShadowSize;
		public float ShadowSoftness;
		public float PlanetRadius;
		public float ChurnSpeed;
		public float FarScale;
		public float LevelSlack;
		public float MorphSeconds;
		public Vector4 Box;
		public Vector4 Edge;
		public Vector4 Sun;
		public Vector4 Top;
		public Vector4 Base;
		public Vector4 Light;
		public Vector4 March;

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudParams.From"]/*'/>
		public static StylisedCloudParams From(CloudSettings clouds, Color ambientTopLinear, Color ambientBottomLinear, bool flat, float level, float planetRadius, Vector3 wind) {
			var s = clouds.stylised ?? new StylisedCloudSettings();
			float fadeStart = Mathf.Max(0f, clouds.fadeStart);
			float fadeEnd = Mathf.Max(fadeStart + 1f, clouds.fadeEnd);
			float minLength = Mathf.Max(1f, s.minLength);
			float maxLength = Mathf.Max(minLength, s.maxLength);
			float spread = Mathf.Max(0f, s.altitudeSpread);
			float spacing = Mathf.Max(2f, s.spacing);
			float farScale = Mathf.Clamp(s.farScale, 1f, 3f);
			// Wide enough that a cloud and its copy one tile further are never both near enough to be seen.
			float tile = flat ? 2f * fadeEnd + maxLength * farScale : 0f;
			float middle = level + 0.5f * spread;
			float area = flat ? tile * tile : 4f * Mathf.PI * middle * middle;
			float density = Mathf.Clamp01(clouds.coverage) / (spacing * spacing);
			float heightRatio = Mathf.Clamp(s.heightRatio, 0.05f, 1f);
			float depthRatio = Mathf.Clamp(s.depthRatio, 0.05f, 1f);
			float billowSize = Mathf.Max(1f, s.billowSize);
			var albedo = Parse(clouds.albedo, Color.white);
			var sunlit = Parse(s.sunTint, Color.white);
			var shade = Parse(s.shadeTint, Color.white);
			var under = Parse(s.baseTint, Color.white);
			float ambientScale = Mathf.Max(0f, clouds.ambientScale) * Mathf.Max(0f, s.shadeBrightness);
			float bounce = Mathf.Clamp01(s.groundBounce);
			var top = albedo * shade * ambientTopLinear * ambientScale;
			var bottom = albedo * Color.Lerp(under * ambientTopLinear, ambientBottomLinear, bounce) * ambientScale;
			var sun = albedo * sunlit * Mathf.Max(0f, clouds.sunScale);
			return new StylisedCloudParams {
				Layout = new StylisedCloudLayout {
					Flat = flat,
					Level = level,
					Spread = spread,
					Tile = tile,
					Count = Mathf.Clamp(Mathf.RoundToInt(density * area), 0, StylisedCloudField.MaxClouds),
					MinLength = minLength,
					MaxLength = maxLength,
					SmallShare = Mathf.Clamp(s.smallShare, 0.1f, 8f),
					HeightRatio = heightRatio,
					DepthRatio = depthRatio,
					HeadingSpread = Mathf.Clamp(s.headingSpreadDegrees, 0f, 90f),
					Curl = Mathf.Clamp(s.curlDegrees, 0f, StylisedCloudField.MaxCurl),
					SmallGap = Mathf.Max(0f, s.smallGap),
					LongCurl = Mathf.Clamp(s.longCurlDegrees, 0f, StylisedCloudField.MaxCurl),
					Wind = flat ? wind : Vector3.zero,
					Seed = s.seed
				},
				Density = density,
				Share = 1f,
				Opacity = 1f,
				MaxDrawn = Mathf.Clamp(s.maxDrawn, 1, StylisedCloudField.MaxClouds),
				ShadowSize = flat ? Mathf.Clamp(s.shadowSize, 0, 8192) : 0,
				ShadowSoftness = Mathf.Clamp(s.shadowSoftness, 0.01f, 0.5f),
				PlanetRadius = flat ? 0f : Mathf.Max(0f, planetRadius),
				FarScale = farScale,
				LevelSlack = Mathf.Clamp(s.levelSlackDegrees, 5f, 90f),
				MorphSeconds = Mathf.Max(1f, s.morphSeconds),
				// The billows' tile drifts through the clouds, a whole tile per wrap.
				ChurnSpeed = Mathf.Max(0f, clouds.evolveSpeed) / billowSize,
				// A cloud is 2 long in the shapes' own space.
				Box = new Vector4(2f * heightRatio, depthRatio, 0.5f / StylisedCloudShapes.Depth, 0f),
				Edge = new Vector4(billowSize, Mathf.Clamp(s.billowDepth, 0f, 0.5f), Mathf.Clamp(s.wispWidth, 0.005f, 0.3f), Mathf.Clamp01(s.wispShare)),
				Sun = new Vector4(sun.r, sun.g, sun.b, Mathf.Clamp(s.lightReach, 0.01f, 1f)),
				Top = new Vector4(top.r, top.g, top.b, Mathf.Clamp(s.edgePixels, 0.5f, 8f)),
				Base = new Vector4(bottom.r, bottom.g, bottom.b, fadeEnd),
				Light = new Vector4(Mathf.Clamp(s.softness, 0.01f, 1f), Mathf.Max(0f, s.edgeLight), Mathf.Max(0f, s.glow), Mathf.Max(0f, s.halo)),
				March = new Vector4(Mathf.Clamp(s.steps, MinSteps, MaxSteps), Mathf.Clamp(s.lightSteps, 2, MaxLightSteps), fadeStart, 1f / (fadeEnd - fadeStart))
			};
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudParams.WithArea"]/*'/>
		public StylisedCloudParams WithArea(Vector4 area) {
			var copy = this;
			if (!Layout.Flat) {
				return copy;
			}
			copy.Layout.Tile = 2f * area.z;
			copy.Layout.TileZ = 2f * area.w;
			copy.Layout.Count = Mathf.Clamp(Mathf.RoundToInt(Density * copy.Layout.Tile * copy.Layout.TileZ), 0, StylisedCloudField.MaxClouds);
			return copy;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudParams.WithQuality"]/*'/>
		public StylisedCloudParams WithQuality(int quality) {
			var copy = this;
			if (quality == 1) {
				copy.March.x = Mathf.Max(MinSteps, Mathf.Min(copy.March.x, 56f));
				copy.March.y = Mathf.Min(copy.March.y, 4f);
			}
			else if (quality == 2) {
				copy.March.x = Mathf.Max(MinSteps, Mathf.Min(copy.March.x, 76f));
				copy.March.y = Mathf.Min(copy.March.y, 5f);
			}
			return copy;
		}

		static Color Parse(string hex, Color fallback) => (ColorUtility.TryParseHtmlString(hex, out var parsed) ? parsed : fallback).linear;
	}
}
