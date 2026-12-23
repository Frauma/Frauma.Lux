// Stylised clouds: the trace and light of one cloud, used by the Stylised pass of VolumetricClouds.shader.
// Plain HLSL without Unity includes, so it can be compiled and rendered outside the Editor.
//
// Painted like an anime sky, but solid. Each cloud is one of the baked shapes (StylisedCloudShapes.hlsl) in its own frame: x
// along its length, y up from its base, z across. The frame is bent: down around the planet, and sideways into an arc, so a
// long cloud wraps the dome of the sky (SCUndome, SCUncurl). Its edge is frayed by fine billows, crisp in most places and wispy in some.
// FRAUMA_SC_MORPH: define it while a cloud morphs (SCBody); without it every cloud is drawn at rest, a little cheaper.
// Light never uses surface normals, which make clouds look like modelled balls: it comes from how much cloud lies toward the
// sun, cut into a white lit band and a flat, bright blue shade with a ragged border, and from how thin the cloud is.
#ifndef FRAUMA_STYLISED_CLOUDS_INCLUDED
#define FRAUMA_STYLISED_CLOUDS_INCLUDED

#include "StylisedCloudShapes.hlsl"

Texture3D<float> _FraumaSCShapes;
Texture3D<float2> _FraumaSCDetail;
SamplerState sampler_FraumaSC_Linear_Clamp;
SamplerState sampler_FraumaSC_Linear_Repeat;

float4 _FraumaSCBox;    // x height, y half depth of a shape of half length 1, z half a voxel across the atlas's z, w churn 0..1, wrapping
float4 _FraumaSCEdge;   // x size of the billows' tile (m) on a 60 m cloud, y how deep they cut (x tile), z width of wispy edges (x half length), w share of wispy edges
float4 _FraumaSCSun;    // rgb albedo * sun scale (linear), w how deep sunlight reaches (x half length)
float4 _FraumaSCTop;    // rgb shade radiance facing up (linear), w edge width in pixels
float4 _FraumaSCBase;   // rgb shade radiance facing down (linear), w fade end (m)
float4 _FraumaSCLight;  // x width of the border between light and shade (x reach), y light through thin edges, z sunlight that glows through the shade, w halo
float4 _FraumaSCMarch;  // x steps, y light steps, z fade start (m), w 1 / (fade end - fade start)

// How far apart in a morph the first part of a cloud changes and the last, against how long each part takes.
#define SC_STAGGER 1.4
// How much of that goes from the tips inward and from the middle outward; the rest is by chance.
#define SC_INWARD 0.4
// How far a cloud swells halfway (in the shape's units), to make up for the ends it lacks then.
#define SC_SWELL 0.03

struct StylisedCloud
{
	float3 scale; // metres per unit of the shape's own space
	float least;  // the smallest of them, less where the bends squeeze space
	float3 flip;  // mirrored or not
	float variant;
	float tile;   // 1 / size of the billows' tile (m)
	float3 shift; // where in the billows this cloud sits
	float dome;   // 1 / radius it bends down around, 0 for flat (1/m)
	float curl;   // 1 / radius it bends sideways around, toward -z when positive (1/m)
	float2 still; // cos and sin of the turn to the frame its billows lie in, which stays when its heading changes
	float morph;  // 0 at rest, else how far it has changed from the body it had to the one above, 0..1
	float2 past;  // cos and sin of the turn to the frame of the body it had
	float3 pastFlip;
};

float3 SCHalfUnit()
{
	return float3(1.0, 0.5 * _FraumaSCBox.x, _FraumaSCBox.y) + SC_MARGIN;
}

