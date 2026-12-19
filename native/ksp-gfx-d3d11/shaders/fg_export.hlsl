Texture2D<float4> SrcHudLess : register(t0);
Texture2D<float4> SrcDepth : register(t1);
Texture2D<float4> SrcMV : register(t2);

RWTexture2D<float4> OutHudLess : register(u0);
RWTexture2D<float> OutDepth : register(u1);
RWTexture2D<float2> OutMV : register(u2);

cbuffer FgExportCB : register(b0) {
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

[numthreads(8, 8, 1)]
void main(uint3 dtid : SV_DispatchThreadID) {
    uint2 outSz = uint2(DstSize);
    if (dtid.x >= outSz.x || dtid.y >= outSz.y) return;

    float2 uv = (float2(dtid.xy) + 0.5) * InvDstSize;

    float3 col = SrcHudLess.Load(int3(dtid.xy, 0)).rgb;
    col = (any(isnan(col)) || any(isinf(col))) ? float3(0.0, 0.0, 0.0) : max(col, float3(0.0, 0.0, 0.0));
    OutHudLess[dtid.xy] = float4(col, 1.0);

    if (HasMotionVectors != 0) {
        uint dw = 1, dh = 1, mw = 1, mh = 1;
        SrcDepth.GetDimensions(dw, dh);
        SrcMV.GetDimensions(mw, mh);

        int2 dPos = clamp(int2(uv * float2(dw, dh)), int2(0, 0), int2(max(1, (int)dw) - 1, max(1, (int)dh) - 1));
        float d = SrcDepth.Load(int3(dPos, 0)).r;
        if (isnan(d) || isinf(d)) d = 0.0;
        OutDepth[dtid.xy] = d;

        int2 mPos = clamp(int2(uv * float2(mw, mh)), int2(0, 0), int2(max(1, (int)mw) - 1, max(1, (int)mh) - 1));
        float2 mv = SrcMV.Load(int3(mPos, 0)).rg;
        if (any(isnan(mv)) || any(isinf(mv))) mv = float2(0.0, 0.0);
        OutMV[dtid.xy] = mv;
    } else {
        OutDepth[dtid.xy] = 0.0;
        OutMV[dtid.xy] = float2(0.0, 0.0);
    }
}
