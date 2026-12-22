# Frauma.Lux
URP advanced lighting library

## Contents

- `FakeVolumetric`: component that draws a Spot or Point light's volumetric fog, with an optional cookie and shadows on Spot lights. Press Bake in its inspector after changing the light.
- `FakeFog`: component that fills a box with ground fog, optionally coloured by the Adaptive Probe Volume.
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

## Installation

From the root of your Unity project:

```
git submodule add https://github.com/Frauma/Frauma.Lux.git Assets/Frauma.Lux
```

If your scripts use an asmdef, add a reference to `Frauma.Lux.Runtime`. When cloning a project that already uses the library, run `git submodule update --init`.

Keep the shaders in `Shaders/Resources` where they are: they are loaded by name at runtime and would be left out of builds otherwise.
