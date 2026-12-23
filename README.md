# Frauma.Lux
URP advanced lighting library

## Contents

- `FakeVolumetric`: component that draws a Spot or Point light's volumetric fog, with an optional cookie and shadows on Spot lights. Press Bake in its inspector after changing the light. For a lamp close to the camera, such as a headlamp, set Near Clip to a metre or two to take away its glare.
- `FakeFog`: component that fills a box with ground fog, optionally coloured by the Adaptive Probe Volume.
- `VolumetricCloudsFeature`: URP renderer feature that ray marches clouds in a shell around a planet centred at the world origin or in a flat layer over a map, with wind, multiple scattering and quality tiers. See Volumetric clouds below.
- `Frauma/Lux/Refractive Glass`: lit glass shader that refracts the scene behind it.
- `Simple Water`: water shader graph with its Depth Fade and Refracted UV subgraphs.
- `FrostedGlass`: blurred glass shader graph. It still targets HDRP only, so it does not work in URP yet.

The full component docs are in `Docs~/docs.xml`.

## Requirements

- Unity 6000.7 with URP 17.7, which is what the library is developed on. `FakeVolumetric` uses `[AutoStaticsCleanup]`, which is also in 6000.6; older versions have not been checked.
- Depth Texture enabled on the URP asset, copied after opaques, for the fog and volumetrics.
- Depth Texture and Opaque Texture enabled for the glass and water.
- Compute shader support for `FakeFog`.

It has no dependencies outside Unity's own packages.

## Volumetric clouds

1. Save a noise volume once from an editor script: `AssetDatabase.CreateAsset(CloudNoise.CreateTexture(), "Assets/CloudNoise.asset")`.
2. Add `VolumetricCloudsFeature` to the URP renderer and assign `Shaders/VolumetricClouds.shader` and the noise.
3. Publish the values from your own component, then advance the wind each frame:

```csharp
var values = VolumetricCloudParams.From(settings, ambientTopLinear, ambientBottomLinear, planetRadius, referenceUp);
VolumetricClouds.Publish(this, values.WithQuality(3)); // 0 off, 1 low, 2 medium, 3 high

VolumetricClouds.Advance(Time.deltaTime); // every frame
VolumetricClouds.Clear(this);             // in OnDisable
```

For flat ground use `VolumetricCloudParams.FromFlat(settings, ambientTopLinear, ambientBottomLinear, groundHeight)` instead of `From`. If the camera looks down through the clouds at transparent objects, set the feature's Pass Event to After Rendering Transparents. Chain `.WithArea(rect, edgeFade)` to keep the clouds inside a map's edges.

`CloudSettings` is serializable, so it can sit in your own config asset.

### Stylised clouds

Set `CloudSettings.type` to `CloudType.Stylised` for single clouds painted like an anime sky instead: ragged, crisp edges with a few wispy stretches, a white sunlit band over flat blue shade, and tails that break into scraps, yet solid from below and from every side. The default stays `Volumetric`. Everything above works the same way (the noise volume is not needed; their shapes are modelled on the GPU the first time they are drawn, which needs compute shaders), and their own settings are in `CloudSettings.stylised`. Use `.WithBrightness(value)` to dim either type at night.

Over a map seen from above, use `.WithArea(rect, edgeFade)` so the layer is laid out once for the map, `.WithFade(start, end)` to follow the camera's zoom, `Stylised.Share` for the weather and `stylised.maxDrawn` for how many clouds may be in view. With `stylised.shadowSize` above 0 they throw shadows: include `Shaders/CloudShadow.hlsl` and call `FraumaCloudShadow(xz)`.

## Installation

From the root of your Unity project:

```
git submodule add https://github.com/Frauma/Frauma.Lux.git Assets/Frauma.Lux
```

If your scripts use an asmdef, add a reference to `Frauma.Lux.Runtime`. When cloning a project that already uses the library, run `git submodule update --init`.

Keep the shaders in `Shaders/Resources` where they are: they are loaded by name at runtime and would be left out of builds otherwise.
