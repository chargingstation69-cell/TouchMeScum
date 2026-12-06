// Additive sci-fi hologram: fresnel glow, scrolling scanlines, flicker and occasional horizontal glitch slices.
Shader "FX/Hologram"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Color ("Color", Color) = (1,1,1,1)
        _Cutoff ("Cutoff", Range(0,1)) = 0.5
        [HideInInspector] _FxSkin ("", Float) = 0
        [HideInInspector] _FxPrint ("", Float) = 0
        [HideInInspector] _SkinLayer ("", 2D) = "white" {}
        [HideInInspector] _UnderwearLayer ("", 2D) = "black" {}
        [HideInInspector] _Tattoos ("", 2D) = "black" {}
        [HideInInspector] _Pubes ("", 2D) = "black" {}
        [HideInInspector] _Socks ("", 2D) = "black" {}
        [HideInInspector] _Gloves ("", 2D) = "black" {}
        [HideInInspector] _TattoosGlow ("", 2D) = "black" {}
        [HideInInspector] _FxAlphaTest ("", Float) = 0
        [HideInInspector] _FxZWrite ("", Float) = 1
        [HideInInspector] _FxDst ("", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" }

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="ForwardBase" }
            Blend One One
            ZWrite [_FxZWrite]
            Cull Back
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "FxCommon.cginc"

            float Hash(float x) { return frac(sin(x * 12.9898) * 43758.5453); }

            FxV2F vert(FxAppData v)
            {
                FxV2F o;
                UNITY_INITIALIZE_OUTPUT(FxV2F, o);
                FxTouchObject(v.vertex, v.normal);
                float3 wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                // Glitch: now and then shove a thin horizontal slice sideways.
                float tick = floor(_Time.y * 12);
                float slice = floor(wpos.y * 18);
                float g = step(0.985, Hash(slice + tick * 7.13)) * (Hash(tick) - 0.5) * 0.06 * _Fx_Flicker;
                wpos += UNITY_MATRIX_V[0].xyz * g;
                o.pos = mul(UNITY_MATRIX_VP, float4(wpos, 1));
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.wpos = wpos;
                o.wnormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(FxV2F i) : SV_Target
            {
                fixed4 albedo = FxAlbedo(i.uv);
                float3 n = normalize(i.wnormal);
                float3 V = normalize(_WorldSpaceCameraPos - i.wpos);
                float fres = pow(1 - saturate(abs(dot(n, V))), 2.2);
                float scan = 0.5 + 0.5 * sin(i.wpos.y * _Fx_ScanDensity - _Time.y * _Fx_ScanSpeed);
                scan = smoothstep(0.35, 1, scan);
                float band = smoothstep(0.96, 1, frac(i.wpos.y * 0.6 - _Time.y * 0.35)); // slow bright sweep
                float flick = 1 - _Fx_Flicker * 0.6 * step(0.93, Hash(floor(_Time.y * 24)));
                float lum = dot(albedo.rgb, float3(0.3, 0.59, 0.11));
                float3 col = _Fx_HoloColor.rgb * (0.08 + lum * 0.45 + fres * 1.3 + scan * 0.22 + band * 0.8);
                col *= flick * _Fx_HoloColor.a * albedo.a;
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