// The box around a cloud in its own straight frame (m), with room for both bends.
void SCBounds(float halfLength, float height, float halfDepth, float dome, float curl, out float3 centre, out float3 halfBox)
{
	float3 scale = float3(halfLength, height / _FraumaSCBox.x, halfDepth / _FraumaSCBox.y);
	float3 reach = SCHalfUnit() * scale;
	float3 low = float3(-reach.x, 0.5 * height - reach.y, -reach.z);
	float3 high = float3(reach.x, 0.5 * height + reach.y, reach.z);
	// Sideways: the ends swing toward the centre of the curl, and the outer side gets longer.
	float swing = 0.5 * reach.x * reach.x * abs(curl);
	low.z -= curl > 0.0 ? swing : 0.0;
	high.z += curl < 0.0 ? swing : 0.0;
	high.x *= 1.0 + reach.z * abs(curl);
	low.x = -high.x;
	// Down: the ends sink, and whatever is higher up gets wider.
	float2 far = float2(high.x, max(-low.z, high.z));
	low.y -= 0.5 * dot(far, far) * dome;
	float wider = 1.0 + high.y * dome;
	low.xz *= wider;
	high.xz *= wider;
	centre = 0.5 * (low + high);
	halfBox = 0.5 * (high - low);
}

// Turns a point around the cloud's up. turn: cos and sin, as StylisedCloud has them.
float3 SCTurn(float3 p, float2 turn)
{
	return float3(p.x * turn.x + p.z * turn.y, p.y, p.z * turn.x - p.x * turn.y);
}

// The same box, with room for the body it had as well while it morphs.
void SCBounds(float halfLength, float height, float halfDepth, float dome, float curl, float morph, float2 past, out float3 centre, out float3 halfBox)
{
	SCBounds(halfLength, height, halfDepth, dome, curl, centre, halfBox);
#ifdef FRAUMA_SC_MORPH
	[branch]
	if (morph > 0.0)
	{
		float3 middle = SCTurn(centre, past * float2(1.0, -1.0));
		float3 reach = float3(abs(past.x) * halfBox.x + abs(past.y) * halfBox.z, halfBox.y, abs(past.y) * halfBox.x + abs(past.x) * halfBox.z);
		float3 low = min(centre - halfBox, middle - reach);
		float3 high = max(centre + halfBox, middle + reach);
		centre = 0.5 * (low + high);
		halfBox = 0.5 * (high - low);
	}
#endif
}

float3 SCFlip(float mirror)
{
	return float3(fmod(mirror, 2.0) >= 1.0 ? -1.0 : 1.0, 1.0, mirror >= 2.0 ? -1.0 : 1.0);
}

// still, past: cos and sin of the turns to the frames of its billows and of the body it had.
StylisedCloud SCMakeCloud(float halfLength, float height, float halfDepth, float seed, float variant, float mirror, float dome, float curl, float2 still, float morph, float2 past, float pastMirror)
{
	StylisedCloud cloud;
	cloud.scale = float3(halfLength, height / _FraumaSCBox.x, halfDepth / _FraumaSCBox.y);
	cloud.least = min(cloud.scale.x, min(cloud.scale.y, cloud.scale.z)) * (1.0 - 0.8 * min(abs(curl) * halfDepth, 0.6));
	cloud.flip = SCFlip(mirror);
	cloud.variant = variant;
	// Large clouds have larger billows, but not in proportion.
	cloud.tile = 1.0 / (_FraumaSCEdge.x * sqrt(halfLength / 30.0));
	cloud.shift = frac(seed * float3(0.137, 0.271, 0.419)) + _FraumaSCBox.w * float3(1.0, -1.0, 0.0);
	cloud.dome = dome;
	cloud.curl = curl;
	cloud.still = still;
	cloud.morph = morph;
	cloud.past = past;
	cloud.pastFlip = SCFlip(pastMirror);
	return cloud;
}

// atan(t) / t, for t up to about 1.
float SCArc(float t2)
{
	return 1.0 / (1.0 + t2 * (0.3333 - 0.0725 * t2));
}

// From the straight frame to one that follows the dome: x and z become ways along the shell, y height above it.
float3 SCUndome(StylisedCloud cloud, float3 p)
{
	// Written with 1 / radius, so that 0 is simply flat.
	float k = cloud.dome;
	float above = max(1.0 + p.y * k, 0.1);
	float2 way = p.xz / above;
	float3 q;
	q.xz = way * SCArc(dot(way, way) * k * k);
	q.y = (dot(p, p) * k + 2.0 * p.y) / (1.0 + sqrt(max(1.0 + 2.0 * p.y * k + dot(p, p) * k * k, 0.0)));
	return q;
}

