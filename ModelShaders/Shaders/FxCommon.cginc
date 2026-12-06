// Shared bits for the FX character shaders.
//
// Per-material properties (set by the ModelShaders plugin from the material's original shader, or kept
// from MToon when the names match): _MainTex, _Color, _Cutoff, _ShadeColor, _EmissionMap, _EmissionColor,
// _OutlineWidthMode, and the _Fx* render-state values.
//
// Tunables are GLOBAL shader properties (not in any Properties block, so the global value is what's used).
// The plugin sets them from BepInEx\config\modelshaders.cfg and re-applies when the file is saved.

#ifndef FX_COMMON_INCLUDED
#define FX_COMMON_INCLUDED

#include "UnityCG.cginc"
#include "Lighting.cginc"
#include "AutoLight.cginc"
#include "FxTouch.cginc"

sampler2D _MainTex; float4 _MainTex_ST;
fixed4 _Color;
fixed4 _ShadeColor;
sampler2D _EmissionMap; fixed4 _EmissionColor;
float _Cutoff;
float _FxAlphaTest;
float _OutlineWidthMode;
float _FxZWrite;
float _FxDst;

// Globals (tunables)
float4 _Fx_RimColor;      // rgb color, a = strength
float  _Fx_RimPower;
float4 _Fx_ShadowColor;   // multiplies albedo in shadow
float  _Fx_ShadowThreshold;
float  _Fx_ShadowSoftness;
float  _Fx_Bands;         // number of light bands (1 = classic two-tone)
float4 _Fx_SpecColor;     // rgb, a = strength
float  _Fx_SpecSize;
float  _Fx_OutlineWidth;  // in object-ish units scaled by distance
float4 _Fx_OutlineColor;  // rgb multiplies albedo, a = how much albedo is replaced by the color
float  _Fx_Ambient;
float4 _Fx_SSSColor;      // warm terminator color for Glossy, a = strength
float  _Fx_Gloss;
float4 _Fx_HoloColor;
float  _Fx_ScanDensity;
float  _Fx_ScanSpeed;
float  _Fx_Flicker;

struct FxAppData
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct FxV2F
{
    float4 pos : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 wpos : TEXCOORD1;
    float3 wnormal : TEXCOORD2;
    UNITY_FOG_COORDS(3)
    UNITY_LIGHTING_COORDS(4, 5)
};

FxV2F FxVert(FxAppData v)
{
    FxV2F o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_OUTPUT(FxV2F, o);
    FxTouchObject(v.vertex, v.normal);
    o.pos = UnityObjectToClipPos(v.vertex);
    o.uv = TRANSFORM_TEX(v.uv, _MainTex);
    o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
    o.wnormal = UnityObjectToWorldNormal(v.normal);
    UNITY_TRANSFER_FOG(o, o.pos);
    UNITY_TRANSFER_LIGHTING(o, v.uv);
    return o;
}

// The game's own body (Toony Colors Pro 2/User/SkinShader) has no _MainTex: its skin is a base layer with
// overlays on top (underwear, socks, gloves, pubes, tattoos). The plugin sets _FxSkin = 1 on those materials
// and their layer textures carry straight over.
float _FxSkin;
sampler2D _SkinLayer, _UnderwearLayer, _Tattoos, _Pubes, _Socks, _Gloves, _TattoosGlow;

fixed3 FxOver(fixed3 c, fixed4 l) { return lerp(c, l.rgb, l.a); }

fixed4 FxAlbedo(float2 uv)
{
    fixed4 a;
    UNITY_BRANCH
    if (_FxSkin > 0.5)
    {
        fixed3 c = tex2D(_SkinLayer, uv).rgb;
        c = FxOver(c, tex2D(_Pubes, uv));
        c = FxOver(c, tex2D(_Tattoos, uv));
        c = FxOver(c, tex2D(_UnderwearLayer, uv));
        c = FxOver(c, tex2D(_Socks, uv));
        c = FxOver(c, tex2D(_Gloves, uv));
        a = fixed4(c * _Color.rgb, 1);
    }
    else
    {
        a = tex2D(_MainTex, uv) * _Color;
        if (_FxAlphaTest > 0.5) clip(a.a - _Cutoff);
    }
    return a;
}

// Light direction and color for the current pass (directional or point/spot in ForwardAdd).
void FxLight(float3 wpos, out float3 L, out float3 lightCol)
{
    L = normalize(UnityWorldSpaceLightDir(wpos));
    lightCol = _LightColor0.rgb;
}

// Two-sided lighting: flip the normal on back faces (double-sided hair/skirts).
float3 FxNormal(float3 wnormal, float facing)
{
    float3 n = normalize(wnormal);
    return facing > 0 ? n : -n;
}

// Quantized light: Bands=1 gives lit/shadow; more gives stepped gradients. Softness blurs the steps.
float FxBand(float x)
{
    float soft = max(1e-3, _Fx_ShadowSoftness);
    float lit = smoothstep(-soft, soft, x - _Fx_ShadowThreshold);
    float bands = max(1, round(_Fx_Bands));
    if (bands < 1.5) return lit;
    float t = saturate((x - _Fx_ShadowThreshold) / max(1e-3, 1 - _Fx_ShadowThreshold)) * (bands - 1);
    float w = min(0.49, soft * bands);
    float q = floor(t) + smoothstep(0.5 - w, 0.5 + w, frac(t));
    return lit * (1 + q) / bands;
}

fixed3 FxEmission(float2 uv)
{
    fixed4 g = tex2D(_TattoosGlow, uv);
    fixed3 e = tex2D(_EmissionMap, uv).rgb * _EmissionColor.rgb;
    return _FxSkin > 0.5 ? g.rgb * g.a : e;
}

#endif
