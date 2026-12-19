Texture2D<float4> SrcColor : register(t0);
Texture2D<float4> SrcDepth : register(t1);
Texture2D<float4> SrcMV : register(t2);
SamplerState LinearClamp : register(s0);

RWTexture2D<float4> OutColor : register(u0);
RWTexture2D<float> OutDepth : register(u1);
RWTexture2D<float2> OutMV : register(u2);

cbuffer PrepCB : register(b0) {
    float2 TargetSize;
    float2 FullSize;
    float2 InvTargetSize;
    float2 InvFullSize;
    float2 JitterPx;
    float BlendAlpha;
    uint ResetHistory;
    uint HasMotionVectors;
    float Sharpness;
    float2 Pad;
};

[numthreads(8, 8, 1)]
void main(uint3 dtid : SV_DispatchThreadID) {
    uint2 outSz = uint2(TargetSize);
    if (dtid.x >= outSz.x || dtid.y >= outSz.y) return;

    float2 uv = (float2(dtid.xy) + 0.5) * InvTargetSize;

    uint cw = 1, ch = 1, dw = 1, dh = 1, mw = 1, mh = 1;
    SrcColor.GetDimensions(cw, ch);
    SrcDepth.GetDimensions(dw, dh);
    SrcMV.GetDimensions(mw, mh);

    // 4-tap tent/bilinear downsample eliminates nearest-neighbor aliasing on DLSS <100% presets
    float2 off = InvFullSize * 0.5;
    float3 c0 = SrcColor.SampleLevel(LinearClamp, uv + float2(-off.x, -off.y), 0).rgb;
    float3 c1 = SrcColor.SampleLevel(LinearClamp, uv + float2(off.x, -off.y), 0).rgb;
    float3 c2 = SrcColor.SampleLevel(LinearClamp, uv + float2(-off.x, off.y), 0).rgb;
    float3 c3 = SrcColor.SampleLevel(LinearClamp, uv + float2(off.x, off.y), 0).rgb;
    float3 col = (c0 + c1 + c2 + c3) * 0.25;
    col = (any(isnan(col)) || any(isinf(col))) ? float3(0.0, 0.0, 0.0) : max(col, float3(0.0, 0.0, 0.0));
    OutColor[dtid.xy] = float4(col, 1.0);

    int2 dMax = int2(max(1, (int)dw) - 1, max(1, (int)dh) - 1);
    int2 dCenter = clamp(int2(uv * float2(dw, dh)), int2(0, 0), dMax);

    float depthOut = SrcDepth.Load(int3(dCenter, 0)).r;
    if (isnan(depthOut) || isinf(depthOut)) depthOut = 0.0;
    OutDepth[dtid.xy] = depthOut;

    // Sample MV at matching dCenter (no double dilation — DLSS performs its own 3x3 depth-based MV dilation)
    float2 centerUV = (float2(dCenter) + 0.5) / float2(max(1u, dw), max(1u, dh));
    int2 mMax = int2(max(1, (int)mw) - 1, max(1, (int)mh) - 1);
    int2 mPos = clamp(int2(centerUV * float2(mw, mh)), int2(0, 0), mMax);
    float2 mv = SrcMV.Load(int3(mPos, 0)).rg;
    if (any(isnan(mv)) || any(isinf(mv))) mv = float2(0.0, 0.0);
    OutMV[dtid.xy] = mv;
}
