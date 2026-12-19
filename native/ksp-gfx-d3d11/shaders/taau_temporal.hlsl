Texture2D<float4> SrcColor : register(t0);
Texture2D<float4> HistoryColor : register(t1);
Texture2D<float4> MotionVectors : register(t2);
Texture2D<float4> DepthTex : register(t3);
SamplerState LinearClamp : register(s0);

RWTexture2D<float4> DstColor : register(u0);

cbuffer TaauCB : register(b0) {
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

// Karis luma-weighted tonemapping suppresses specular & thin-edge shimmer in temporal blending
float3 TonemapKaris(float3 c) {
    return c / (1.0 + Luma(c));
}

float3 UntonemapKaris(float3 c) {
    return c / max(1e-4, 1.0 - Luma(c));
}

float3 RgbToYCoCg(float3 c) {
    return float3(
        0.25 * c.r + 0.5 * c.g + 0.25 * c.b,
        0.5 * c.r - 0.5 * c.b,
        -0.25 * c.r + 0.5 * c.g - 0.25 * c.b
    );
}

float3 YCoCgToRgb(float3 y) {
    float t = y.x - y.z;
    return float3(t + y.y, y.x + y.z, t - y.y);
}

float3 ClipAABB(float3 aabbMin, float3 aabbMax, float3 q) {
    float3 pClip = 0.5 * (aabbMax + aabbMin);
    float3 eClip = 0.5 * (aabbMax - aabbMin) + 1e-5;
    float3 vClip = q - pClip;
    float3 vUnit = vClip / eClip;
    float3 aUnit = abs(vUnit);
    float maUnit = max(aUnit.x, max(aUnit.y, aUnit.z));
    if (maUnit > 1.0) {
        return pClip + vClip / maUnit;
    }
    return q;
}

float3 Sanitize(float3 c) {
    return (any(isnan(c)) || any(isinf(c))) ? float3(0.0, 0.0, 0.0) : max(c, float3(0.0, 0.0, 0.0));
}

// 5-tap Catmull-Rom bicubic filter (eliminates recursive bilinear history blur)
float3 SampleCatmullRom5(Texture2D<float4> tex, float2 uv, float2 texSize, float2 invTexSize) {
    float2 samplePos = uv * texSize;
    float2 texPos1 = floor(samplePos - 0.5) + 0.5;
    float2 f = samplePos - texPos1;

    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);

    float2 w12 = w1 + w2;
    float2 offset12 = w2 / max(w12, float2(1e-5, 1e-5));

    float2 texPos0 = (texPos1 - 1.0) * invTexSize;
    float2 texPos3 = (texPos1 + 2.0) * invTexSize;
    float2 texPos12 = (texPos1 + offset12) * invTexSize;

    float3 result = float3(0.0, 0.0, 0.0);
    result += Sanitize(tex.SampleLevel(LinearClamp, float2(texPos12.x, texPos0.y), 0).rgb) * (w12.x * w0.y);
    result += Sanitize(tex.SampleLevel(LinearClamp, float2(texPos0.x, texPos12.y), 0).rgb) * (w0.x * w12.y);
    result += Sanitize(tex.SampleLevel(LinearClamp, float2(texPos12.x, texPos12.y), 0).rgb) * (w12.x * w12.y);
    result += Sanitize(tex.SampleLevel(LinearClamp, float2(texPos3.x, texPos12.y), 0).rgb) * (w3.x * w12.y);
    result += Sanitize(tex.SampleLevel(LinearClamp, float2(texPos12.x, texPos3.y), 0).rgb) * (w12.x * w3.y);
    float wSum = w12.x * (w0.y + w12.y + w3.y) + (w0.x + w3.x) * w12.y;
    return Sanitize(result / max(1e-5, wSum));
}

