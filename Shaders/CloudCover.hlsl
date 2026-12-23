// How much of the sky the stylised clouds hide, for sky shaders: multiply stars, the moon and the like by 1 - cover, so they
// never show through a cloud, however faint it is drawn in the distance. Drawn by Frauma.Lux.StylisedCloudsPass just before the
// skybox of each camera and gone right after it: 0 for cameras without clouds, in probes and in previews.
#ifndef FRAUMA_CLOUD_COVER_INCLUDED
#define FRAUMA_CLOUD_COVER_INCLUDED

Texture2D<float> _FraumaCloudCover;
float4 _FraumaCloudCoverSize; // xy size in pixels, 0 while there is none

// positionCS: the fragment's SV_POSITION, on a target of the camera's own size.
float FraumaCloudCover(float4 positionCS)
{
	float cover = 0.0;
	[branch]
	if (_FraumaCloudCoverSize.x > 0.5)
	{
		cover = _FraumaCloudCover.Load(int3(min((int2)positionCS.xy, (int2)_FraumaCloudCoverSize.xy - 1), 0));
	}
	return cover;
}

#endif
