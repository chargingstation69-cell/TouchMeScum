// Touch effects, drawn for the Touch plugin: finger dents while she is held, a ripple where a slap lands,
// and a fading red handprint. Touch sends them every frame as global arrays (no plugin dependency):
//
//   _Fx_TouchP[k]  xyz = center (world), w = size: dent radius / ripple reach / hand scale (1 = 4 cm hand size)
//   _Fx_TouchD[k]  xyz = direction into her (unit), w = kind: 1 dent, 2 ripple, 3 handprint
//   _Fx_TouchE[k]  x = dent depth (m) / ripple amplitude (m) / handprint strength (0-1), y = ripple age (s)
//   _Fx_TouchF[k]  handprint only: xyz = finger direction across the surface (unit), w = thumb side (+-1)
//   _Fx_TouchCount number of entries in use
//
// The center isn't exactly on her skin (Touch only knows where the hand is), so each effect reaches the
// surface that faces the hand within a slab along the press direction, and is measured across the surface
// (distance from the line through the center). Dents and ripples move the surface along that direction in
// every vertex path (main, outline, shadow) so clothing and the Cel outline follow the skin; the lighting
// normal is bent per pixel so a dent shows from the front too. Handprints only tint materials with
// _FxPrint = 1 (skin), set by the ModelShaders plugin.

#ifndef FX_TOUCH_INCLUDED
#define FX_TOUCH_INCLUDED

#define FX_TOUCH_MAX 32
float4 _Fx_TouchP[FX_TOUCH_MAX];
float4 _Fx_TouchD[FX_TOUCH_MAX];
float4 _Fx_TouchE[FX_TOUCH_MAX];
float4 _Fx_TouchF[FX_TOUCH_MAX];
float  _Fx_TouchCount;
float  _FxPrint;

// How much an effect reaches a point: only surfaces facing the hand, between a little behind the center and
// a hand's thickness past it.
float FxTouchReach(float along, float3 n, float3 D)
{
    float slab = smoothstep(-0.06, -0.03, along) * (1 - smoothstep(0.09, 0.13, along));
    float facing = saturate((-dot(n, D) - 0.05) * 3.0);
    return slab * facing;
}

// Displacement (world, pushed into her along each effect's direction) at p, and the push's gradient across
// the surface (for the lighting normal).
void FxTouchField(float3 p, float3 n, out float3 disp, out float3 grad)
{
    disp = 0;
    grad = 0;
    int count = (int)_Fx_TouchCount;
    [loop]
    for (int k = 0; k < FX_TOUCH_MAX; k++)
    {
        if (k >= count) break;
        float kind = _Fx_TouchD[k].w;
        if (kind > 2.5) continue; // handprints don't move the surface
        float3 D = _Fx_TouchD[k].xyz;
        float3 q = p - _Fx_TouchP[k].xyz;
        float along = dot(q, D);
        float3 lat = q - D * along;
        float r2 = dot(lat, lat);
        float s = _Fx_TouchP[k].w;
        float A = _Fx_TouchE[k].x;
        float h, dhr; // push (m) and d(push)/dr divided by r, so the gradient is lat * dhr
        if (kind < 1.5)
        {
            // Dent with a slight bulge around it (about the same volume pushed out as in).
            float s2 = s * s;
            if (r2 > 25 * s2) continue;
            float g = exp(-r2 / s2);
            float b = exp(-r2 / (4.84 * s2));
            h = A * (g - 0.2 * b);
            dhr = A * (-2 * g / s2 + 0.4 * b / (4.84 * s2));
        }
        else
        {
            // Slap: a quick dent where the hand landed, then a ring that spreads outward and dies away.
            if (r2 > s * s) continue;
            float r = sqrt(r2) + 1e-5;
            float t = _Fx_TouchE[k].y;
            const float speed = 0.45, wave = 6.2832 / 0.035, width = 0.025, s0 = 0.03;
            float x = r - speed * t;
            float env = exp(-x * x / (width * width));
            float decay = exp(-t / 0.3) * (1 - smoothstep(0.6 * s, s, r));
            float c = cos(wave * x);
            float imp = 1.5 * exp(-t / 0.05) * exp(-r2 / (s0 * s0));
            h = A * (decay * c * env + imp);
            float dr = A * (decay * env * (-wave * sin(wave * x) - c * 2 * x / (width * width)) - imp * 2 * r / (s0 * s0));
            dhr = dr / r;
        }
        float w = FxTouchReach(along, n, D);
        disp += D * (h * w);
        grad += lat * (dhr * w);
    }
    float m = length(disp);
    if (m > 0.025) disp *= 0.025 / m;
}

