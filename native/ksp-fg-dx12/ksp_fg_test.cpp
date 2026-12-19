#define WIN32_LEAN_AND_MEAN
#include <d3d11.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include <windows.h>

#include "ksp_fg_dx12.h"

static LRESULT CALLBACK TestWndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    if (msg == WM_DESTROY) {
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

static void SetPerspectiveMatrix(float m[16], float fovY, float aspect, float zn, float zf) {
    memset(m, 0, sizeof(float) * 16);
    float f = 1.0f / tanf(fovY * 0.5f);
    m[0] = f / aspect;
    m[5] = f;
    // Reversed-Z projection
    m[10] = zn / (zn - zf);
    m[11] = 1.0f;
    m[14] = -(zf * zn) / (zn - zf);
}

static void SetIdentity(float m[16]) {
    memset(m, 0, sizeof(float) * 16);
    m[0] = m[5] = m[10] = m[15] = 1.0f;
}

int main() {
    setvbuf(stdout, nullptr, _IONBF, 0);

    WNDCLASSEXW wc = {};
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = TestWndProc;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = L"KspFgTestWnd";
    RegisterClassExW(&wc);

    const uint32_t W = 1280, H = 720;
    HWND hwnd = CreateWindowExW(
        0, wc.lpszClassName, L"KSP FG DX12 Test",
        WS_OVERLAPPEDWINDOW, 100, 100, W, H,
        nullptr, nullptr, wc.hInstance, nullptr);
    if (!hwnd) {
        printf("CreateWindowExW failed\n");
        return 1;
    }
    ShowWindow(hwnd, SW_SHOW);
    SetForegroundWindow(hwnd);
    SetFocus(hwnd);

    ID3D11Device* dev = nullptr;
    ID3D11DeviceContext* ctx = nullptr;
    D3D_FEATURE_LEVEL fl = D3D_FEATURE_LEVEL_11_0;
    HRESULT hr = D3D11CreateDevice(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0,
        &fl, 1, D3D11_SDK_VERSION, &dev, nullptr, &ctx);
    if (FAILED(hr) || !dev || !ctx) {
        printf("D3D11CreateDevice failed: 0x%08X\n", (unsigned)hr);
        return 2;
    }

    int32_t rc = ksp_fg_init(hwnd, W, H, DXGI_FORMAT_R8G8B8A8_UNORM, dev);
    KspFgStatus st = {};
    ksp_fg_get_status(&st);
    printf("Init rc=%d dx12=%u sl=%u dlssgSup=%u err=0x%08X\n",
        rc, st.dx12Ready, st.slReady, st.dlssgSupported, (unsigned)st.lastError);
    if (rc != 0 || !st.dx12Ready || !st.slReady) {
        ksp_fg_shutdown();
        ctx->Release();
        dev->Release();
        DestroyWindow(hwnd);
        return 3;
    }
    if (!st.dlssgSupported) {
        printf("ERROR: DLSS-G not supported (check HAGS / driver / RTX 40+ GPU)\n");
        ksp_fg_shutdown();
        ctx->Release();
        dev->Release();
        DestroyWindow(hwnd);
        return 4;
    }

    void *pBb = nullptr, *pHud = nullptr, *pDepth = nullptr, *pMv = nullptr;
    ksp_fg_get_shared_d3d11_textures(&pBb, &pHud, &pDepth, &pMv);
    if (!pBb || !pHud || !pDepth || !pMv) {
        printf("Shared textures null\n");
        ksp_fg_shutdown();
        return 5;
    }

    ID3D11RenderTargetView* rtvBb = nullptr;
    ID3D11RenderTargetView* rtvHud = nullptr;
    ID3D11RenderTargetView* rtvDepth = nullptr;
    ID3D11RenderTargetView* rtvMv = nullptr;
    dev->CreateRenderTargetView(reinterpret_cast<ID3D11Resource*>(pBb), nullptr, &rtvBb);
    dev->CreateRenderTargetView(reinterpret_cast<ID3D11Resource*>(pHud), nullptr, &rtvHud);
    dev->CreateRenderTargetView(reinterpret_cast<ID3D11Resource*>(pDepth), nullptr, &rtvDepth);
    dev->CreateRenderTargetView(reinterpret_cast<ID3D11Resource*>(pMv), nullptr, &rtvMv);

    int32_t presetRc = ksp_fg_set_dlssg_preset(2); // Preset B
    printf("NVAPI DRS DLSS-G Preset B rc=%d\n", presetRc);
    if (presetRc != 0) {
        printf("ERROR: ksp_fg_set_dlssg_preset(2) failed: %d\n", presetRc);
        ksp_fg_shutdown();
        return 7;
    }

    ksp_fg_set_enabled(1, 2);

    KspFgFrameConstants fc = {};
    SetPerspectiveMatrix(fc.viewToClip, 1.0472f, (float)W / (float)H, 0.1f, 10000.0f);
    SetIdentity(fc.clipToView);
    SetIdentity(fc.clipToPrevClip);
    SetIdentity(fc.prevClipToClip);
    fc.mvScaleX = 1.0f;
    fc.mvScaleY = 1.0f;
    fc.cameraNear = 0.1f;
    fc.cameraFar = 10000.0f;
    fc.cameraFovRad = 1.0472f;
    fc.cameraAspect = (float)W / (float)H;
    fc.depthInverted = 1;

    for (int f = 0; f < 30; f++) {
        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }

        const float cBb[4] = { (f % 30) / 30.0f, 0.25f, 0.6f, 1.0f };
        const float cDepth[4] = { 0.5f, 0.5f, 0.5f, 1.0f };
        const float cMv[4] = { 0.0f, 0.0f, 0.0f, 0.0f };
        ctx->ClearRenderTargetView(rtvBb, cBb);
        ctx->ClearRenderTargetView(rtvHud, cBb);
        ctx->ClearRenderTargetView(rtvDepth, cDepth);
        ctx->ClearRenderTargetView(rtvMv, cMv);

        fc.reset = (f == 0) ? 1u : 0u;
        int32_t prc = ksp_fg_present(ctx, 0, 0, &fc, 1);
        if (prc != 0) {
            printf("Present failed at frame %d: 0x%08X\n", f, (unsigned)prc);
            break;
        }
    }

    bool isFocused = (GetForegroundWindow() == hwnd);
    ksp_fg_get_status(&st);
    printf("DLSS-G 2x (focused=%d): dlssgStatus=0x%X maxGen=%u presentedFrames=%u fsr3=%u err=%d\n",
        isFocused ? 1 : 0, st.dlssgStatus, st.maxFramesToGen, st.presentedFrames, st.fsr3Available, st.lastError);

    uint32_t beforeMfg = st.presentedFrames;
    ksp_fg_set_multiplier(4);
    ksp_fg_set_enabled(3, 2); // Multi-FG x4
    for (int f = 0; f < 10; f++) {
        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        const float cBb[4] = { 0.2f, (f % 10) / 10.0f, 0.7f, 1.0f };
        ctx->ClearRenderTargetView(rtvBb, cBb);
        ctx->ClearRenderTargetView(rtvHud, cBb);
        ksp_fg_present(ctx, 0, 0, &fc, 1);
    }
    ksp_fg_get_status(&st);
    uint32_t mfgPresented = st.presentedFrames - beforeMfg;
    printf("Multi-FG x4 (10 rendered): presented=%u err=%d\n", mfgPresented, st.lastError);

    rtvBb->Release();
    rtvHud->Release();
    rtvDepth->Release();
    rtvMv->Release();
    ksp_fg_shutdown();
    ctx->Release();
    dev->Release();
    DestroyWindow(hwnd);

    if (st.dlssgStatus != 0 || st.lastError != 0 || mfgPresented < 35) {
        printf("FG verification FAILED (status=0x%X, mfgPresented=%u)\n", st.dlssgStatus, mfgPresented);
        return 6;
    }

    printf("ALL FRAME GENERATION TESTS PASSED! (DLSS-G + Multi-FG x4)\n");
    return 0;
}