[numthreads(8, 8, 1)]
void main(uint3 dtid : SV_DispatchThreadID) {
    uint2 outSz = uint2(DstSize);
    if (dtid.x >= outSz.x || dtid.y >= outSz.y) return;

    float2 dstUV = (float2(dtid.xy) + 0.5) * InvDstSize;
    float2 unjitteredUV = clamp(dstUV - JitterPx * InvSrcSize, InvSrcSize * 0.5, 1.0 - InvSrcSize * 0.5);

    float3 cur = (SrcSize.x < DstSize.x - 1.0)
        ? SampleCatmullRom5(SrcColor, unjitteredUV, SrcSize, InvSrcSize)
        : Sanitize(SrcColor.SampleLevel(LinearClamp, unjitteredUV, 0).rgb);

    if (ResetHistory != 0) {
        DstColor[dtid.xy] = float4(cur, 1.0);
        return;
    }

    int2 srcMax = int2(max(1.0, SrcSize.x) - 1.0, max(1.0, SrcSize.y) - 1.0);
    int2 srcCenter = clamp(int2(unjitteredUV * SrcSize), int2(0, 0), srcMax);

    float3 m1 = float3(0.0, 0.0, 0.0);
    float3 m2 = float3(0.0, 0.0, 0.0);

    [unroll]
    for (int dy = -1; dy <= 1; dy++) {
        [unroll]
        for (int dx = -1; dx <= 1; dx++) {
            int2 p = clamp(srcCenter + int2(dx, dy), int2(0, 0), srcMax);
            float3 s = Sanitize(SrcColor.Load(int3(p, 0)).rgb);
            float3 y = RgbToYCoCg(TonemapKaris(s));
            m1 += y;
            m2 += y * y;
        }
    }

    float2 mv = float2(0.0, 0.0);
    if (HasMotionVectors != 0) {
        uint dw = 1, dh = 1, mw = 1, mh = 1;
        DepthTex.GetDimensions(dw, dh);
        MotionVectors.GetDimensions(mw, mh);
        int2 depthMax = int2(max(1, (int)dw) - 1, max(1, (int)dh) - 1);
        int2 depthCenter = clamp(int2(dstUV * float2(dw, dh)), int2(0, 0), depthMax);
        int2 bestPos = depthCenter;
        float bestDepth = -1.0;

        [unroll]
        for (int ddy = -1; ddy <= 1; ddy++) {
            [unroll]
            for (int ddx = -1; ddx <= 1; ddx++) {
                int2 dp = clamp(depthCenter + int2(ddx, ddy), int2(0, 0), depthMax);
                float d = DepthTex.Load(int3(dp, 0)).r;
                if (d > bestDepth) {
                    bestDepth = d;
                    bestPos = dp;
                }
            }
        }

        float2 bestUV = (float2(bestPos) + 0.5) / float2(max(1u, dw), max(1u, dh));
        int2 mvMax = int2(max(1, (int)mw) - 1, max(1, (int)mh) - 1);
        int2 mvPos = clamp(int2(bestUV * float2(mw, mh)), int2(0, 0), mvMax);
        mv = MotionVectors.Load(int3(mvPos, 0)).rg;
        if (any(isnan(mv)) || any(isinf(mv))) mv = float2(0.0, 0.0);
    }

    float3 mu = m1 / 9.0;
    float3 sigma = sqrt(max(float3(0.0, 0.0, 0.0), m2 / 9.0 - mu * mu));
    float motionLen = length(mv * DstSize);
    float gamma = lerp(1.15, 0.85, saturate(motionLen * 0.15));
    float3 aabbMin = mu - gamma * sigma;
    float3 aabbMax = mu + gamma * sigma;

    float2 prevUV = dstUV - mv;
    if (prevUV.x < 0.0 || prevUV.x > 1.0 || prevUV.y < 0.0 || prevUV.y > 1.0) {
        DstColor[dtid.xy] = float4(cur, 1.0);
        return;
    }

    float3 hist = SampleCatmullRom5(HistoryColor, prevUV, DstSize, InvDstSize);
    float3 histTm = TonemapKaris(hist);
    float3 curTm = TonemapKaris(cur);
    float3 histClipped = YCoCgToRgb(ClipAABB(aabbMin, aabbMax, RgbToYCoCg(histTm)));

    float alpha = saturate(lerp(0.07, 0.35, saturate(motionLen * 0.08)));
    float3 result = Sanitize(UntonemapKaris(lerp(histClipped, curTm, alpha)));
    DstColor[dtid.xy] = float4(result, 1.0);
}
