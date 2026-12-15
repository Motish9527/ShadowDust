// 黑色液體共用的雜訊與反光計算
#ifndef SHADOWDUST_BLACK_LIQUID_INCLUDED
#define SHADOWDUST_BLACK_LIQUID_INCLUDED

#include "UnityCG.cginc"

fixed4 _BaseColor;
fixed4 _SheenColor;
fixed4 _HighlightColor;
float _Gloss;

float liquidHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float liquidNoise(float2 p)
{
    float2 cell = floor(p);
    float2 f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(
        lerp(liquidHash(cell), liquidHash(cell + float2(1, 0)), f.x),
        lerp(liquidHash(cell + float2(0, 1)), liquidHash(cell + float2(1, 1)), f.x),
        f.y);
}

// normal 以畫面為準：x 向右、y 向上、z 朝向攝影機。主光在左上方，另有一道較弱的右側反光。
fixed3 shadeLiquid(float3 normal)
{
    float3 mainHalf = normalize(float3(-0.45, 0.6, 1.2));
    float3 sideHalf = normalize(float3(0.75, 0.1, 0.9));
    float main = pow(saturate(dot(normal, mainHalf)), _Gloss);
    float side = pow(saturate(dot(normal, sideHalf)), _Gloss * 0.6) * 0.35;
    float rim = pow(1 - saturate(normal.z), 2);
    return _BaseColor.rgb + _SheenColor.rgb * rim + _HighlightColor.rgb * (main + side);
}

#endif
