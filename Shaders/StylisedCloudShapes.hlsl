// The shapes of the stylised clouds, modelled once on the GPU by StylisedCloudBake.compute into two volumes:
// an atlas of signed distances, one cell per shape, and a tiling volume of fine billows that frays the edges when drawn.
// Plain HLSL without Unity includes, so it can be compiled and rendered outside the Editor.
//
// A shape is half as long as 1: x runs -1..1 along it, y up from its base, z across. It grows like a real cumulus: cores laid
// out by its family, puffs budding from cores and from each other, small loose scraps past the ends, then billow noise over it all.
#ifndef FRAUMA_STYLISED_CLOUD_SHAPES_INCLUDED
#define FRAUMA_STYLISED_CLOUD_SHAPES_INCLUDED

#define SC_VARIANTS 20
// Room around a shape inside its cell, for the halo and for lobes that swell past the outline.
#define SC_MARGIN 0.16

#define SC_CORES 9
#define SC_PUFFS 52
#define SC_SCRAPS 14

uint SCMix(uint h)
{
	h ^= h >> 16;
	h *= 0x85EBCA6Bu;
	h ^= h >> 13;
	h *= 0xC2B2AE35u;
	return h ^ (h >> 16);
}

float3 SCHash3(int3 cell, uint salt)
{
	uint h = SCMix((uint)cell.x * 0x8DA6B343u ^ (uint)cell.y * 0xD8163841u ^ (uint)cell.z * 0xCB1AB31Fu ^ salt * 0x9E3779B9u);
	uint k = SCMix(h + 0x68E31DA4u);
	uint l = SCMix(k + 0x68E31DA4u);
	return float3(h & 0xFFFFFFu, k & 0xFFFFFFu, l & 0xFFFFFFu) * (1.0 / 16777216.0);
}

int3 SCWrap(int3 cell, int period)
{
	// Unsigned, as signed remainders are slow; cells never get below -64 periods.
	return (int3)((uint3)(cell + period * 64) % (uint)period);
}

// Round billows: 1 at the middle of each, 0 in the creases between them. p in cells.
float SCBillow(float3 p, int period, uint salt)
{
	int3 cell = (int3)floor(p);
	float best = 4.0;
	[loop]
	for (uint i = 0; i < 27; i++)
	{
		int3 near = cell + (int3)uint3(i % 3, (i / 3) % 3, i / 9) - 1;
		float3 offset = near + SCHash3(SCWrap(near, period), salt) - p;
		best = min(best, dot(offset, offset));
	}
	return 1.0 - saturate(best);
}

// Smooth noise, about -1..1. p in cells.
float SCSmooth(float3 p, int period, uint salt)
{
	int3 cell = (int3)floor(p);
	float3 f = p - cell;
	float3 s = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
	float sum = 0.0;
	[loop]
	for (int i = 0; i < 8; i++)
	{
		int3 corner = int3(i & 1, (i >> 1) & 1, i >> 2);
		float3 gradient = SCHash3(SCWrap(cell + corner, period), salt) * 2.0 - 1.0;
		float3 weight = lerp(1.0 - s, s, (float3)corner);
		sum += dot(gradient, f - corner) * weight.x * weight.y * weight.z;
	}
	return sum * 1.6;
}

float SCSmoothMin(float a, float b, float k)
{
	float h = max(k - abs(a - b), 0.0) / k;
	return min(a, b) - h * h * k * 0.25;
}

// The families of shapes, heavy ones first, scraps last. Each has two shapes.
// x how tall, y how much it thins out toward its ends, z how much of it is broken up, w how deep.
static const float4 SCKinds[SC_VARIANTS / 2] =
{
	float4(1.00, 0.35, 0.15, 1.00), // heap: one round mass
	float4(1.08, 0.60, 0.25, 0.75), // towers: a few tall heads on a low base
	float4(0.75, 0.90, 0.30, 0.65), // ridge: long, with crowns along it
	float4(0.72, 0.75, 0.30, 1.00), // crescent
	float4(0.85, 0.30, 0.30, 0.90), // twins: two masses and a thin bridge
	float4(0.80, 0.20, 0.40, 1.00), // comma: a head with a curling tail
	float4(0.42, 0.30, 0.50, 1.00), // sheet: broad, low and full of gaps
	float4(0.60, 0.80, 0.25, 1.00), // wave: winding from side to side
	float4(0.45, 0.90, 0.30, 1.00), // strands: thin streaks side by side, staggered
	float4(0.42, 0.10, 0.50, 1.00)  // flock: loose puffs
};

