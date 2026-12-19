Texture2D<float4> PrevHudLess : register(t0);
Texture2D<float4> CurrHudLess : register(t1);
Texture2D<float4> CurrBackbuffer : register(t2);
Texture2D<float4> MotionVectors : register(t3);
Texture2D<float4> DepthTex : register(t4);
Texture2D<float> PrevDepth : register(t5);
SamplerState LinearClamp : register(s0);

RWTexture2D<float4> OutFrame : register(u0);

cbuffer MfgCB : register(b0) {
    float2 Size;
    float2 InvSize;
    float T;          // interpolation factor in (0, 1): k / M
    float UiThresh;   // threshold to detect HUD/UI pixels
    uint HasMv;
    uint Pad;
};

float Luma(float3 c) {
    return dot(max(c, float3(0.0, 0.0, 0.0)), float3(0.299, 0.587, 0.114));
}

float UiDiffAt(int2 p, int2 maxP) {
    p = clamp(p, int2(0, 0), maxP);
    float3 bb = saturate(CurrBackbuffer.Load(int3(p, 0)).rgb);
    float3 hud = saturate(CurrHudLess.Load(int3(p, 0)).rgb);
    return length(bb - hud);
}

[numthreads(8, 8, 1)]
void main(uint3 dtid : SV_DispatchThreadID) {
    uint2 sz = uint2(Size);
    if (dtid.x >= sz.x || dtid.y >= sz.y) return;

    int2 maxP = int2(max(1, (int)sz.x) - 1, max(1, (int)sz.y) - 1);
    int2 c = int2(dtid.xy);
    float2 uv = (float2(dtid.xy) + 0.5) * InvSize;
    float3 bb = saturate(CurrBackbuffer.Load(int3(c, 0)).rgb);
    float3 hudCurr = saturate(CurrHudLess.Load(int3(c, 0)).rgb);

    // 5-tap cross dilated smooth UI mask eliminates Main Menu text drop-shadows & dark Alt+F11 window bleed-through
    float maxUiDiff = length(bb - hudCurr);
    maxUiDiff = max(maxUiDiff, UiDiffAt(c + int2(-1, 0), maxP));
    maxUiDiff = max(maxUiDiff, UiDiffAt(c + int2(1, 0), maxP));
    maxUiDiff = max(maxUiDiff, UiDiffAt(c + int2(0, -1), maxP));
    maxUiDiff = max(maxUiDiff, UiDiffAt(c + int2(0, 1), maxP));

    float uiLo = max(0.015, UiThresh * 0.75);
    float uiHi = max(0.055, UiThresh * 2.75);
    float uiMask = smoothstep(uiLo, uiHi, maxUiDiff);
    if (uiMask >= 0.99) {
        OutFrame[dtid.xy] = float4(bb, 1.0);
        return;
    }

    float dCenter = DepthTex.Load(int3(c, 0)).r;
    float2 mv = float2(0.0, 0.0);

    if (HasMv != 0) {
        float2 mvCenter = MotionVectors.Load(int3(c, 0)).rg;
        if (any(isnan(mvCenter)) || any(isinf(mvCenter))) mvCenter = float2(0.0, 0.0);
        mv = mvCenter;

        // Midpoint MV probe only if it stays on the same depth surface
        float2 uvProbe = clamp(uv + mvCenter * (1.0 - T), InvSize * 0.5, 1.0 - InvSize * 0.5);
        int2 pProbe = clamp(int2(uvProbe * Size), int2(0, 0), maxP);
        float dProbe = DepthTex.Load(int3(pProbe, 0)).r;
        float probeTol = max(0.0002, max(dCenter, dProbe) * 0.005);
        if (abs(dProbe - dCenter) <= probeTol) {
            float2 mvProbe = MotionVectors.SampleLevel(LinearClamp, uvProbe, 0).rg;
            if (!any(isnan(mvProbe)) && !any(isinf(mvProbe))) mv = mvProbe;
        }

        // Clamp extreme motion vectors to avoid tearing artifacts
        float mvLen = length(mv);
        if (mvLen > 0.04) {
            mv *= (0.04 / mvLen);
        }
    }

    float2 uvPrev = clamp(uv - mv * T, InvSize * 0.5, 1.0 - InvSize * 0.5);
    float2 uvCurr = clamp(uv + mv * (1.0 - T), InvSize * 0.5, 1.0 - InvSize * 0.5);

    int2 pPrev = clamp(int2(uvPrev * Size), int2(0, 0), maxP);
    int2 pCurr = clamp(int2(uvCurr * Size), int2(0, 0), maxP);
    float dPrev = PrevDepth.Load(int3(pPrev, 0)).r;
    float dCurr = DepthTex.Load(int3(pCurr, 0)).r;

    float3 cPrev = saturate(PrevHudLess.SampleLevel(LinearClamp, uvPrev, 0).rgb);
    float3 cCurr = saturate(CurrHudLess.SampleLevel(LinearClamp, uvCurr, 0).rgb);

    // 3x3 local color AABB of CurrHudLess stops bright specular squares & sky-over-ocean horizon streaks
    float3 nbMin = hudCurr;
    float3 nbMax = hudCurr;
    [unroll]
    for (int dy = -1; dy <= 1; dy++) {
        [unroll]
        for (int dx = -1; dx <= 1; dx++) {
            int2 np = clamp(c + int2(dx, dy), int2(0, 0), maxP);
            float3 nc = saturate(CurrHudLess.Load(int3(np, 0)).rgb);
            nbMin = min(nbMin, nc);
            nbMax = max(nbMax, nc);
        }
    }
    const float aabbPad = 0.04;
    nbMin = max(float3(0.0, 0.0, 0.0), nbMin - aabbPad);
    nbMax = min(float3(1.0, 1.0, 1.0), nbMax + aabbPad);
    cPrev = clamp(cPrev, nbMin, nbMax);
    cCurr = clamp(cCurr, nbMin, nbMax);

    float depthTol = max(0.0002, max(dCenter, max(dPrev, dCurr)) * 0.005);
    bool prevInvalid = abs(dPrev - dCenter) > depthTol;
    bool currInvalid = abs(dCurr - dCenter) > depthTol;

    float3 sceneOut;
    if (prevInvalid && currInvalid) {
        sceneOut = hudCurr;
    } else if (prevInvalid) {
        sceneOut = cCurr;
    } else if (currInvalid) {
        sceneOut = cPrev;
    } else if (abs(dPrev - dCurr) > depthTol) {
        sceneOut = (dCurr < dPrev) ? cCurr : cPrev;
    } else {
        float lumaDiff = abs(Luma(cPrev) - Luma(cCurr));
        float colDiff = length(cPrev - cCurr);
        float disc = max(smoothstep(0.05, 0.14, colDiff), smoothstep(0.04, 0.12, lumaDiff));
        float3 interp = lerp(cPrev, cCurr, T);
        sceneOut = lerp(interp, hudCurr, disc);
    }

    float3 finalCol = lerp(sceneOut, bb, uiMask);
    OutFrame[dtid.xy] = float4(saturate(finalCol), 1.0);
}