// The same once more within the shell, to the cloud's own frame. Rays do pass the centre of this arc, so the angle has to be
// right all around it.
float3 SCUncurl(StylisedCloud cloud, float3 q)
{
	float c = cloud.curl;
	float square = dot(q.xz, q.xz);
	float turned = abs(c) < 1e-6 ? q.x : atan2(q.x * c, 1.0 + q.z * c) / c;
	q.z = (square * c + 2.0 * q.z) / (1.0 + sqrt(max(1.0 + 2.0 * q.z * c + square * c * c, 0.0)));
	q.x = turned;
	return q;
}

float2 SCRayBox(float3 origin, float3 direction, float3 halfBox)
{
	float3 inverse = 1.0 / (abs(direction) < 1e-6 ? 1e-6 : direction);
	float3 a = (-halfBox - origin) * inverse;
	float3 b = (halfBox - origin) * inverse;
	float3 near = min(a, b);
	float3 far = max(a, b);
	return float2(max(max(near.x, near.y), near.z), min(min(far.x, far.y), far.z));
}

// Signed distance to the baked shape, in its own units. own: from SCUncurl (m).
float SCSmoothShape(StylisedCloud cloud, float3 own, float3 flip)
{
	float3 unit = own / cloud.scale * flip;
	unit.y -= 0.5 * _FraumaSCBox.x;
	float3 halfUnit = SCHalfUnit();
	float3 uvw = unit / halfUnit * 0.5 + 0.5;
	float beyond = length(max(abs(unit) - halfUnit, 0.0));
	uvw.z = (clamp(uvw.z, _FraumaSCBox.z, 1.0 - _FraumaSCBox.z) + cloud.variant) / SC_VARIANTS;
	return _FraumaSCShapes.SampleLevel(sampler_FraumaSC_Linear_Clamp, uvw, 0) + beyond;
}

// How much of the new body there is at p, 0..1, in the midst of a morph. Each part of a cloud changes in its own time, as
// large as its heads: a slow noise that stays where it is says when. What grows does so from the middle outward and what
// goes does so from the tips inward, so all of it stays in one piece. had, has: signed distances to the two bodies.
float SCChanged(StylisedCloud cloud, float3 p, float had, float has)
{
	float3 uvw = SCTurn(p, cloud.still) / (1.3 * cloud.scale.x) + cloud.shift.zxy;
	float late = smoothstep(0.2, 0.8, _FraumaSCDetail.SampleLevel(sampler_FraumaSC_Linear_Repeat, uvw, 0).y);
	float away = saturate(length(p.xz) / cloud.scale.x);
	// Where the two change places the distances are equal, so there is no seam.
	late = lerp(late, has < had ? away : 1.0 - away, SC_INWARD);
	return smoothstep(0.0, 1.0, saturate(cloud.morph * (1.0 + SC_STAGGER) - SC_STAGGER * late));
}

// How far a ray may step at most (m), far off to the side of a body: toward the centre of its arc a cloud seems farther along
// than it is, but never nearer across.
float SCSure(StylisedCloud cloud, float3 own)
{
	float across = own.z * (cloud.curl > 0.0 ? -1.0 : 1.0) - SCHalfUnit().z * cloud.scale.z;
	return across > 0.0 && cloud.curl != 0.0 ? across + 0.02 * cloud.scale.x : 1e4;
}

// x signed distance to the cloud without its billows, in the shape's units, y SCSure of it, z 0..1 how much it is changing there.
// A morph blends the distances to both bodies, so the cloud stays one solid thing: what only the old one has sinks in while
// what only the new one has swells out of it.
float3 SCBody(StylisedCloud cloud, float3 p)
{
	float3 shell = SCUndome(cloud, p);
	float3 own = SCUncurl(cloud, shell);
	float3 body = float3(SCSmoothShape(cloud, own, cloud.flip), SCSure(cloud, own), 0.0);
#ifdef FRAUMA_SC_MORPH
	[branch]
	if (cloud.morph > 0.0)
	{
		own = SCUncurl(cloud, SCTurn(shell, cloud.past));
		float had = SCSmoothShape(cloud, own, cloud.pastFlip);
		float changed = SCChanged(cloud, p, had, body.x);
		float changing = 4.0 * changed * (1.0 - changed);
		body = float3(lerp(had, body.x, changed) - SC_SWELL * changing, min(body.y, SCSure(cloud, own)), changing);
	}
#endif
	return body;
}

