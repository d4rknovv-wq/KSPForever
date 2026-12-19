Texture2D<float4> SrcColor : register(t0);
RWTexture2D<float4> DstColor : register(u0);

cbuffer RcasCB : register(b0) {
    float2 SrcSize;
    float2 DstSize;
    float2 InvSrcSize;
    float2 InvDstSize;
    float2 JitterPx;
    float BlendAlpha;
    uint ResetHistory;
    uint HasMotionVectors;
    float Sharpness;
    float2 Pad;
};

float3 LoadClamp(int2 p, int2 maxP) {
    p = clamp(p, int2(0, 0), maxP);
    float3 c = SrcColor.Load(int3(p, 0)).rgb;
    return (any(isnan(c)) || any(isinf(c))) ? float3(0.0, 0.0, 0.0) : max(float3(0.0, 0.0, 0.0), c);
}

[numthreads(8, 8, 1)]
void main(uint3 dtid : SV_DispatchThreadID) {
    uint2 outSz = uint2(DstSize);
    if (dtid.x >= outSz.x || dtid.y >= outSz.y) return;

    int2 ip = int2(dtid.xy);
    int2 maxP = int2(max(1, (int)outSz.x) - 1, max(1, (int)outSz.y) - 1);

    float3 e = LoadClamp(ip, maxP);
    if (Sharpness <= 0.001) {
        DstColor[dtid.xy] = float4(e, 1.0);
        return;
    }

    float3 b = LoadClamp(ip + int2(0, -1), maxP);
    float3 d = LoadClamp(ip + int2(-1, 0), maxP);
    float3 f = LoadClamp(ip + int2(1, 0), maxP);
    float3 h = LoadClamp(ip + int2(0, 1), maxP);

    float3 mn = min(min(b, d), min(f, h));
    float3 mx = max(max(b, d), max(f, h));
    float bL = dot(b, float3(0.299, 0.587, 0.114));
    float dL = dot(d, float3(0.299, 0.587, 0.114));
    float eL = dot(e, float3(0.299, 0.587, 0.114));
    float fL = dot(f, float3(0.299, 0.587, 0.114));
    float hL = dot(h, float3(0.299, 0.587, 0.114));

    float mnL = min(min(bL, dL), min(fL, hL));
    float mxL = max(max(bL, dL), max(fL, hL));

    float hitMin = min(mnL, eL) / max(4.0 * mxL, 1e-4);
    float hitMax = (1.0 - max(mxL, eL)) / min(4.0 * mnL - 4.0, -1e-4);
    float lobeRaw = max(-hitMin, hitMax);

    float s1 = saturate(Sharpness);
    float s2 = saturate(Sharpness - 1.0);
    float sharpFactor = (s2 > 0.0)
        ? lerp(-0.22, -0.238, s2)
        : lerp(-0.02, -0.22, s1);
    float lobe = clamp(lobeRaw, sharpFactor, 0.0);

    float rcp = 1.0 / (4.0 * lobe + 1.0);
    float3 res = (lobe * (b + d + f + h) + e) * rcp;
    if (s2 > 0.0) {
        res = res + (e - 0.25 * (b + d + f + h)) * (0.45 * s2);
    }
    float3 minC = min(mn, e);
    float3 maxC = max(mx, e) * (1.0 + 0.25 * s2);
    res = max(float3(0.0, 0.0, 0.0), clamp(res, minC * (1.0 - 0.15 * s2), maxC));
    DstColor[dtid.xy] = float4(res, 1.0);
}
