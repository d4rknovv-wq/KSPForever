Texture2D<float4> SrcColor : register(t0);
RWTexture2D<float4> DstColor : register(u0);

cbuffer EasuCB : register(b0) {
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

float Luma(float3 c) {
    return dot(c, float3(0.299, 0.587, 0.114));
}

float3 LoadSrc(int2 p) {
    int2 maxP = int2(max(1.0, SrcSize.x) - 1.0, max(1.0, SrcSize.y) - 1.0);
    p = clamp(p, int2(0, 0), maxP);
    float3 c = SrcColor.Load(int3(p, 0)).rgb;
    return (any(isnan(c)) || any(isinf(c))) ? float3(0.0, 0.0, 0.0) : max(float3(0.0, 0.0, 0.0), c);
}

void AccumTap(
    inout float3 colorSum,
    inout float weightSum,
    float2 off,
    float2 dir,
    float2 len,
    float lob,
    float clp,
    float3 c)
{
    float2 v;
    v.x = off.x * dir.x + off.y * dir.y;
    v.y = off.x * (-dir.y) + off.y * dir.x;
    v *= len;
    float d2 = min(dot(v, v), clp);
    float wB = 0.4 * d2 - 1.0;
    float wA = lob * d2 - 1.0;
    wB *= wB;
    wA *= wA;
    wB = 1.5625 * wB - 0.5625;
    float w = wB * wA;
    colorSum += c * w;
    weightSum += w;
}

[numthreads(8, 8, 1)]
void main(uint3 dtid : SV_DispatchThreadID) {
    uint2 outSz = uint2(DstSize);
    if (dtid.x >= outSz.x || dtid.y >= outSz.y) return;

    float2 pp = (float2(dtid.xy) + 0.5) * (SrcSize * InvDstSize) - 0.5;
    float2 fp = floor(pp);
    float2 f = pp - fp;
    int2 ip = int2(fp);

    // 12-tap cross-plus-corners neighborhood around (ip, fp)
    float3 b = LoadSrc(ip + int2(0, -1));
    float3 c = LoadSrc(ip + int2(1, -1));
    float3 e = LoadSrc(ip + int2(-1, 0));
    float3 f0 = LoadSrc(ip + int2(0, 0));
    float3 g = LoadSrc(ip + int2(1, 0));
    float3 h = LoadSrc(ip + int2(2, 0));
    float3 i = LoadSrc(ip + int2(-1, 1));
    float3 j = LoadSrc(ip + int2(0, 1));
    float3 k = LoadSrc(ip + int2(1, 1));
    float3 l = LoadSrc(ip + int2(2, 1));
    float3 n = LoadSrc(ip + int2(0, 2));
    float3 o = LoadSrc(ip + int2(1, 2));

    float bL = Luma(b), cL = Luma(c);
    float eL = Luma(e), fL = Luma(f0), gL = Luma(g), hL = Luma(h);
    float iL = Luma(i), jL = Luma(j), kL = Luma(k), lL = Luma(l);
    float nL = Luma(n), oL = Luma(o);

    // Local gradient & anisotropic edge strength
    float gx0 = (gL - eL);
    float gy0 = (jL - bL);
    float gx1 = (hL - fL);
    float gy1 = (kL - cL);
    float gx2 = (kL - iL);
    float gy2 = (nL - fL);
    float gx3 = (lL - jL);
    float gy3 = (oL - gL);

    float w0 = (1.0 - f.x) * (1.0 - f.y);
    float w1 = f.x * (1.0 - f.y);
    float w2 = (1.0 - f.x) * f.y;
    float w3 = f.x * f.y;

    float2 grad = float2(
        gx0 * w0 + gx1 * w1 + gx2 * w2 + gx3 * w3,
        gy0 * w0 + gy1 * w1 + gy2 * w2 + gy3 * w3
    );
    float lenG = sqrt(dot(grad, grad) + 1e-6);
    float2 dir = grad / lenG;
    float edgeLen = saturate(lenG * 4.0);

    float stretch = (dot(dir, dir)) / max(1e-4, max(abs(dir.x), abs(dir.y)));
    float2 len = float2(1.0 + (stretch - 1.0) * edgeLen, 1.0 - 0.5 * edgeLen);
    float lob = 0.5 + (0.21 - 0.5) * edgeLen;
    float clp = 1.0 / max(1e-4, lob);

    float3 min4 = min(min(f0, g), min(j, k));
    float3 max4 = max(max(f0, g), max(j, k));

    float3 aC = float3(0.0, 0.0, 0.0);
    float aW = 0.0;
    AccumTap(aC, aW, float2(0, -1) - f, dir, len, lob, clp, b);
    AccumTap(aC, aW, float2(1, -1) - f, dir, len, lob, clp, c);
    AccumTap(aC, aW, float2(-1, 0) - f, dir, len, lob, clp, e);
    AccumTap(aC, aW, float2(0, 0) - f, dir, len, lob, clp, f0);
    AccumTap(aC, aW, float2(1, 0) - f, dir, len, lob, clp, g);
    AccumTap(aC, aW, float2(2, 0) - f, dir, len, lob, clp, h);
    AccumTap(aC, aW, float2(-1, 1) - f, dir, len, lob, clp, i);
    AccumTap(aC, aW, float2(0, 1) - f, dir, len, lob, clp, j);
    AccumTap(aC, aW, float2(1, 1) - f, dir, len, lob, clp, k);
    AccumTap(aC, aW, float2(2, 1) - f, dir, len, lob, clp, l);
    AccumTap(aC, aW, float2(0, 2) - f, dir, len, lob, clp, n);
    AccumTap(aC, aW, float2(1, 2) - f, dir, len, lob, clp, o);

    float3 res = (aW > 1e-5) ? (aC / aW) : f0;
    res = clamp(res, min4, max4);
    DstColor[dtid.xy] = float4(res, 1.0);
}