// x billows (1 in their middles), y slow noise.
float2 SCFray(StylisedCloud cloud, float3 p)
{
	p = SCTurn(p, cloud.still);
	float3 uvw = p * cloud.tile + cloud.shift;
	float2 fray = _FraumaSCDetail.SampleLevel(sampler_FraumaSC_Linear_Repeat, uvw, 0);
	fray.x = lerp(fray.x, _FraumaSCDetail.SampleLevel(sampler_FraumaSC_Linear_Repeat, uvw.zxy * 3.0 + 0.37, 0).x, 0.28);
	// Whole stretches of an edge are wispy, not spots.
	fray.y = _FraumaSCDetail.SampleLevel(sampler_FraumaSC_Linear_Repeat, p * cloud.tile * 0.33 + cloud.shift.yzx, 0).y;
	return fray;
}

// x signed distance to the frayed edge (m), y how wispy the edge is there, 0..1, z above 0 where wisps may be near and
// -2 well away from the cloud, where x only says how far a ray may step,
// w signed distance to the smooth shape (m).
float4 SCDistance(StylisedCloud cloud, float3 p)
{
	float3 body = SCBody(cloud, p);
	float d = body.x * cloud.least;
	float cut = _FraumaSCEdge.y / cloud.tile;
	[branch]
	if (d > 2.0 * cut + _FraumaSCEdge.z * cloud.least)
	{
		return float4(min(d - 0.4 * cut, body.y), 0.0, -2.0, d);
	}
	float2 fray = SCFray(cloud, p);
	float share = _FraumaSCEdge.w;
	// Wisps would grow wide and pale where a morph moves the edge.
	float wispy = smoothstep(1.0 - share, 1.2 - share, fray.y) * (1.0 - 0.85 * body.z);
	return float4(d + cut * (0.62 - fray.x), wispy, fray.y - 0.85 + share, d);
}

// How much cloud lies along a way from p, in the shape's units: samples spread out as they go.
float SCThickness(StylisedCloud cloud, float3 p, float3 way, float reach, int samples)
{
	float sum = 0.0;
	float before = 0.0;
	[loop]
	for (int i = 0; i < samples; i++)
	{
		float next = (i + 1.0) / samples;
		next *= next;
		float at = lerp(before, next, 0.5) * reach;
		sum += saturate(0.5 - SCBody(cloud, p + way * at * cloud.scale.x).x * 25.0) * (next - before) * reach;
		before = next;
	}
	return sum;
}

// The painted light at a point of the cloud's edge.
float3 SCShade(StylisedCloud cloud, float3 p, float3 view, float3 light, float3 lightColor)
{
	float2 fray = SCFray(cloud, p);
	float ragged = (0.6 - fray.x) * 0.9 + (0.5 - fray.y) * 0.5;
	float reach = _FraumaSCSun.w;
	int samples = (int)_FraumaSCMarch.y;

	float toSun = SCThickness(cloud, p, light, 0.9, samples) / reach + ragged;
	float border = _FraumaSCLight.x;
	float lit = 1.0 - smoothstep(1.0 - border, 1.0 + border, toSun);
	// White at the very edge, paler toward the border.
	float blaze = 1.0 - smoothstep(-0.15, 0.95, toSun);

	// Thin places let light through: a pale line around the shade, and a glowing one against the sun.
	float through = SCThickness(cloud, p, view, 0.5, samples) / reach;
	float thin = exp(-1.8 * max(0.0, through + 0.35 * ragged));
	float against = saturate(dot(view, light));
	against *= against;
	against *= against;
	float glow = _FraumaSCLight.z + _FraumaSCLight.y * thin * (0.3 + 1.7 * against);

	// The shade is flat: only a slow change from the base to the top, lighter near the lit side, and faint brush marks.
	float up = saturate(SCUndome(cloud, p).y / (cloud.scale.y * _FraumaSCBox.x));
	float near = exp(-0.45 * max(0.0, toSun - 1.0));
	float3 shade = lerp(_FraumaSCBase.rgb, _FraumaSCTop.rgb, saturate(0.55 * near + 0.45 * up + 0.4 * thin - 0.55 * ragged));
	return shade + lightColor * _FraumaSCSun.rgb * max(lit * lerp(0.42, 1.0, blaze), glow);
}

