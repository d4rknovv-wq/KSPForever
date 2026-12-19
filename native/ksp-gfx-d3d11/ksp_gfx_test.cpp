#include <d3d11.h>
#include <stdint.h>
#include <stdio.h>
#include <math.h>
#include <vector>

struct KspGfxStatus {
    uint32_t d3d11Ready;
    uint32_t fsr1Ready;
    uint32_t taauReady;
    uint32_t dlssAvailable;
    int32_t lastErrorCode;
    uint32_t lastDispatchUs;
    uint32_t dispatchCount;
    uint32_t reflexAvailable;
};

struct KspGfxFrameDesc {
    void* srcColorTex;
    void* dstColorTex;
    void* depthTex;
    void* motionVecTex;
    uint32_t srcWidth;
    uint32_t srcHeight;
    uint32_t dstWidth;
    uint32_t dstHeight;
    uint32_t mode;
    uint32_t flags;
    float jitterX;
    float jitterY;
    float sharpness;
    uint32_t quality;
};

extern "C" {
    uint32_t ksp_gfx_get_version();
    void ksp_gfx_get_status(KspGfxStatus* out);
    void ksp_gfx_init_standalone(void* d3d11Device, void* d3d11Context);
    void ksp_gfx_execute_frame(const KspGfxFrameDesc* desc);
    int32_t ksp_gfx_set_reflex(uint32_t mode);
    void ksp_gfx_reflex_sleep(uint64_t frameId);
}

static bool VerifyOutput(ID3D11Device* dev, ID3D11DeviceContext* ctx, ID3D11Texture2D* dst, const char* label) {
    D3D11_TEXTURE2D_DESC td = {};
    dst->GetDesc(&td);
    td.Usage = D3D11_USAGE_STAGING;
    td.BindFlags = 0;
    td.CPUAccessFlags = D3D11_CPU_ACCESS_READ;

    ID3D11Texture2D* staging = nullptr;
    if (FAILED(dev->CreateTexture2D(&td, nullptr, &staging))) return false;
    ctx->CopyResource(staging, dst);

    D3D11_MAPPED_SUBRESOURCE mapped = {};
    if (FAILED(ctx->Map(staging, 0, D3D11_MAP_READ, 0, &mapped))) {
        staging->Release();
        return false;
    }

    int nonZero = 0;
    int bad = 0;
    double lumaSum = 0.0;
    int total = (int)(td.Width * td.Height);
    for (uint32_t y = 0; y < td.Height; y++) {
        const float* row = reinterpret_cast<const float*>(reinterpret_cast<const uint8_t*>(mapped.pData) + y * mapped.RowPitch);
        for (uint32_t x = 0; x < td.Width; x++) {
            float r = row[x * 4 + 0];
            float g = row[x * 4 + 1];
            float b = row[x * 4 + 2];
            if (!isfinite(r) || !isfinite(g) || !isfinite(b)) {
                bad++;
                continue;
            }
            float l = 0.299f * r + 0.587f * g + 0.114f * b;
            if (l > 0.01f) nonZero++;
            lumaSum += l;
        }
    }

    ctx->Unmap(staging, 0);
    staging->Release();

    printf("[%s] pixels=%d nonZero=%d bad=%d avgLuma=%.4f\n", label, total, nonZero, bad, lumaSum / total);
    return bad == 0 && nonZero > total / 2;
}