// Object-space vertex, displaced by the touch effects. Call first thing in every vertex function.
void FxTouchObject(inout float4 vertex, float3 normal)
{
    if (_Fx_TouchCount < 0.5) return;
    float3 w = mul(unity_ObjectToWorld, vertex).xyz;
    float3 disp, grad;
    FxTouchField(w, normalize(UnityObjectToWorldNormal(normal)), disp, grad);
    vertex.xyz = mul(unity_WorldToObject, float4(w + disp, 1)).xyz;
}

// Lighting normal bent by the dents and ripples (the walls of a dent face its middle).
float3 FxTouchNormal(float3 n, float3 wpos)
{
    if (_Fx_TouchCount < 0.5) return n;
    float3 disp, grad;
    FxTouchField(wpos, n, disp, grad);
    grad -= n * dot(grad, n);
    return normalize(n + grad);
}

float FxSdCapsule(float2 p, float2 a, float2 b, float r)
{
    float2 pa = p - a, ba = b - a;
    float h = saturate(dot(pa, ba) / dot(ba, ba));
    return length(pa - ba * h) - r;
}

float FxSmin(float a, float b, float k)
{
    float h = saturate(0.5 + 0.5 * (b - a) / k);
    return lerp(b, a, h) - k * h * (1 - h);
}

// Signed distance (m) to a hand outline: x along the fingers from the palm's middle, y toward the thumb.
// Matches the Touch ghost hand at 4 cm hand size.
float FxHandSdf(float2 q)
{
    float d = (length(q / float2(0.050, 0.041)) - 1) * 0.041;                          // palm
    d = FxSmin(d, FxSdCapsule(q, float2(0.040, 0.027), float2(0.112, 0.036), 0.0092), 0.008);  // index
    d = FxSmin(d, FxSdCapsule(q, float2(0.043, 0.009), float2(0.124, 0.012), 0.0096), 0.008);  // middle
    d = FxSmin(d, FxSdCapsule(q, float2(0.040, -0.010), float2(0.116, -0.014), 0.0092), 0.008); // ring
    d = FxSmin(d, FxSdCapsule(q, float2(0.034, -0.027), float2(0.093, -0.037), 0.0082), 0.008); // little
    d = FxSmin(d, FxSdCapsule(q, float2(-0.020, 0.033), float2(0.016, 0.080), 0.0105), 0.010); // thumb
    return d;
}

// Skin color with any handprints on it.
fixed3 FxTouchPrint(fixed3 albedo, float3 p, float3 n)
{
    if (_FxPrint < 0.5 || _Fx_TouchCount < 0.5) return albedo;
    float mark = 0;
    int count = (int)_Fx_TouchCount;
    [loop]
    for (int k = 0; k < FX_TOUCH_MAX; k++)
    {
        if (k >= count) break;
        if (_Fx_TouchD[k].w < 2.5) continue;
        float3 D = _Fx_TouchD[k].xyz;
        float3 q = p - _Fx_TouchP[k].xyz;
        float along = dot(q, D);
        float3 lat = q - D * along;
        float sc = max(0.1, _Fx_TouchP[k].w);
        float3 F = _Fx_TouchF[k].xyz;
        float3 T = cross(D, F) * _Fx_TouchF[k].w;
        float2 uv = float2(dot(lat, F), dot(lat, T)) / sc;
        if (dot(uv, uv) > 0.04) continue; // more than 20 cm away
        float d = FxHandSdf(uv) * sc;
        float inside = 1 - smoothstep(-0.003, 0.004, d);
        // Blotchy, not a flat stamp.
        float blotch = 0.8 + 0.2 * sin(dot(p, float3(173, 211, 157))) * sin(dot(p, float3(-131, 97, 189)));
        mark += inside * blotch * _Fx_TouchE[k].x * FxTouchReach(along, n, D);
    }
    mark = saturate(mark);
    fixed3 red = albedo * fixed3(1.0, 0.5, 0.47) + fixed3(0.06, 0, 0);
    return lerp(albedo, red, mark * 0.75);
}

#endif
