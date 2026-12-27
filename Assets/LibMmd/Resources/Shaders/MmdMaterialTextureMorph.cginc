#ifndef LIBMMD_MATERIAL_TEXTURE_MORPH
#define LIBMMD_MATERIAL_TEXTURE_MORPH
float4 _TextureMul, _TextureAdd;
float4 _SphereTextureMul, _SphereTextureAdd;
float4 _ToonTextureMul, _ToonTextureAdd;
float _MainMorphEnabled, _ToonMorphEnabled, _SphereMorphMode;

// PMX texture coefficient alpha controls color blending, not pixel coverage.
// Reference behavior: babylon-mmd src/Loader/Shaders/mmdStandard.ts.
float3 MmdMorphTextureColor(float3 sampled, float4 multiply, float4 addition)
{
    float3 tinted = 1 + (sampled * multiply.rgb - 1) * multiply.a;
    return saturate(tinted * (1 + addition.a) - addition.a) + addition.rgb;
}
#endif
