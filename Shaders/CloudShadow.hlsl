// The stylised clouds' shadows on flat ground, for any shader: 0 in the sun, 1 under a cloud. Drawn by
// Frauma.Lux.StylisedCloudShadowsPass over the area given to WithArea, while StylisedCloudSettings.shadowSize is above 0.
#ifndef FRAUMA_CLOUD_SHADOW_INCLUDED
#define FRAUMA_CLOUD_SHADOW_INCLUDED

Texture2D<float> _FraumaCloudShadow;
SamplerState sampler_FraumaCloudShadow_Linear_Clamp;
float4 _FraumaCloudShadowRect; // xy least x and z, zw size; 0 while there are none

float FraumaCloudShadow(float2 xz)
{
	float shadow = 0.0;
	[branch]
	if (_FraumaCloudShadowRect.z > 0.0)
	{
		float2 uv = (xz - _FraumaCloudShadowRect.xy) / _FraumaCloudShadowRect.zw;
		shadow = all(saturate(uv) == uv) ? _FraumaCloudShadow.SampleLevel(sampler_FraumaCloudShadow_Linear_Clamp, uv, 0) : 0.0;
	}
	return shadow;
}

#endif
