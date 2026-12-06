// Soft "anime-PBR" skin: wrapped diffuse, warm subsurface glow along the shadow edge, glossy fresnel
// specular and a soft rim light. No outline.
Shader "FX/Glossy"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Color ("Color", Color) = (1,1,1,1)
        _Cutoff ("Cutoff", Range(0,1)) = 0.5
        _ShadeColor ("Model shade color", Color) = (0.72,0.64,0.78,1)
        _EmissionMap ("Emission", 2D) = "black" {}
        _EmissionColor ("Emission color", Color) = (0,0,0,1)
        [HideInInspector] _OutlineWidthMode ("", Float) = 1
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
        [HideInInspector] _FxSrc ("", Float) = 1
        [HideInInspector] _FxDst ("", Float) = 0
        [HideInInspector] _FxZWrite ("", Float) = 1
        [HideInInspector] _FxCull ("", Float) = 2
    }
    CGINCLUDE
    #include "FxCommon.cginc"

    float3 GlossyLight(FxV2F i, float3 n, fixed4 albedo, float atten, bool basePass)
    {
        float3 V = normalize(_WorldSpaceCameraPos - i.wpos);
        float3 L, lightCol; FxLight(i.wpos, L, lightCol);
        float ndl = dot(n, L);
        float wrap = saturate((ndl + 0.4) / 1.4);
        float lit = wrap * atten;
        float3 shade = lerp(_Fx_ShadowColor.rgb, _ShadeColor.rgb, _Fx_ShadowColor.a);
        float3 lc = basePass ? saturate(lightCol) : lightCol;

        float3 col = albedo.rgb * lerp(basePass ? shade : 0, 1, lit) * lc;
        // Warm band where light turns to shadow (fake subsurface scattering).
        float term = saturate(1 - abs(ndl - 0.05) * 3.0) * atten;
        col += albedo.rgb * _Fx_SSSColor.rgb * _Fx_SSSColor.a * term * lc;

        float3 H = normalize(L + V);
        float specPow = exp2(_Fx_Gloss * 10 + 1);
        float fresnel = 0.04 + 0.96 * pow(1 - saturate(dot(H, V)), 5);
        float spec = pow(saturate(dot(n, H)), specPow) * (specPow + 8) / 25.0 * fresnel * 4;
        col += spec * saturate(ndl) * atten * _Fx_SpecColor.rgb * _Fx_SpecColor.a * lc;

        if (basePass)
        {
            col += albedo.rgb * ShadeSH9(float4(n, 1)) * _Fx_Ambient;
            float fres = pow(1 - saturate(dot(n, V)), max(0.01, _Fx_RimPower));
            col += fres * _Fx_RimColor.rgb * _Fx_RimColor.a * (0.4 + 0.6 * lit);
            col += FxEmission(i.uv);
        }
        return col;
    }
    ENDCG

    SubShader
    {
        Tags { "RenderType"="Opaque" }

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="ForwardBase" }
            Blend [_FxSrc] [_FxDst]
            ZWrite [_FxZWrite]
            Cull [_FxCull]
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex FxVert
            #pragma fragment frag
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            fixed4 frag(FxV2F i, fixed facing : VFACE) : SV_Target
            {
                fixed4 albedo = FxAlbedo(i.uv);
                UNITY_LIGHT_ATTENUATION(atten, i, i.wpos);
                float3 n = FxTouchNormal(FxNormal(i.wnormal, facing), i.wpos);
                albedo.rgb = FxTouchPrint(albedo.rgb, i.wpos, n);
                fixed4 o = fixed4(GlossyLight(i, n, albedo, atten, true), albedo.a);
                UNITY_APPLY_FOG(i.fogCoord, o);
                return o;
            }
            ENDCG
        }

        Pass
        {
            Name "FORWARD_DELTA"
            Tags { "LightMode"="ForwardAdd" }
            Blend [_FxSrc] One
            ZWrite Off
            Cull [_FxCull]
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex FxVert
            #pragma fragment frag
            #pragma multi_compile_fwdadd_fullshadows
            #pragma multi_compile_fog
            fixed4 frag(FxV2F i, fixed facing : VFACE) : SV_Target
            {
                fixed4 albedo = FxAlbedo(i.uv);
                UNITY_LIGHT_ATTENUATION(atten, i, i.wpos);
                float3 n = FxTouchNormal(FxNormal(i.wnormal, facing), i.wpos);
                albedo.rgb = FxTouchPrint(albedo.rgb, i.wpos, n);
                fixed4 o = fixed4(GlossyLight(i, n, albedo, atten, false), albedo.a);
                UNITY_APPLY_FOG_COLOR(i.fogCoord, o, fixed4(0,0,0,0));
                return o;
            }
            ENDCG
        }

        Pass
        {
            Name "SHADOWCASTER"
            Tags { "LightMode"="ShadowCaster" }
            Cull [_FxCull]
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex FxShadowVert
            #pragma fragment FxShadowFrag
            #pragma multi_compile_shadowcaster
            #include "FxPasses.cginc"
            ENDCG
        }
    }
}
