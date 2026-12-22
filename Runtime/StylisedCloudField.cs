using System;
using UnityEngine;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloud"]/*'/>
	public struct StylisedCloud {
		public Vector3 Position;
		public Vector3 Along;
		public Vector3 Up;
		public float HalfLength;
		public float HalfDepth;
		public float Height;
		public float Seed;
		public int Variant;
		public int Mirror;
		public float Curl;
	}

	/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudField"]/*'/>
	public sealed class StylisedCloudField {
		public const int MaxClouds = 1024;
		public const int MaxDrawn = 128;
		public const float MaxCurl = 65f;
		const int Tries = 24;
		const int GapTries = 160;
		const int ShapeTries = 12;
		const int Heap = 0;
		const int Crescent = 3;

		StylisedCloudLayout layout;
		StylisedCloud[] clouds = Array.Empty<StylisedCloud>();
		bool built;
		readonly float[] distances = new float[MaxDrawn];
		readonly int[] order = new int[MaxDrawn];

		public readonly Vector4[] Place = new Vector4[MaxDrawn];
		public readonly Vector4[] Along = new Vector4[MaxDrawn];
		public readonly Vector4[] Up = new Vector4[MaxDrawn];
		public readonly Vector4[] Size = new Vector4[MaxDrawn];

		public ReadOnlySpan<StylisedCloud> Clouds => clouds;

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudField.Build"]/*'/>
		public void Build(in StylisedCloudLayout wanted) {
			if (built && layout.Equals(wanted)) {
				return;
			}
			layout = wanted;
			built = true;
			int count = Mathf.Clamp(wanted.Count, 0, MaxClouds);
			clouds = new StylisedCloud[count];
			var random = new Hash((uint)wanted.Seed);
			// Its own numbers, so that a cloud that changes shape moves no other.
			var reshape = new Hash((uint)wanted.Seed + 7919u);
			var lengths = new float[count];
			for (int i = 0; i < count; i++) {
				lengths[i] = Mathf.Lerp(wanted.MinLength, wanted.MaxLength, Mathf.Pow(random.Next(), wanted.SmallShare));
			}
			// Long ones first: the small ones then find room between them.
			Array.Sort(lengths);
			for (int i = 0; i < count; i++) {
				float length = lengths[count - 1 - i];
				var best = default(StylisedCloud);
				float bestRoom = -1f;
				// Placed after the longer ones, and none for those of middling length or more.
				float gap = layout.SmallGap * Mathf.Clamp01(2f - 4f * Mathf.InverseLerp(wanted.MinLength, Mathf.Max(wanted.MinLength + 1f, wanted.MaxLength), length));
				int tries = gap > 0f ? GapTries : Tries;
				for (int t = 0; t < tries && bestRoom < 1f; t++) {
					var candidate = Candidate(length, ref random);
					float room = Room(candidate, i, gap);
					if (room > bestRoom) {
						bestRoom = room;
						best = candidate;
					}
				}
				best.Variant = Unlike(best, i, ref reshape);
				clouds[i] = best;
			}
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudField.Gather"]/*'/>
		public int Gather(Vector3 camera, Quaternion patternToWorld, Vector3 drift, Vector4 area, float areaFade, float fadeEnd, float fadeStart = 0f, float farScale = 1f) {
			int count = 0;
			float growth = (farScale - 1f) / Mathf.Max(1f, fadeEnd - fadeStart);
			for (int i = 0; i < clouds.Length; i++) {
				ref readonly var cloud = ref clouds[i];
				var position = WorldPosition(cloud, camera, patternToWorld, drift);
				float distance = (position - camera).magnitude;
				if (distance - cloud.HalfLength * farScale > fadeEnd || Mask(position, area, areaFade) <= 0f) {
					continue;
				}
				if (count == MaxDrawn && distance >= distances[0]) {
					continue;
				}
				// Farthest first, so nearer clouds are drawn over them; when full, the farthest gives way.
				int at;
				if (count == MaxDrawn) {
					at = 0;
					while (at + 1 < count && distances[at + 1] > distance) {
						distances[at] = distances[at + 1];
						order[at] = order[at + 1];
						at++;
					}
				}
				else {
					at = count++;
					while (at > 0 && distances[at - 1] < distance) {
						distances[at] = distances[at - 1];
						order[at] = order[at - 1];
						at--;
					}
				}
				distances[at] = distance;
				order[at] = i;
			}
			for (int n = 0; n < count; n++) {
				ref readonly var cloud = ref clouds[order[n]];
				var position = WorldPosition(cloud, camera, patternToWorld, drift);
				var along = layout.Flat ? cloud.Along : patternToWorld * cloud.Along;
				var up = layout.Flat ? cloud.Up : patternToWorld * cloud.Up;
				// The whole cloud grows, so its arc gets wider too and it still turns as far from end to end.
				float scale = 1f + growth * Mathf.Clamp(distances[n] - fadeStart, 0f, Mathf.Max(1f, fadeEnd - fadeStart));
				Place[n] = new Vector4(position.x, position.y, position.z, cloud.Seed);
				Along[n] = new Vector4(along.x, along.y, along.z, cloud.HalfLength * scale);
				Up[n] = new Vector4(up.x, up.y, up.z, cloud.Height * scale);
				Size[n] = new Vector4(cloud.HalfDepth * scale, Mask(position, area, areaFade), cloud.Variant + StylisedCloudShapes.Variants * cloud.Mirror, cloud.Curl / scale);
			}
			return count;
		}

		Vector3 WorldPosition(in StylisedCloud cloud, Vector3 camera, Quaternion patternToWorld, Vector3 drift) {
			if (!layout.Flat) {
				return patternToWorld * cloud.Position;
			}
			float x = Wrap(cloud.Position.x + drift.x - camera.x), z = Wrap(cloud.Position.z + drift.z - camera.z);
			return new Vector3(camera.x + x, cloud.Position.y, camera.z + z);
		}

		// To the copy nearest to zero.
		float Wrap(float offset) => offset - layout.Tile * Mathf.Floor(offset / layout.Tile + 0.5f);

		static float Mask(Vector3 position, Vector4 area, float fade) {
			if (area.z <= 0f) {
				return 1f;
			}
			float x = area.z - Mathf.Abs(position.x - area.x), z = area.w - Mathf.Abs(position.z - area.y);
			return Mathf.Clamp01(Mathf.Min(x, z) / Mathf.Max(0.01f, fade));
		}

		StylisedCloud Candidate(float length, ref Hash random) {
			var cloud = new StylisedCloud { HalfLength = length * 0.5f, Seed = random.Next() * 512f };
			float level = layout.Level + layout.Spread * random.Next();
			Vector3 heading;
			if (layout.Flat) {
				cloud.Position = new Vector3((random.Next() - 0.5f) * layout.Tile, level, (random.Next() - 0.5f) * layout.Tile);
				cloud.Up = Vector3.up;
				heading = layout.Wind;
			}
			else {
				float y = 2f * random.Next() - 1f, turn = 2f * Mathf.PI * random.Next();
				float ring = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
				cloud.Up = new Vector3(ring * Mathf.Cos(turn), y, ring * Mathf.Sin(turn));
				cloud.Position = cloud.Up * level;
				// The way the wind carries it: around the wind axis.
				heading = Vector3.Cross(layout.Wind, cloud.Up);
			}
			if (heading.sqrMagnitude < 1e-6f) {
				heading = Vector3.Cross(cloud.Up, Mathf.Abs(cloud.Up.x) < 0.9f ? Vector3.right : Vector3.forward);
			}
			heading = heading.normalized;
			float angle = (2f * random.Next() - 1f) * layout.HeadingSpread * Mathf.Deg2Rad;
			cloud.Along = heading * Mathf.Cos(angle) + Vector3.Cross(cloud.Up, heading) * Mathf.Sin(angle);
			cloud.Height = length * layout.HeightRatio * Mathf.Lerp(0.8f, 1.4f, random.Next());
			cloud.HalfDepth = 0.5f * length * layout.DepthRatio * Mathf.Lerp(0.75f, 1.35f, random.Next());
			// The heavy shapes come first: large clouds lean to those, small ones to the streaks and scraps.
			// Undoing the power that made lengths, so that every shape comes up equally often.
			float share = Mathf.InverseLerp(layout.MinLength, Mathf.Max(layout.MinLength + 1f, layout.MaxLength), length);
			const int shapes = StylisedCloudShapes.Variants;
			float pick = (1f - Mathf.Pow(share, 1f / Mathf.Max(0.1f, layout.SmallShare))) * shapes + (random.Next() - 0.5f) * 0.45f * shapes;
			pick = pick < 0f ? -pick : pick > shapes ? 2f * shapes - pick : pick;
			cloud.Variant = Mathf.Clamp((int)pick, 0, shapes - 1);
			// Mirrored along (1), across (2) or both.
			cloud.Mirror = (int)(random.Next() * 4f) & 3;
			// Each lies in an arc. Around a planet it bends the way of the circle the wind carries it on, and always
			// clearly more than that circle, which is nearly straight far from the poles.
			float circle = 0f;
			float extra = 2f * random.Next() - 1f;
			if (!layout.Flat) {
				float tilt = Vector3.Dot(layout.Wind.normalized, cloud.Up);
				circle = tilt / (Mathf.Sqrt(Mathf.Max(1e-4f, 1f - tilt * tilt)) * level);
				extra = (0.7f + 0.3f * extra) * (tilt < 0f ? -1f : 1f);
			}
			// Long clouds bent like short ones look like bows.
			float most = Mathf.Lerp(MaxCurl, layout.LongCurl, share) * Mathf.Deg2Rad / length;
			cloud.Curl = Mathf.Clamp(circle + extra * layout.Curl * Mathf.Deg2Rad / length, -most, most);
			return cloud;
		}

		// The cloud's own shape, unless one of the same family (its two shapes look alike) is near, or it is long and a
		// crescent, which looks like a bow: then of a few others that suit its size, the one farthest from its kin.
		int Unlike(in StylisedCloud cloud, int placed, ref Hash random) {
			const int shapes = StylisedCloudShapes.Variants;
			float share = Mathf.InverseLerp(layout.MinLength, Mathf.Max(layout.MinLength + 1f, layout.MaxLength), 2f * cloud.HalfLength);
			bool isLong = share > 0.4f;
			float area = layout.Flat ? layout.Tile * layout.Tile : 4f * Mathf.PI * layout.Level * layout.Level;
			// Twice the mean distance between clouds.
			float near = 4f * area / Mathf.Max(1, clouds.Length);
			float middle = (1f - Mathf.Pow(share, 1f / Mathf.Max(0.1f, layout.SmallShare))) * shapes;
			int best = cloud.Variant;
			float farthest = isLong && best / 2 == Crescent ? -1f : Kin(cloud, best, placed);
			for (int t = 0; t < ShapeTries && farthest < near; t++) {
				int shape = Mathf.Clamp((int)(middle + (random.Next() - 0.5f) * 0.45f * shapes), 0, shapes - 1);
				// A long heap is a slab.
				if (isLong && (shape / 2 == Crescent || shape / 2 == Heap)) {
					continue;
				}
				float distance = Kin(cloud, shape, placed);
				if (distance > farthest) {
					farthest = distance;
					best = shape;
				}
			}
			return best;
		}

		// Squared distance to the nearest cloud placed so far whose shape is of the same family.
		float Kin(in StylisedCloud cloud, int shape, int placed) {
			float nearest = float.MaxValue;
			for (int i = 0; i < placed; i++) {
				ref readonly var other = ref clouds[i];
				if (other.Variant / 2 != shape / 2) {
					continue;
				}
				var offset = other.Position - cloud.Position;
				if (layout.Flat) {
					offset.x = Wrap(offset.x);
					offset.z = Wrap(offset.z);
				}
				nearest = Mathf.Min(nearest, offset.sqrMagnitude);
			}
			return nearest;
		}

		// 1 or more: clear of the clouds placed so far; below that, how much of the wanted gap there is.
		float Room(in StylisedCloud cloud, int placed, float gap) {
			float room = 2f;
			var across = Vector3.Cross(cloud.Up, cloud.Along);
			for (int i = 0; i < placed; i++) {
				ref readonly var other = ref clouds[i];
				var offset = other.Position - cloud.Position;
				if (layout.Flat) {
					offset.x = Wrap(offset.x);
					offset.z = Wrap(offset.z);
				}
				float x = Vector3.Dot(offset, cloud.Along) / (0.9f * (cloud.HalfLength + other.HalfLength));
				float z = Vector3.Dot(offset, across) / (1.3f * (cloud.HalfDepth + other.HalfDepth));
				float y = Vector3.Dot(offset, cloud.Up) / (cloud.HalfLength + other.HalfLength);
				room = Mathf.Min(room, x * x + z * z + y * y);
				if (gap > 0f) {
					float apart = cloud.HalfLength + other.HalfLength + gap;
					room = Mathf.Min(room, offset.sqrMagnitude / (apart * apart));
				}
			}
			return room;
		}

		// A small deterministic generator (PCG): the same sky on every machine.
		struct Hash {
			uint state;

			public Hash(uint seed) {
				state = seed * 747796405u + 2891336453u;
			}

			public float Next() {
				state = state * 747796405u + 2891336453u;
				uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
				return (((word >> 22) ^ word) >> 8) * (1f / 16777216f);
			}
		}
	}
}
