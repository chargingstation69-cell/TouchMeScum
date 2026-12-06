// Passes shared by the FX shaders: inverted-hull outline and shadow caster.
#ifndef FX_PASSES_INCLUDED
#define FX_PASSES_INCLUDED

#include "FxCommon.cginc"

// ---------- Outline (inverted hull, constant width in screen pixels) ----------
struct FxOutV2F
{
    float4 pos : SV_POSITION;
    float2 uv : TEXCOORD0;
    UNITY_FOG_COORDS(1)
};

FxOutV2F FxOutlineVert(FxAppData v)
{
    FxOutV2F o;
    UNITY_INITIALIZE_OUTPUT(FxOutV2F, o);
    FxTouchObject(v.vertex, v.normal);
    o.uv = TRANSFORM_TEX(v.uv, _MainTex);
    float4 clip = UnityObjectToClipPos(v.vertex);
    // No outline on transparent layers, on materials whose MToon outline is off (eyes, brows...), or when width is 0.
    bool on = _OutlineWidthMode > 0.5 && _FxZWrite > 0.5 && _FxDst < 0.5 && _Fx_OutlineWidth > 0;
    float3 nClip = mul((float3x3)UNITY_MATRIX_VP, UnityObjectToWorldNormal(v.normal));
    float2 dir = nClip.xy;
    float len = length(dir);
    dir = len > 1e-5 ? dir / len : float2(0, 0);
    clip.xy += dir * (_Fx_OutlineWidth * 2.0 / _ScreenParams.xy) * clip.w;
    o.pos = on ? clip : float4(0, 0, 0, 0); // w = 0 -> culled
    UNITY_TRANSFER_FOG(o, o.pos);
    return o;
}

fixed4 FxOutlineFrag(FxOutV2F i) : SV_Target
{
    fixed4 a = FxAlbedo(i.uv);
    fixed3 c = lerp(a.rgb * _Fx_OutlineColor.rgb, _Fx_OutlineColor.rgb, _Fx_OutlineColor.a);
    fixed4 col = fixed4(c, 1);
    UNITY_APPLY_FOG(i.fogCoord, col);
    return col;
}

// ---------- Shadow caster ----------
struct FxShadowV2F
{
    V2F_SHADOW_CASTER;
    float2 uv : TEXCOORD1;
};

FxShadowV2F FxShadowVert(appdata_base v)
{
    FxShadowV2F o;
    UNITY_INITIALIZE_OUTPUT(FxShadowV2F, o);
    FxTouchObject(v.vertex, v.normal);
    o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
    TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
    return o;
}

float4 FxShadowFrag(FxShadowV2F i) : SV_Target
{
    if (_FxDst > 0.5) discard; // blended layers (eye highlights, blush...) don't cast shadows
    FxAlbedo(i.uv);
    SHADOW_CASTER_FRAGMENT(i)
}

#endif