// Where core i of a shape stands: xy its x and z as shares of the length and depth, z its size 0..1.
float3 SCCore(int family, int i, float3 a, float3 look)
{
	float u = (i + 0.5 + (a.x - 0.5) * 0.7) / SC_CORES * 2.0 - 1.0;
	float side = look.y < 0.5 ? -1.0 : 1.0;
	float crown = lerp(-0.45, 0.45, look.x);
	float hill = saturate(1.0 - abs(u - crown) / (1.0 + abs(crown)));
	float drift = a.y - 0.5;
	[branch]
	switch (family)
	{
		case 0:
		{
			float turn = i * 2.4 + look.z * 6.28;
			float away = sqrt(i / (float)SC_CORES);
			return float3(cos(turn) * away * 0.6 + crown * 0.3, sin(turn) * away * 0.75, lerp(1.0, 0.35, away));
		}
		case 1:
			return float3(u * 0.8, drift * 0.8, (i % 3) == (int)(look.z * 2.99) ? lerp(0.75, 1.0, a.z) : 0.32);
		case 2:
			return float3(u, 0.35 * side * sin(u * 2.2 + look.z * 6.28) + drift * 0.3, max(hill, 0.7 * a.z));
		case 3:
			return float3(u * 0.95, side * (1.7 * u * u - 0.8) + drift * 0.15, lerp(0.2, 0.85, hill));
		case 4:
		{
			float mass = saturate(1.0 - abs(abs(u) - 0.6) * 2.6) * (u * side > 0.0 ? 1.0 : 0.68);
			return float3(u, side * u * 0.55 + drift * 0.5, max(mass, 0.14));
		}
		case 5:
		{
			// The tail leaves the head, runs along and curls back.
			float along = i / (SC_CORES - 1.0);
			float turn = along * 3.6;
			return float3(-0.55 + 1.35 * along - 0.28 * saturate(along * 3.0 - 2.0), side * (0.75 * cos(turn) - 0.1) * saturate(0.3 + along * 1.4), lerp(1.0, 0.12, sqrt(along)));
		}
		case 6:
			return float3(((i % 3 - 1) * 0.55 + ((i / 3) % 2) * 0.2 - 0.1 + (a.x - 0.5) * 0.45), (i / 3 - 1) * 0.6 + (a.z - 0.5) * 0.5, lerp(0.55, 1.0, a.y));
		case 7:
			return float3(u, 0.75 * side * sin(u * 4.2 + look.z * 1.5), lerp(0.25, 0.75, hill) * lerp(0.75, 1.1, a.z));
		case 8:
		{
			int strand = i % 3;
			float middle = (strand - 1) * 0.45 * side;
			return float3(middle + (i / 3 - 1) * 0.36 + drift * 0.12, (strand - 1) * 0.8 + drift * 0.12, lerp(0.3, 0.6, a.z) * (i / 3 == 1 ? 1.0 : 0.6));
		}
		default:
			return float3(u, (a.y * 2.0 - 1.0) * 0.85, lerp(0.15, 0.75, a.z * a.z));
	}
}

