Texture2D<float4> SrcColor : register(t0);
Texture2D<float4> PrevColor : register(t1);
Texture2D<float4> SrcDepth : register(t2);
Texture2D<float4> MotionVectors : register(t3);
SamplerState LinearClamp : register(s0);

RWTexture2D<float> OutReactive : register(u0);

cbuffer ReactiveCB : register(b0) {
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
    return dot(max(c, float3(0.0, 0.0, 0.0)), float3(0.299, 0.587, 0.114));
}

[numthreads(8, 8, 1)]
void main(uint3 dtid : SV_DispatchThreadID) {
    uint2 sz = uint2(SrcSize);
    if (dtid.x >= sz.x || dtid.y >= sz.y) return;

    if (ResetHistory != 0) {
        OutReactive[dtid.xy] = 0.0;
        return;
    }

    float2 uv = (float2(dtid.xy) + 0.5) * InvSrcSize;
    float2 mv = (HasMotionVectors != 0)
        ? MotionVectors.SampleLevel(LinearClamp, uv, 0).rg
        : float2(0.0, 0.0);
    if (any(isnan(mv)) || any(isinf(mv))) mv = float2(0.0, 0.0);

    float2 rawPrevUV = uv - mv;
    if (rawPrevUV.x < 0.0 || rawPrevUV.x > 1.0 || rawPrevUV.y < 0.0 || rawPrevUV.y > 1.0) {
        OutReactive[dtid.xy] = 0.0;
        return;
    }

    float2 prevUV = clamp(rawPrevUV, InvSrcSize * 0.5, 1.0 - InvSrcSize * 0.5);
    float3 cur = SrcColor.Load(int3(dtid.xy, 0)).rgb;
    float3 prev = PrevColor.SampleLevel(LinearClamp, prevUV, 0).rgb;
    float curL = Luma(cur);
    float prevL = Luma(prev);

    // Conservative reactive mask only for un-modeled transients (exhaust/sparks), without disabling AA on white hulls/clouds
    float diff = abs(curL - prevL);
    float reactive = saturate(smoothstep(0.18, 0.55, diff) * 0.55);

    OutReactive[dtid.xy] = reactive;
}