// Traces one cloud along a ray given in its own frame. Returns premultiplied colour and coverage, faded with distance.
// limit: the scene's distance; pixelAngle: the angle one pixel covers.
// hides: how much of what lies behind is out of sight, whatever the fade: a faint cloud hides the stars as well as a near one.
float4 SCTrace(StylisedCloud cloud, float3 origin, float3 direction, float limit, float pixelAngle, float3 light, float3 lightColor, out float hides)
{
	hides = 0.0;
	float3 centre, halfBox;
	SCBounds(cloud.scale.x, cloud.scale.y * _FraumaSCBox.x, cloud.scale.z * _FraumaSCBox.y, cloud.dome, cloud.curl, cloud.morph, cloud.past, centre, halfBox);
	float2 box = SCRayBox(origin - centre, direction, halfBox);
	float t = max(box.x, 0.0);
	float end = min(box.y, min(limit, _FraumaSCBase.w));
	if (t >= end)
	{
		return 0.0;
	}
	float cone = max(pixelAngle * _FraumaSCTop.w, 1e-5);
	float wisp = _FraumaSCEdge.z * cloud.least;
	float coverage = 0.0;
	float clear = 1.0;      // what wisps have let through so far
	float weight = 0.0;
	float weightedT = 0.0;
	float closest = 1e4;
	float edgeT = t;
	int steps = (int)_FraumaSCMarch.x;
	// Billows bend the distance, so steps are shorter than it, and the more so in the midst of a morph.
	float sure = cloud.morph > 0.0 ? 0.5 : 0.7;
	float growth = 1.2 * (end - t) / (steps * (steps + 1.0));
	[loop]
	for (int i = 0; i < steps && t < end && coverage < 0.99 && clear > 0.02; i++)
	{
		float4 edge = SCDistance(cloud, origin + direction * t);
		float pixel = cone * t;
		// The least steps grow, so a skimming ray gets through.
		float stepLength = max(max(edge.x * sure, pixel * 0.5), growth * (i + 1));
		if (edge.z > 0.0)
		{
			// Never past the start of the fog, and slowly through it.
			stepLength = max((edge.x - wisp) * sure, 0.1 * wisp + 0.3 * growth * i);
		}
		// A crisp edge covers a pixel by how near the ray comes to it.
		float here = edge.z < -1.5 ? 0.0 : saturate(0.5 - edge.x / pixel) * saturate(1.5 - 2.0 * edge.y);
		if (here > coverage)
		{
			coverage = here;
			edgeT = t;
		}
		closest = min(closest, edge.w);
		// A wispy one is thin fog that thickens inward.
		[branch]
		if (edge.y > 0.0 && edge.x < wisp)
		{
			float fog = saturate(0.4 - 0.6 * edge.x / wisp);
			float hidden = clear * (1.0 - exp(-fog * fog * 9.0 * edge.y * stepLength / wisp));
			clear -= hidden;
			weight += hidden;
			weightedT += hidden * t;
		}
		t += stepLength;
	}
	coverage = 1.0 - (1.0 - coverage) * clear;
	float wisps = 1.0 - clear;
	float at = weight > 1e-4 ? lerp(edgeT, weightedT / weight, wisps / max(coverage, 1e-4)) : edgeT;
	float fade = 1.0 - saturate((at - _FraumaSCMarch.z) * _FraumaSCMarch.w);
	float3 color = 0.0;
	[branch]
	if (coverage > 0.002)
	{
		color = SCShade(cloud, origin + direction * at, direction, light, lightColor);
	}
	// The sky brightens a little close around a cloud.
	float near = saturate(1.0 - max(closest, 0.0) / (0.8 * SC_MARGIN * cloud.least));
	float3 halo = _FraumaSCTop.rgb * (_FraumaSCLight.w * near * near * near);
	// Only where the cloud itself goes out of sight does that end, softly, or stars would go out along a line.
	hides = coverage * saturate(fade * 12.0);
	return float4(color * coverage + halo * (1.0 - coverage), coverage) * fade;
}

#endif