// Signed distance (about) to shape `variant`; box: x its height, y its half depth.
float SCShape(float3 p, int variant, float2 box)
{
	int family = variant / 2;
	float4 kind = SCKinds[family];
	uint salt = 101u + variant * 17u;
	float height = box.x * kind.x;
	float depth = box.y * kind.w;
	float3 look = SCHash3(int3(3, 5, 7), salt);
	float floorY = 0.04 * box.x;

	// Bend space first, so nothing stays round.
	float3 q = p;
	q += 0.085 * float3(SCSmooth(p * 2.7 + 31.0, 64, salt), SCSmooth(p * 2.7 + 11.0, 64, salt + 1u), SCSmooth(p * 2.7 + 21.0, 64, salt + 2u));
	q += 0.022 * float3(SCSmooth(p * 8.0 + 31.0, 64, salt), SCSmooth(p * 8.0 + 11.0, 64, salt + 1u), SCSmooth(p * 8.0 + 21.0, 64, salt + 2u));

	// Streaks for the strands, a little of that in the sheets.
	float streak = family == 8 ? 0.42 : (family == 6 ? 0.7 : 0.86);

	float4 puffs[SC_PUFFS];
	// How high the cloud may reach around each puff: that of the core it grew from.
	float tops[SC_PUFFS];
	float d = 1e3;
	[loop]
	for (int i = 0; i < SC_PUFFS; i++)
	{
		float3 a = SCHash3(int3(i, 1, 0), salt);
		float3 b = SCHash3(int3(i, 2, 0), salt);
		float3 centre;
		float radius;
		if (i < SC_CORES)
		{
			float3 core = SCCore(family, i, a, look);
			radius = lerp(0.03, min(0.42 * height, 0.8 * depth), core.z) * lerp(0.85, 1.1, b.z);
			float ends = saturate((1.0 - abs(core.x)) / 0.7);
			tops[i] = height * lerp(0.2, 1.0, saturate(core.z * 1.15)) * lerp(1.0, lerp(0.25, 1.0, ends), kind.y);
			radius = min(radius, 0.55 * tops[i]);
			centre = float3(core.x * (0.92 - radius), floorY + radius * lerp(0.6, 0.95, b.x), core.y * (depth - radius));
		}
		else
		{
			// Buds: on an earlier puff, outward, more often up than down.
			int from = (int)(a.x * min(i, 28));
			float4 parent = puffs[from];
			tops[i] = tops[from];
			radius = max(parent.w * lerp(0.42, 0.8, a.y * a.y), 0.022);
			float rise = lerp(-0.35, 1.0, a.z);
			float turn = b.x * 6.2831853;
			float3 way = float3(cos(turn), 0.0, sin(turn)) * sqrt(saturate(1.0 - rise * rise)) + float3(0.0, rise, 0.0);
			centre = parent.xyz + way * parent.w * lerp(0.75, 1.05, b.y);
		}
		float3 reach = float3(0.94, tops[i], depth) - radius * float3(0.86 / streak, 1.0, 1.0);
		centre = float3(clamp(centre.x, -reach.x, reach.x), clamp(centre.y, floorY + radius * 0.35, max(reach.y, floorY + radius * 0.5)), clamp(centre.z, -max(reach.z, 0.0), max(reach.z, 0.0)));
		puffs[i] = float4(centre, radius);
		// Flatter than round.
		float3 away = (q - centre) * float3(streak, 1.12, 1.0);
		d = SCSmoothMin(d, length(away) - radius, 0.035);
	}

	// Billows, large to small; the first are the lobes one sees from afar.
	// Some shapes are puffier, some finer.
	q *= lerp(0.8, 1.2, look.z);
	float big = SCBillow(q * 4.6 + 7.0, 64, salt + 3u);
	float small = SCBillow(q * 11.0 + 3.0, 64, salt + 4u);
	float tiny = SCBillow(q * 22.0 + 5.0, 128, salt + 5u);
	d += 0.06 - 0.105 * big - 0.05 * small - 0.018 * tiny;

	// Holes and gaps, most of all toward the ends, so the tails come apart.
	float gaps = SCSmooth(q * float3(4.2, 5.0, 5.0) + 17.0, 64, salt + 6u) + 0.45 * SCSmooth(q * 10.0, 64, salt + 7u);
	d += kind.z * 0.13 * saturate(gaps + lerp(-0.25, 0.35, kind.y * saturate(abs(p.x) * 1.2 - 0.2)));

	q /= lerp(0.8, 1.2, look.z);

	// Loose scraps past the ends and along the edges.
	float scraps = 1e3;
	[loop]
	for (int j = 0; j < SC_SCRAPS; j++)
	{
		float3 a = SCHash3(int3(j, 3, 0), salt);
		float3 b = SCHash3(int3(j, 4, 0), salt);
		float side = (j & 1) ? 1.0 : -1.0;
		float out01 = sqrt(a.y);
		// Smaller the farther out they are.
		float radius = lerp(0.02, 0.055, a.x * a.x) * lerp(1.0, 0.6, out01) * lerp(0.9, 1.3, kind.z);
		float3 centre = float3(side * lerp(0.55, 1.0, out01), floorY + lerp(0.08, 0.6, a.z) * height * lerp(1.0, 0.6, out01), (b.x * 1.4 - 0.7) * depth * lerp(1.0, 0.5, out01));
		float3 away = (q - centre) * float3(lerp(0.4, 0.75, b.y), 1.2, 0.8);
		scraps = min(scraps, length(away) - radius);
	}
	scraps += 0.022 - 0.03 * small - 0.022 * tiny;
	d = min(d, scraps);

	// A base that is only roughly level.
	float under = floorY + 0.035 * SCSmooth(q * 3.1 + 5.0, 64, salt + 8u) + 0.03 * (1.0 - big) - q.y;
	d = -SCSmoothMin(-d, -under, 0.05);

	// Clear of the cell's walls, or it would be cut off flat there.
	float3 room = float3(1.0, 0.5 * box.x, box.y) + SC_MARGIN - abs(p - float3(0.0, 0.5 * box.x, 0.0));
	return -SCSmoothMin(-d, min(room.x, min(room.y, room.z)) - 0.05, 0.04);
}

// The tiling volume that frays the edges: x billows in three sizes, y slow noise that says where edges are wispy. uvw 0..1.
float2 SCDetail(float3 uvw)
{
	float billows = SCBillow(uvw * 7.0, 7, 41u) * 0.55 + SCBillow(uvw * 15.0, 15, 42u) * 0.29 + SCBillow(uvw * 31.0, 31, 43u) * 0.16;
	float slow = SCSmooth(uvw * 2.0, 2, 44u) + 0.3 * SCSmooth(uvw * 5.0, 5, 45u);
	return float2(billows, saturate(0.5 + 0.6 * slow));
}

#endif
