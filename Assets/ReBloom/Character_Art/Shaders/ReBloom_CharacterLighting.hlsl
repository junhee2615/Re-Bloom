#ifndef REBLOOM_CHARACTER_LIGHTING_INCLUDED
#define REBLOOM_CHARACTER_LIGHTING_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// Helper functions identical to Flat Kit Lighting_DR.hlsl.

inline half NdotLTransition(half3 normal, half3 lightDir, half selfShadingSize, half shadowEdgeSize, half flatness) {
    const half NdotL = dot(normal, lightDir);
    const half angleDiff = saturate((NdotL * 0.5 + 0.5) - selfShadingSize);
    const half angleDiffTransition = smoothstep(0, shadowEdgeSize, angleDiff);
    return lerp(angleDiff, angleDiffTransition, flatness);
}

inline half NdotLTransitionPrimary(half3 normal, half3 lightDir) {
    return NdotLTransition(normal, lightDir, _SelfShadingSize, _ShadowEdgeSize, _Flatness);
}

#if defined(DR_CEL_EXTRA_ON)
inline half NdotLTransitionExtra(half3 normal, half3 lightDir) {
    return NdotLTransition(normal, lightDir, _SelfShadingSizeExtra, _ShadowEdgeSizeExtra, _FlatnessExtra);
}
#endif

inline half NdotLTransitionTexture(half3 normal, half3 lightDir, sampler2D stepTex) {
    const half NdotL = dot(normal, lightDir);
    const half angleDiff = saturate((NdotL * 0.5 + 0.5) - _SelfShadingSize * 0.0);
    const half4 rampColor = tex2D(stepTex, half2(angleDiff, 0.5));
    const half angleDiffTransition = rampColor.r;
    return angleDiffTransition;
}

inline void ApplyLightToColor(Light light, inout half3 c) {
    #if defined(_UNITYSHADOWMODE_MULTIPLY)
    c *= lerp(1, light.shadowAttenuation, _UnityShadowPower);
    #endif
    #if defined(_UNITYSHADOWMODE_COLOR)
    c = lerp(lerp(c, _UnityShadowColor.rgb, _UnityShadowColor.a), c, light.shadowAttenuation);
    #endif
    c.rgb *= light.color * light.distanceAttenuation;
}

// Cel-shading with a fixed (pre-set) direction; no scene-light override.
half3 LightingPhysicallyBased_DSTRM(Light light, InputData inputData)
{
    half4 c = _BaseColor;

#if defined(_CELPRIMARYMODE_SINGLE)
    const half NdotLTPrimary = NdotLTransitionPrimary(inputData.normalWS, light.direction);
    c = lerp(_ColorDim, c, NdotLTPrimary);
#endif

#if defined(_CELPRIMARYMODE_STEPS)
    const half NdotLTSteps = NdotLTransitionTexture(inputData.normalWS, light.direction, _CelStepTexture);
    c = lerp(_ColorDimSteps, c, NdotLTSteps);
#endif

#if defined(_CELPRIMARYMODE_CURVE)
    const half NdotLTCurve = NdotLTransitionTexture(inputData.normalWS, light.direction, _CelCurveTexture);
    c = lerp(_ColorDimCurve, c, NdotLTCurve);
#endif

#if defined(DR_CEL_EXTRA_ON)
    const half NdotLTExtra = NdotLTransitionExtra(inputData.normalWS, light.direction);
    c = lerp(_ColorDimExtra, c, NdotLTExtra);
#endif

#if defined(DR_GRADIENT_ON)
    const float angleRadians = _GradientAngle / 180.0 * PI;
#if defined(_GRADIENTSPACE_WORLD)
    const float2 position = inputData.positionWS.xy;
#else
    const float2 position = TransformWorldToObject(inputData.positionWS).xy;
#endif
    const float posGradRotated = (position.x - _GradientCenterX) * sin(angleRadians) +
                                 (position.y - _GradientCenterY) * cos(angleRadians);
    const half gradientFactor = saturate((_GradientSize * 0.5 - posGradRotated) / _GradientSize);
    c = lerp(c, _ColorGradient, gradientFactor);
#endif

    const half NdotL = dot(inputData.normalWS, light.direction);

#if defined(DR_RIM_ON)
    const float rim = 1.0 - dot(inputData.viewDirectionWS, inputData.normalWS);
    const float rimSpread = 1.0 - _FlatRimSize - NdotL * _FlatRimLightAlign;
    const float rimEdgeSmooth = _FlatRimEdgeSmoothness;
    const float rimTransition = smoothstep(rimSpread - rimEdgeSmooth * 0.5, rimSpread + rimEdgeSmooth * 0.5, rim);
    c.rgb = lerp(c.rgb, _FlatRimColor.rgb, rimTransition * _FlatRimColor.a);
#endif

#if defined(DR_SPECULAR_ON)
    const float3 halfVector = normalize(light.direction + inputData.viewDirectionWS);
    const float NdotH = dot(inputData.normalWS, halfVector) * 0.5 + 0.5;
    const float specular = saturate(pow(abs(NdotH), 100.0 * (1.0 - _FlatSpecularSize) * (1.0 - _FlatSpecularSize)));
    const float specularTransition = smoothstep(0.5 - _FlatSpecularEdgeSmoothness * 0.1,
                                                0.5 + _FlatSpecularEdgeSmoothness * 0.1, specular);
    c = lerp(c, _FlatSpecularColor, specularTransition);
#endif

    // Fixed light: color = white, distanceAttenuation = 1 → multiply is a no-op.
    // Shadow modes (_UNITYSHADOWMODE_*) are also inert (shadowAttenuation = 1).
    ApplyLightToColor(light, c.rgb);
    return c.rgb;
}

