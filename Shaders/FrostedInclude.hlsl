// #ifndef FROSTED_INCLUDE
// #define FROSTED_INCLUDE
// void FrostedBlur_float(float2 UV, float BlurRadius, float SampleCount, out float3 Color)
// {
//     float3 result = 0;
//     float total = 0;

//     int count = (int)SampleCount;

//     for(int x = -count; x <= count; x++)
//     {
//         for(int y = -count; y <= count; y++)
//         {
//             float2 offset = float2(x, y) * BlurRadius;

//             float2 sampleUV = UV + offset;

//             float3 sceneCol = SHADERGRAPH_SAMPLE_SCENE_COLOR(sampleUV);

//             float weight = 1.0;

//             result += sceneCol * weight;
//             total += weight;
//         }
//     }

//     Color = result / total;
// }
// #endif
#ifndef FROSTED_INCLUDE
#define FROSTED_INCLUDE

void FrostedBlur_float(float2 UV, float BlurStrength, float SampleCount, out float3 Color)
{
    float3 combinedColor = 0;
    float spread = BlurStrength * 0.01; // Scale down for easier slider control
    
    for (int i = 0; i < SampleCount; i++)
    {
        // Simple pseudo-random distribution
        float angle = i * 2.39996; // Golden angle
        float radius = sqrt(i) * spread;
        float2 offset = float2(cos(angle), sin(angle)) * radius;

        combinedColor += SHADERGRAPH_SAMPLE_SCENE_COLOR(UV + offset);
    }

    Color = combinedColor / SampleCount;
}

#endif