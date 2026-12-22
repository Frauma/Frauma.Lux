using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Frauma.Lux {
	/// <include file='../Docs~/docs.xml' path='docs/member[@name="CloudNoise"]/*'/>
	public static class CloudNoise {
		public const int DefaultSize = 64;
		public const int DefaultSeed = 7919;

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="CloudNoise.Generate"]/*'/>
		public static byte[] Generate(int size, int seed) {
			if (size < 2) {
				throw new ArgumentOutOfRangeException(nameof(size));
			}
			int count = size * size * size;
			var channels = new float[4][];
			for (int c = 0; c < 4; c++) {
				channels[c] = new float[count];
			}
			float inv = 1f / size;
			Parallel.For(0, size, z => {
				for (int y = 0; y < size; y++) {
					for (int x = 0; x < size; x++) {
						int i = (z * size + y) * size + x;
						Sample((x + 0.5f) * inv, (y + 0.5f) * inv, (z + 0.5f) * inv, seed, out channels[0][i], out channels[1][i], out channels[2][i], out channels[3][i]);
					}
				}
			});

			var bytes = new byte[count * 4];
			var keys = new float[count];
			var order = new int[count];
			for (int c = 0; c < 4; c++) {
				Equalise(channels[c], keys, order, bytes, c);
			}
			return bytes;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="CloudNoise.CreateTexture"]/*'/>
		public static Texture3D CreateTexture(int size = DefaultSize, int seed = DefaultSeed) {
			var texture = new Texture3D(size, size, size, GraphicsFormat.R8G8B8A8_UNorm, TextureCreationFlags.None) {
				name = "CloudNoise",
				wrapMode = TextureWrapMode.Repeat,
				filterMode = FilterMode.Bilinear,
				anisoLevel = 0
			};
			texture.SetPixelData(Generate(size, seed), 0);
			texture.Apply(false, false);
			return texture;
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="CloudNoise.Sample"]/*'/>
		public static void Sample(float u, float v, float w, int seed, out float perlinWorley, out float low, out float mid, out float high) {
			float w4 = Worley(u, v, w, 4, seed);
			float w8 = Worley(u, v, w, 8, seed);
			float w16 = Worley(u, v, w, 16, seed);
			float w32 = Worley(u, v, w, 32, seed);
			float w64 = Worley(u, v, w, 64, seed);
			low = w4 * 0.625f + w8 * 0.25f + w16 * 0.125f;
			mid = w8 * 0.625f + w16 * 0.25f + w32 * 0.125f;
			high = w16 * 0.625f + w32 * 0.25f + w64 * 0.125f;
			float perlin = (Perlin(u, v, w, 4, seed) + Perlin(u, v, w, 8, seed) * 0.5f + Perlin(u, v, w, 16, seed) * 0.25f) / 1.75f;
			perlin = Mathf.Clamp01(perlin * 0.5f + 0.5f);
			// Perlin-Worley (Schneider 2015): Perlin's connected shapes, pushed up to 1 inside Worley's billows.
			perlinWorley = low + perlin * (1f - low);
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="CloudNoise.Worley"]/*'/>
		public static float Worley(float u, float v, float w, int period, int seed) {
			float px = u * period, py = v * period, pz = w * period;
			int cx = Mathf.FloorToInt(px), cy = Mathf.FloorToInt(py), cz = Mathf.FloorToInt(pz);
			int salt = seed * 31 + period;
			float best = float.MaxValue;
			for (int dz = -1; dz <= 1; dz++) {
				for (int dy = -1; dy <= 1; dy++) {
					for (int dx = -1; dx <= 1; dx++) {
						int nx = cx + dx, ny = cy + dy, nz = cz + dz;
						uint h = Hash(Wrap(nx, period), Wrap(ny, period), Wrap(nz, period), salt);
						float fx = nx + Unit(h) - px;
						h = Mix(h + 0x68E31DA4u);
						float fy = ny + Unit(h) - py;
						h = Mix(h + 0x68E31DA4u);
						float fz = nz + Unit(h) - pz;
						float d = fx * fx + fy * fy + fz * fz;
						if (d < best) {
							best = d;
						}
					}
				}
			}
			return 1f - Mathf.Clamp01(Mathf.Sqrt(best));
		}

		/// <include file='../Docs~/docs.xml' path='docs/member[@name="CloudNoise.Perlin"]/*'/>
		public static float Perlin(float u, float v, float w, int period, int seed) {
			float px = u * period, py = v * period, pz = w * period;
			int x0 = Mathf.FloorToInt(px), y0 = Mathf.FloorToInt(py), z0 = Mathf.FloorToInt(pz);
			float fx = px - x0, fy = py - y0, fz = pz - z0;
			int salt = seed * 31 + period + 7777;
			float sx = Fade(fx), sy = Fade(fy), sz = Fade(fz);
			float result = 0f;
			for (int corner = 0; corner < 8; corner++) {
				int ox = corner & 1, oy = (corner >> 1) & 1, oz = corner >> 2;
				uint h = Hash(Wrap(x0 + ox, period), Wrap(y0 + oy, period), Wrap(z0 + oz, period), salt);
				float g = Gradient(h, fx - ox, fy - oy, fz - oz);
				float weight = (ox == 1 ? sx : 1f - sx) * (oy == 1 ? sy : 1f - sy) * (oz == 1 ? sz : 1f - sz);
				result += g * weight;
			}
			return result;
		}

		// Histogram equalisation: each channel's values become their rank, spread over 0..255. Monotonic, so shapes and
		// iso-surfaces are unchanged, but a threshold of 1 - c then keeps a fraction c of the volume: coverage reads true.
		static void Equalise(float[] values, float[] keys, int[] order, byte[] bytes, int channel) {
			int count = values.Length;
			Array.Copy(values, keys, count);
			for (int i = 0; i < count; i++) {
				order[i] = i;
			}
			Array.Sort(keys, order);
			float scale = 256f / count;
			for (int rank = 0; rank < count; rank++) {
				bytes[order[rank] * 4 + channel] = (byte)Mathf.Min(255, (int)(rank * scale));
			}
		}

		static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

		static float Gradient(uint hash, float x, float y, float z) {
			switch (hash % 12u) {
				case 0: return x + y;
				case 1: return -x + y;
				case 2: return x - y;
				case 3: return -x - y;
				case 4: return x + z;
				case 5: return -x + z;
				case 6: return x - z;
				case 7: return -x - z;
				case 8: return y + z;
				case 9: return -y + z;
				case 10: return y - z;
				default: return -y - z;
			}
		}

		static int Wrap(int i, int period) {
			int r = i % period;
			return r < 0 ? r + period : r;
		}

		static uint Hash(int x, int y, int z, int salt) {
			uint h = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ (uint)z * 0xCB1AB31Fu ^ (uint)salt * 0x9E3779B9u;
			return Mix(h);
		}

		static uint Mix(uint h) {
			h ^= h >> 16;
			h *= 0x85EBCA6Bu;
			h ^= h >> 13;
			h *= 0xC2B2AE35u;
			h ^= h >> 16;
			return h;
		}

		static float Unit(uint h) => (h & 0xFFFFFFu) * (1f / 16777216f);
	}
}