// Fragment function: uses a single fixed virtual light; completely ignores scene lighting.
// _LightmapDirection (per-material) sets the fixed light direction.
half4 UniversalFragment_DSTRM(InputData inputData, SurfaceData surfaceData, float2 uv)
{
    // Fixed virtual directional light — independent of all scene lights.
    // URP 17.3 RealtimeLights.hlsl includes a uint layerMask field, but no
    // DEFAULT_LIGHT_LAYERS constant. This virtual light never participates in
    // IsMatchingLightLayer; zero-initialize unused fields instead of inventing a mask.
    Light mainLight = (Light)0;
    mainLight.direction     = normalize(_LightmapDirection);
    mainLight.color         = half3(1, 1, 1);
    mainLight.distanceAttenuation = 1.0;
    mainLight.shadowAttenuation   = 1.0;

    const half4 albedo = half4(surfaceData.albedo + surfaceData.emission, surfaceData.alpha);
    const float2 detailUV = TRANSFORM_TEX(uv, _DetailMap);
    const half4 detail = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, detailUV);

    // Cel-shaded color using fixed light; no additional lights, no GI/ambient.
    half3 color = LightingPhysicallyBased_DSTRM(mainLight, inputData);

    // Base map blending.
    {
#if defined(_TEXTUREBLENDINGMODE_ADD)
        color += lerp(half3(0.0f, 0.0f, 0.0f), albedo.rgb, _TextureImpact);
#else
        color *= lerp(half3(1.0f, 1.0f, 1.0f), albedo.rgb, _TextureImpact);
#endif
    }

    // Detail map blending.
    {
#if defined(_DETAILMAPBLENDINGMODE_ADD)
        color += lerp(0, _DetailMapColor.rgb, detail.rgb * _DetailMapImpact).rgb;
#endif
#if defined(_DETAILMAPBLENDINGMODE_MULTIPLY)
        color *= lerp(1, detail.rgb * _DetailMapColor.rgb, _DetailMapImpact).rgb;
#endif
#if defined(_DETAILMAPBLENDINGMODE_INTERPOLATE)
        color = lerp(color, detail.rgb, _DetailMapImpact * _DetailMapColor.rgb * detail.a).rgb;
#endif
    }

    color += surfaceData.emission;

    return half4(color, surfaceData.alpha);
}

#endif // REBLOOM_CHARACTER_LIGHTING_INCLUDED
