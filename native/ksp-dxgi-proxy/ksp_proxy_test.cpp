#define WIN32_LEAN_AND_MEAN
#include <d3d11.h>
#include <stdio.h>
#include <string.h>
#include <windows.h>

#include "../ksp-fg-dx12/ksp_fg_dx12.h"

static LRESULT CALLBACK ProxyWndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    if (msg == WM_DESTROY) {
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

int main() {
    setvbuf(stdout, nullptr, _IONBF, 0);

    WNDCLASSEXW wc = {};
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = ProxyWndProc;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = L"KspProxyTestWnd";
    RegisterClassExW(&wc);

    const uint32_t W = 1280, H = 720;
    HWND hwnd = CreateWindowExW(0, wc.lpszClassName, L"KSP DXGI Proxy Test", WS_OVERLAPPEDWINDOW, 100, 100, W, H, nullptr, nullptr, wc.hInstance, nullptr);
    ShowWindow(hwnd, SW_SHOW);
    SetForegroundWindow(hwnd);
    SetFocus(hwnd);

    DXGI_SWAP_CHAIN_DESC scd = {};
    scd.BufferCount = 2;
    scd.BufferDesc.Width = W;
    scd.BufferDesc.Height = H;
    scd.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
    scd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    scd.OutputWindow = hwnd;
    scd.SampleDesc.Count = 1;
    scd.Windowed = TRUE;

    IDXGIFactory1* factory = nullptr;
    HRESULT hr = CreateDXGIFactory1(__uuidof(IDXGIFactory1), reinterpret_cast<void**>(&factory));
    if (FAILED(hr) || !factory) {
        printf("CreateDXGIFactory1 failed: 0x%08X\n", (unsigned)hr);
        return 1;
    }

    ID3D11Device* dev = nullptr;
    ID3D11DeviceContext* ctx = nullptr;
    D3D_FEATURE_LEVEL fl = D3D_FEATURE_LEVEL_11_0;
    hr = D3D11CreateDevice(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, &fl, 1,
        D3D11_SDK_VERSION, &dev, nullptr, &ctx);
    if (FAILED(hr) || !dev || !ctx) {
        printf("D3D11CreateDevice failed: 0x%08X\n", (unsigned)hr);
        factory->Release();
        return 1;
    }

    IDXGISwapChain* sc = nullptr;
    hr = factory->CreateSwapChain(dev, &scd, &sc);
    factory->Release();
    if (FAILED(hr) || !sc) {
        printf("CreateSwapChain failed: 0x%08X\n", (unsigned)hr);
        ctx->Release();
        dev->Release();
        return 1;
    }

    HMODULE fgMod = GetModuleHandleW(L"ksp_fg_dx12.dll");
    if (!fgMod) {
        printf("ERROR: ksp_fg_dx12.dll was not loaded by dxgi.dll proxy!\n");
        return 2;
    }

    typedef int32_t (*PFN_set_enabled)(uint32_t, uint32_t);
    typedef void (*PFN_get_status)(KspFgStatus*);
    auto fnSetEnabled = reinterpret_cast<PFN_set_enabled>(GetProcAddress(fgMod, "ksp_fg_set_enabled"));
    auto fnGetStatus = reinterpret_cast<PFN_get_status>(GetProcAddress(fgMod, "ksp_fg_get_status"));

    KspFgStatus st = {};
    fnGetStatus(&st);
    printf("Proxy init: dx12=%u sl=%u dlssgSup=%u err=%d\n", st.dx12Ready, st.slReady, st.dlssgSupported, st.lastError);
    if (!st.dx12Ready || !st.slReady || !st.dlssgSupported) return 3;

    ID3D11Texture2D* bb = nullptr;
    hr = sc->GetBuffer(0, __uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&bb));
    if (FAILED(hr) || !bb) {
        printf("GetBuffer(0) failed: 0x%08X\n", (unsigned)hr);
        return 4;
    }

    D3D11_RENDER_TARGET_VIEW_DESC rtvd = {};
    rtvd.Format = DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
    rtvd.ViewDimension = D3D11_RTV_DIMENSION_TEXTURE2D;
    ID3D11RenderTargetView* rtv = nullptr;
    hr = dev->CreateRenderTargetView(bb, &rtvd, &rtv);
    bb->Release();
    if (FAILED(hr) || !rtv) {
        printf("CreateRenderTargetView(SRGB on TYPELESS) failed: 0x%08X\n", (unsigned)hr);
        return 5;
    }

    fnSetEnabled(1, 2);

    for (int f = 0; f < 30; f++) {
        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        const float col[4] = { 0.1f, (f % 30) / 30.0f, 0.8f, 1.0f };
        ctx->ClearRenderTargetView(rtv, col);
        sc->Present(0, 0);
    }

    rtv->Release();
    hr = sc->ResizeBuffers(2, 1600, 900, DXGI_FORMAT_R8G8B8A8_UNORM_SRGB, 0);
    if (FAILED(hr)) {
        printf("ResizeBuffers failed: 0x%08X\n", (unsigned)hr);
        return 6;
    }

    bool focused = (GetForegroundWindow() == hwnd);
    fnGetStatus(&st);
    printf("Proxy after 30 frames (focused=%d): dlssgStatus=0x%X presented=%u err=%d\n",
        focused ? 1 : 0, st.dlssgStatus, st.presentedFrames, st.lastError);

    sc->Release();
    ctx->Release();
    dev->Release();
    DestroyWindow(hwnd);

    if (st.dlssgStatus != 0 || st.lastError != 0 || (focused && st.presentedFrames <= 30)) {
        return 7;
    }

    printf("DXGI PROXY TEST PASSED!\n");
    return 0;
}
