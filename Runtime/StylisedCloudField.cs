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
		public float Slant;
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
		// 1 / tan of the angle around the planet at which most clouds are seen.
		const float RingCurl = 0.6f;
		const int Crescent = 3;
		// Moving farther than this (as an angle around the planet) in one step is a jump, not a walk.
		const float JumpDegrees = 12f;
		// Near the zenith no way is level, so the slack widens to a quarter turn between these sines of the elevation (45 to 70 degrees).
		const float StrictBelow = 0.707f;
		const float FreeAbove = 0.94f;
		// At most this many clouds morph at a time.
		public const int MostMorphing = 3;
		const float UnseenSeconds = 3f;

		StylisedCloudLayout layout;
		StylisedCloud[] clouds = Array.Empty<StylisedCloud>();
		bool built;
		// Over flat ground and at rest 0, else how far a cloud has changed from the body it had into the one it has, below 1.
		float[] morph = Array.Empty<float>();
		Vector3[] past = Array.Empty<Vector3>();
		int[] pastMirror = Array.Empty<int>();
		// The way each cloud first lay: its billows keep to that when its heading changes, so they never turn.
		Vector3[] still = Array.Empty<Vector3>();
		float[] unseen = Array.Empty<float>();
		bool following;
		double followedAt;
		Vector3 followedFrom;
		// Negative, so that sorting them puts the farthest first.
		readonly float[] distances = new float[MaxClouds];
		readonly int[] order = new int[MaxClouds];
		int gathered;
		int skipped;
		View view;

		// What the last Gather was asked for, for the batches after the first.
		struct View {
			public Vector3 Camera;
			public Quaternion PatternToWorld;
			public Vector3 Drift;
			public Vector4 Area;
			public float AreaFade;
			public float FadeStart;
			public float FadeEnd;
			public float FarScale;
			public float Share;
		}

		public readonly Vector4[] Place = new Vector4[MaxDrawn];
		public readonly Vector4[] Along = new Vector4[MaxDrawn];
		public readonly Vector4[] Up = new Vector4[MaxDrawn];
		public readonly Vector4[] Size = new Vector4[MaxDrawn];
		public readonly Vector4[] State = new Vector4[MaxDrawn];

		public ReadOnlySpan<StylisedCloud> Clouds => clouds;

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudField.Morphing"]/*'/>
		public int Morphing { get; private set; }

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudField.Build"]/*'/>
		public void Build(in StylisedCloudLayout wanted) {
			if (built && layout.Equals(wanted)) {
				return;
			}
			layout = wanted;
			built = true;
			int count = Mathf.Clamp(wanted.Count, 0, MaxClouds);
			clouds = new StylisedCloud[count];
			morph = new float[count];
			past = new Vector3[count];
			pastMirror = new int[count];
			still = new Vector3[count];
			unseen = new float[count];
			following = false;
			Morphing = 0;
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
				still[i] = best.Along;
			}
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudField.Follow"]/*'/>
		public void Follow(Vector3 viewer, Vector3 look, float viewAngle, Quaternion patternToWorld, double time, in StylisedCloudParams p) {
			if (layout.Flat || clouds.Length == 0 || viewer.sqrMagnitude < 1e-6f) {
				return;
			}
			var worldToPattern = Quaternion.Inverse(patternToWorld);
			viewer = worldToPattern * viewer;
			look = worldToPattern * look;
			var zenith = viewer.normalized;
			float passed = (float)(time - followedAt);
			bool settle = !following || passed < 0f || Vector3.Dot(zenith, followedFrom) < Mathf.Cos(JumpDegrees * Mathf.Deg2Rad);
			following = true;
			followedAt = time;
			followedFrom = zenith;
			float step = passed / Mathf.Max(0.1f, p.MorphSeconds);
			float sight = SightAngle(viewer.magnitude, p.PlanetRadius, p.Base.w);
			for (int i = 0; i < clouds.Length; i++) {
				ref var cloud = ref clouds[i];
				if (!Level(cloud, zenith, out var level)) {
					continue;
				}
				var offset = cloud.Position - viewer;
				float distance = offset.magnitude;
				float scale = Scale(distance, p.March.z, p.Base.w, p.FarScale);
				if (settle || IsHidden(cloud, zenith, scale, sight)) {
					cloud.Along = level;
					Rest(i);
					unseen[i] = 0f;
					continue;
				}
				// End for end is as level, but upside down: that is only put right where nobody sees it.
				float turned = Mathf.Acos(Mathf.Clamp(Vector3.Dot(cloud.Along, level), -1f, 1f)) * Mathf.Rad2Deg;
				float slant = Mathf.Min(turned, 180f - turned);
				float height = Vector3.Dot(offset, zenith) / Mathf.Max(1f, distance);
				float slack = Mathf.Lerp(p.LevelSlack, 90f, Mathf.InverseLerp(StrictBelow, FreeAbove, height));
				float wide = Mathf.Asin(Mathf.Clamp01(cloud.HalfLength * scale / Mathf.Max(1f, distance)));
				bool seen = Vector3.Dot(look, offset) > distance * Mathf.Cos(Mathf.Min(Mathf.PI, viewAngle + wide));
				unseen[i] = seen ? 0f : unseen[i] + passed;
				if (unseen[i] > UnseenSeconds) {
					// Nobody is looking: no need to morph.
					if (turned > 0.5f * slack) {
						cloud.Along = level;
					}
					Rest(i);
				}
				else if (morph[i] > 0f) {
					// Always to the end, even if another way is level by now: from there it may start again.
					morph[i] += step;
					if (morph[i] >= 1f) {
						Rest(i);
					}
				}
				else if (slant > slack && Morphing < MostMorphing) {
					past[i] = cloud.Along;
					pastMirror[i] = cloud.Mirror;
					cloud.Along = level;
					// End for end, so that no head seems to swing around to its new place.
					cloud.Mirror ^= 1;
					morph[i] = Mathf.Clamp(step, 1e-4f, 0.99f);
					Morphing++;
				}
			}
		}

		void Rest(int i) {
			if (morph[i] > 0f) {
				morph[i] = 0f;
				Morphing--;
			}
		}

		// The way along which a cloud lies level in the sky seen from under `zenith`, give or take its own slant. False
		// straight above or below, where every way is as good.
		static bool Level(in StylisedCloud cloud, Vector3 zenith, out Vector3 along) {
			along = Vector3.Cross(zenith, cloud.Up);
			float length = along.magnitude;
			if (length < 1e-3f) {
				return false;
			}
			along = Slanted(along / length, cloud.Up, cloud.Slant);
			return true;
		}

		static Vector3 Slanted(Vector3 heading, Vector3 up, float slant) => heading * Mathf.Cos(slant) + Vector3.Cross(up, heading) * Mathf.Sin(slant);

		// How far around the planet anything can be seen: out to the fade's end along the line that skims the ground.
		static float SightAngle(float viewer, float planet, float fadeEnd) {
			const float hills = 3f * Mathf.Deg2Rad;
			float ratio = Mathf.Min(1f, planet / Mathf.Max(1f, viewer));
			float toHorizon = viewer * Mathf.Sqrt(1f - ratio * ratio);
			return Mathf.Acos(ratio) + Mathf.Atan((fadeEnd - toHorizon) / Mathf.Max(1f, planet)) + hills;
		}

		// Whether all of a cloud is past that, wherever it is drawn.
		bool IsHidden(in StylisedCloud cloud, Vector3 zenith, float scale, float sight) {
			float turn = Mathf.Acos(Mathf.Clamp(Vector3.Dot(zenith, cloud.Up), -1f, 1f));
			var toward = (zenith - cloud.Up * Vector3.Dot(zenith, cloud.Up)).normalized;
			float along = Mathf.Abs(Vector3.Dot(toward, cloud.Along));
			float bow = 0.5f * cloud.HalfLength * cloud.HalfLength * Mathf.Abs(cloud.Curl);
			float reach = along * cloud.HalfLength + Mathf.Sqrt(Mathf.Max(0f, 1f - along * along)) * (cloud.HalfDepth + bow);
			return turn - reach * scale / layout.Level > sight;
		}

		// The whole cloud grows with distance, so its arc gets wider too and it still turns as far from end to end.
		static float Scale(float distance, float fadeStart, float fadeEnd, float farScale) => Mathf.Lerp(1f, farScale, Mathf.InverseLerp(fadeStart, Mathf.Max(fadeStart + 1f, fadeEnd), distance));

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudField.Gather"]/*'/>
		public int Gather(Vector3 camera, Quaternion patternToWorld, Vector3 drift, Vector4 area, float areaFade, float fadeEnd, float fadeStart = 0f, float farScale = 1f, float share = 1f, int limit = MaxDrawn) {
			view = new View {
				Camera = camera, PatternToWorld = patternToWorld, Drift = drift, Area = area, AreaFade = areaFade,
				FadeStart = fadeStart, FadeEnd = fadeEnd, FarScale = farScale, Share = share
			};
			int count = 0;
			for (int i = 0; i < clouds.Length; i++) {
				ref readonly var cloud = ref clouds[i];
				var position = WorldPosition(cloud, camera, patternToWorld, drift, area);
				float distance = (position - camera).magnitude;
				if (distance - cloud.HalfLength * farScale > fadeEnd || Present(cloud, share) * Mask(position, area, areaFade) <= 0f) {
					continue;
				}
				distances[count] = -distance;
				order[count++] = i;
			}
			Array.Sort(distances, order, 0, count);
			// When there are too many, the farthest give way.
			gathered = Mathf.Min(count, limit);
			skipped = count - gathered;
			Batch(0);
			return gathered;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="StylisedCloudField.Batch"]/*'/>
		public int Batch(int start) {
			int count = Mathf.Clamp(gathered - start, 0, MaxDrawn);
			for (int n = 0; n < count; n++) {
				int at = skipped + start + n;
				int i = order[at];
				ref readonly var cloud = ref clouds[i];
				var patternToWorld = view.PatternToWorld;
				var position = WorldPosition(cloud, view.Camera, patternToWorld, view.Drift, view.Area);
				var along = layout.Flat ? cloud.Along : patternToWorld * cloud.Along;
				var up = layout.Flat ? cloud.Up : patternToWorld * cloud.Up;
				float scale = Scale(-distances[at], view.FadeStart, view.FadeEnd, view.FarScale);
				Place[n] = new Vector4(position.x, position.y, position.z, cloud.Seed);
				Along[n] = new Vector4(along.x, along.y, along.z, cloud.HalfLength * scale);
				Up[n] = new Vector4(up.x, up.y, up.z, cloud.Height * scale);
				Size[n] = new Vector4(cloud.HalfDepth * scale, Present(cloud, view.Share) * Mask(position, view.Area, view.AreaFade), cloud.Variant + StylisedCloudShapes.Variants * cloud.Mirror, cloud.Curl / scale);
				float grown = morph[i];
				State[n] = new Vector4(grown, Turn(cloud, still[i]), grown > 0f ? Turn(cloud, past[i]) : 0f, pastMirror[i]);
			}
			return count;
		}

		// 0..1: clouds come and go one by one as the share changes, each at its own.
		static float Present(in StylisedCloud cloud, float share) {
			const float band = 0.08f;
			return Mathf.Clamp01((share * (1f + band) - Mathf.Repeat(cloud.Seed * 7.31f, 1f)) / band);
		}

		// The angle (radians) from a cloud's heading around its up to another, as SCTurn in StylisedClouds.hlsl takes it.
		static float Turn(in StylisedCloud cloud, Vector3 other) => Mathf.Atan2(Vector3.Dot(Vector3.Cross(cloud.Along, cloud.Up), other), Vector3.Dot(cloud.Along, other));

		Vector3 WorldPosition(in StylisedCloud cloud, Vector3 camera, Quaternion patternToWorld, Vector3 drift, Vector4 area) {
			if (!layout.Flat) {
				return patternToWorld * cloud.Position;
			}
			// Inside an area what drifts out on one side comes back in on the other, both out of sight.
			var middle = area.z > 0f ? new Vector2(area.x, area.y) : new Vector2(camera.x, camera.z);
			return new Vector3(middle.x + WrapX(cloud.Position.x + drift.x - middle.x), cloud.Position.y, middle.y + WrapZ(cloud.Position.z + drift.z - middle.y));
		}

		// To the copy nearest to zero.
		float WrapX(float offset) => offset - layout.Tile * Mathf.Floor(offset / layout.Tile + 0.5f);

		float WrapZ(float offset) => offset - TileZ * Mathf.Floor(offset / TileZ + 0.5f);

		float TileZ => layout.TileZ > 0f ? layout.TileZ : layout.Tile;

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
				cloud.Position = new Vector3((random.Next() - 0.5f) * layout.Tile, level, (random.Next() - 0.5f) * TileZ);
				cloud.Up = Vector3.up;
				heading = layout.Wind;
			}
			else {
				float y = 2f * random.Next() - 1f, turn = 2f * Mathf.PI * random.Next();
				float ring = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
				cloud.Up = new Vector3(ring * Mathf.Cos(turn), y, ring * Mathf.Sin(turn));
				cloud.Position = cloud.Up * level;
				// Until Follow lays it level for whoever is looking.
				heading = Vector3.Cross(Vector3.up, cloud.Up);
			}
			if (heading.sqrMagnitude < 1e-6f) {
				heading = Vector3.Cross(cloud.Up, Mathf.Abs(cloud.Up.x) < 0.9f ? Vector3.right : Vector3.forward);
			}
			heading = heading.normalized;
			cloud.Slant = (2f * random.Next() - 1f) * layout.HeadingSpread * Mathf.Deg2Rad;
			cloud.Along = Slanted(heading, cloud.Up, cloud.Slant);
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
			// Each lies in an arc. Around a planet it starts from the ring of one height in the sky, which looks straight, and
			// its ends always sink clearly below that: a domed top over a flatter base. Ends that rise look like boats.
			float circle = 0f;
			float extra = 2f * random.Next() - 1f;
			if (!layout.Flat) {
				circle = RingCurl / level;
				extra = -0.7f - 0.3f * extra;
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
			float area = layout.Flat ? layout.Tile * TileZ : 4f * Mathf.PI * layout.Level * layout.Level;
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
					offset.x = WrapX(offset.x);
					offset.z = WrapZ(offset.z);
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
					offset.x = WrapX(offset.x);
					offset.z = WrapZ(offset.z);
				}
				float x = Vector3.Dot(offset, cloud.Along) / (0.9f * (cloud.HalfLength + other.HalfLength));
				float z = Vector3.Dot(offset, across) / (1.3f * (cloud.HalfDepth + other.HalfDepth));
				float y = Vector3.Dot(offset, cloud.Up) / (cloud.HalfLength + other.HalfLength);
				// Around a planet they are laid another way for every place, so there must be room for all of them.
				float whole = (layout.Flat ? 1f : 0.8f) * (cloud.HalfLength + other.HalfLength);
				room = Mathf.Min(room, layout.Flat ? x * x + z * z + y * y : offset.sqrMagnitude / (whole * whole));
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