int main() {
    setvbuf(stdout, nullptr, _IONBF, 0);
    ID3D11Device* dev = nullptr;
    ID3D11DeviceContext* ctx = nullptr;
    D3D_FEATURE_LEVEL fl = D3D_FEATURE_LEVEL_11_0;
    HRESULT hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, &fl, 1, D3D11_SDK_VERSION, &dev, nullptr, &ctx);
    const char* drv = "HARDWARE";
    if (FAILED(hr)) {
        hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, 0, &fl, 1, D3D11_SDK_VERSION, &dev, nullptr, &ctx);
        drv = "WARP";
    }
    if (FAILED(hr) || !dev || !ctx) {
        printf("ERROR: D3D11CreateDevice failed (0x%08X)\n", (unsigned)hr);
        return 1;
    }
    printf("Created D3D11 device (%s), plugin version=%u\n", drv, ksp_gfx_get_version());

    ksp_gfx_init_standalone(dev, ctx);
    KspGfxStatus st = {};
    ksp_gfx_get_status(&st);
    printf("Status: d3d11=%u fsr1=%u taau=%u dlss=%u reflex=%u err=%d\n", st.d3d11Ready, st.fsr1Ready, st.taauReady, st.dlssAvailable, st.reflexAvailable, st.lastErrorCode);
    if (!st.d3d11Ready || !st.fsr1Ready || !st.taauReady) return 2;

    if (st.reflexAvailable != 0) {
        int32_t r1 = ksp_gfx_set_reflex(1);
        int32_t r2 = ksp_gfx_set_reflex(2);
        int32_t r0 = ksp_gfx_set_reflex(0);
        printf("Reflex test: on=%d boost=%d off=%d\n", r1, r2, r0);
        if (r1 != 0 || r2 != 0 || r0 != 0) return 14;
    } else {
        printf("WARNING: reflexAvailable==0 on this device\n");
    }

    const uint32_t sw = 1280, sh = 720, dw = 1920, dh = 1080;
    std::vector<float> srcData(sw * sh * 4);
    for (uint32_t y = 0; y < sh; y++) {
        for (uint32_t x = 0; x < sw; x++) {
            bool checker = ((x / 16) + (y / 16)) % 2 == 0;
            size_t idx = (y * sw + x) * 4;
            srcData[idx + 0] = checker ? 0.8f : 0.15f;
            srcData[idx + 1] = (float)x / sw;
            srcData[idx + 2] = (float)y / sh;
            srcData[idx + 3] = 1.0f;
        }
    }

    D3D11_TEXTURE2D_DESC sd = {};
    sd.Width = sw; sd.Height = sh; sd.MipLevels = 1; sd.ArraySize = 1;
    sd.Format = DXGI_FORMAT_R32G32B32A32_FLOAT;
    sd.SampleDesc.Count = 1;
    sd.Usage = D3D11_USAGE_DEFAULT;
    sd.BindFlags = D3D11_BIND_SHADER_RESOURCE;
    D3D11_SUBRESOURCE_DATA init = { srcData.data(), sw * 16, 0 };
    ID3D11Texture2D* srcTex = nullptr;
    if (FAILED(dev->CreateTexture2D(&sd, &init, &srcTex))) return 3;

    D3D11_TEXTURE2D_DESC dd = sd;
    dd.Width = dw; dd.Height = dh;
    dd.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_UNORDERED_ACCESS;
    ID3D11Texture2D* dstTex = nullptr;
    if (FAILED(dev->CreateTexture2D(&dd, nullptr, &dstTex))) return 4;

    KspGfxFrameDesc fd = {};
    fd.srcColorTex = srcTex;
    fd.dstColorTex = dstTex;
    fd.srcWidth = sw; fd.srcHeight = sh;
    fd.dstWidth = dw; fd.dstHeight = dh;
    fd.sharpness = 0.4f;

    fd.mode = 1; // FSR 1
    ksp_gfx_execute_frame(&fd);
    ksp_gfx_get_status(&st);
    printf("FSR1 err=%d dispatchUs=%u\n", st.lastErrorCode, st.lastDispatchUs);
    if (st.lastErrorCode != 0 || !VerifyOutput(dev, ctx, dstTex, "FSR1")) return 5;

    fd.mode = 2; // TAAU reset
    fd.flags = 1;
    ksp_gfx_execute_frame(&fd);
    if (!VerifyOutput(dev, ctx, dstTex, "TAAU-f0")) return 6;

    fd.flags = 0; // TAAU history blend
    fd.jitterX = 0.25f;
    fd.jitterY = -0.17f;
    ksp_gfx_execute_frame(&fd);
    ksp_gfx_get_status(&st);
    printf("TAAU err=%d dispatchUs=%u\n", st.lastErrorCode, st.lastDispatchUs);
    if (st.lastErrorCode != 0 || !VerifyOutput(dev, ctx, dstTex, "TAAU-f1")) return 7;

    dstTex->Release();
    srcTex->Release();

    // Also test Unity-style DXGI_FORMAT_R16G16B16A16_TYPELESS src + dst textures!
    D3D11_TEXTURE2D_DESC tdSrc = {};
    tdSrc.Width = sw; tdSrc.Height = sh; tdSrc.MipLevels = 1; tdSrc.ArraySize = 1;
    tdSrc.Format = DXGI_FORMAT_R16G16B16A16_TYPELESS;
    tdSrc.SampleDesc.Count = 1;
    tdSrc.Usage = D3D11_USAGE_DEFAULT;
    tdSrc.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET;
    std::vector<uint16_t> halfZero(sw * sh * 4, 0x3C00); // 1.0 in IEEE 754 float16
    D3D11_SUBRESOURCE_DATA initHalf = { halfZero.data(), sw * 8, 0 };
    ID3D11Texture2D* typelessSrc = nullptr;
    if (FAILED(dev->CreateTexture2D(&tdSrc, &initHalf, &typelessSrc))) return 8;

    D3D11_TEXTURE2D_DESC tdDst = tdSrc;
    tdDst.Width = dw; tdDst.Height = dh;
    tdDst.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_UNORDERED_ACCESS;
    ID3D11Texture2D* typelessDst = nullptr;
    if (FAILED(dev->CreateTexture2D(&tdDst, nullptr, &typelessDst))) return 9;

    fd.srcColorTex = typelessSrc;
    fd.dstColorTex = typelessDst;
    fd.mode = 2;
    fd.flags = 1;
    ksp_gfx_execute_frame(&fd);
    ksp_gfx_get_status(&st);
    printf("TYPELESS TAAU err=%d dispatchUs=%u count=%u\n", st.lastErrorCode, st.lastDispatchUs, st.dispatchCount);
    if (st.lastErrorCode != 0 || st.dispatchCount < 4) return 10;

    if (st.dlssAvailable != 0) {
        D3D11_TEXTURE2D_DESC tdDepth = {};
        tdDepth.Width = dw; tdDepth.Height = dh; tdDepth.MipLevels = 1; tdDepth.ArraySize = 1;
        tdDepth.Format = DXGI_FORMAT_R32_FLOAT;
        tdDepth.SampleDesc.Count = 1;
        tdDepth.Usage = D3D11_USAGE_DEFAULT;
        tdDepth.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        std::vector<float> depthInit(dw * dh, 0.5f);
        D3D11_SUBRESOURCE_DATA initD = { depthInit.data(), dw * 4, 0 };
        ID3D11Texture2D* depthTex = nullptr;
        if (FAILED(dev->CreateTexture2D(&tdDepth, &initD, &depthTex))) return 11;

        D3D11_TEXTURE2D_DESC tdMv = tdDepth;
        tdMv.Format = DXGI_FORMAT_R16G16_FLOAT;
        std::vector<uint16_t> mvInit(dw * dh * 2, 0);
        D3D11_SUBRESOURCE_DATA initMv = { mvInit.data(), dw * 4, 0 };
        ID3D11Texture2D* mvTex = nullptr;
        if (FAILED(dev->CreateTexture2D(&tdMv, &initMv, &mvTex))) return 12;

        fd.depthTex = depthTex;
        fd.motionVecTex = mvTex;
        fd.mode = 3; // Real DLSS Quality
        fd.quality = 2;
        fd.flags = 3;
        ksp_gfx_execute_frame(&fd);
        ksp_gfx_get_status(&st);
        printf("DLSS Quality err=%d dispatchUs=%u count=%u\n", st.lastErrorCode, st.lastDispatchUs, st.dispatchCount);
        if (st.lastErrorCode != 0) return 13;

        mvTex->Release();
        depthTex->Release();
    } else {
        printf("WARNING: dlssAvailable==0 on this device\n");
    }

    typelessDst->Release();
    typelessSrc->Release();

    ctx->Release();
    dev->Release();
    printf("ALL D3D11 SHADER TESTS PASSED!\n");
    return 0;
}
