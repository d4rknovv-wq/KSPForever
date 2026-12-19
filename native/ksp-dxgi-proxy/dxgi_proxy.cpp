#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <d3d11.h>
#include <dxgi1_4.h>
#include <stdint.h>
#include <string.h>
#include <windows.h>

// Function pointers into ksp_fg_dx12.dll (loaded dynamically with LOAD_WITH_ALTERED_SEARCH_PATH)
typedef int32_t (*PFN_ksp_fg_init)(HWND, uint32_t, uint32_t, DXGI_FORMAT, void*);
typedef void (*PFN_ksp_fg_get_shared)(void**, void**, void**, void**);
typedef int32_t (*PFN_ksp_fg_present)(void*, uint32_t, uint32_t, const void*, uint32_t);
typedef int32_t (*PFN_ksp_fg_resize)(uint32_t, uint32_t);
typedef void (*PFN_ksp_fg_shutdown)();

static HMODULE g_realDxgi = nullptr;
static INIT_ONCE g_realDxgiOnce = INIT_ONCE_STATIC_INIT;
static INIT_ONCE g_fgDllOnce = INIT_ONCE_STATIC_INIT;
static void* volatile g_activeSwapChain = nullptr;

typedef HRESULT (WINAPI* PFN_CreateDXGIFactory)(REFIID, void**);
typedef HRESULT (WINAPI* PFN_CreateDXGIFactory1)(REFIID, void**);
typedef HRESULT (WINAPI* PFN_CreateDXGIFactory2)(UINT, REFIID, void**);
typedef HRESULT (WINAPI* PFN_DXGIGetDebugInterface1)(UINT, REFIID, void**);
typedef HRESULT (WINAPI* PFN_DXGIDeclareAdapterRemovalSupport)();

static PFN_CreateDXGIFactory g_pCreateDXGIFactory = nullptr;
static PFN_CreateDXGIFactory1 g_pCreateDXGIFactory1 = nullptr;
static PFN_CreateDXGIFactory2 g_pCreateDXGIFactory2 = nullptr;
static PFN_DXGIGetDebugInterface1 g_pDXGIGetDebugInterface1 = nullptr;
static PFN_DXGIDeclareAdapterRemovalSupport g_pDXGIDeclareAdapterRemovalSupport = nullptr;

static HMODULE g_fgDll = nullptr;
static PFN_ksp_fg_init g_fgInit = nullptr;
static PFN_ksp_fg_get_shared g_fgGetShared = nullptr;
static PFN_ksp_fg_present g_fgPresent = nullptr;
static PFN_ksp_fg_resize g_fgResize = nullptr;
static PFN_ksp_fg_shutdown g_fgShutdown = nullptr;

static BOOL CALLBACK InitRealDxgiCallback(PINIT_ONCE, PVOID, PVOID*) {
    wchar_t sysDir[MAX_PATH] = {};
    GetSystemDirectoryW(sysDir, MAX_PATH);
    wchar_t path[MAX_PATH] = {};
    wsprintfW(path, L"%s\\dxgi.dll", sysDir);
    g_realDxgi = LoadLibraryW(path);
    if (g_realDxgi) {
        g_pCreateDXGIFactory = reinterpret_cast<PFN_CreateDXGIFactory>(GetProcAddress(g_realDxgi, "CreateDXGIFactory"));
        g_pCreateDXGIFactory1 = reinterpret_cast<PFN_CreateDXGIFactory1>(GetProcAddress(g_realDxgi, "CreateDXGIFactory1"));
        g_pCreateDXGIFactory2 = reinterpret_cast<PFN_CreateDXGIFactory2>(GetProcAddress(g_realDxgi, "CreateDXGIFactory2"));
        g_pDXGIGetDebugInterface1 = reinterpret_cast<PFN_DXGIGetDebugInterface1>(GetProcAddress(g_realDxgi, "DXGIGetDebugInterface1"));
        g_pDXGIDeclareAdapterRemovalSupport = reinterpret_cast<PFN_DXGIDeclareAdapterRemovalSupport>(GetProcAddress(g_realDxgi, "DXGIDeclareAdapterRemovalSupport"));
    }
    return TRUE;
}

static bool InitRealDxgi() {
    InitOnceExecuteOnce(&g_realDxgiOnce, InitRealDxgiCallback, nullptr, nullptr);
    return g_realDxgi != nullptr;
}

static void GetExeDir(wchar_t* outDir, DWORD maxChars) {
    outDir[0] = L'\0';
    DWORD len = GetModuleFileNameW(nullptr, outDir, maxChars);
    if (len > 0 && len < maxChars) {
        for (DWORD i = len; i > 0; --i) {
            if (outDir[i - 1] == L'\\' || outDir[i - 1] == L'/') {
                outDir[i - 1] = L'\0';
                break;
            }
        }
    }
}

static BOOL CALLBACK LoadFgEngineCallback(PINIT_ONCE, PVOID, PVOID*) {
    wchar_t exeDir[MAX_PATH] = {};
    GetExeDir(exeDir, MAX_PATH);
    wchar_t cand1[MAX_PATH] = {};
    wchar_t cand2[MAX_PATH] = {};
    wsprintfW(cand1, L"%s\\KSP_x64_Data\\Plugins\\x86_64\\ksp_fg_dx12.dll", exeDir);
    wsprintfW(cand2, L"%s\\ksp_fg_dx12.dll", exeDir);

    g_fgDll = LoadLibraryExW(cand1, nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (!g_fgDll) {
        g_fgDll = LoadLibraryExW(cand2, nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    }
    if (g_fgDll) {
        g_fgInit = reinterpret_cast<PFN_ksp_fg_init>(GetProcAddress(g_fgDll, "ksp_fg_init"));
        g_fgGetShared = reinterpret_cast<PFN_ksp_fg_get_shared>(GetProcAddress(g_fgDll, "ksp_fg_get_shared_d3d11_textures"));
        g_fgPresent = reinterpret_cast<PFN_ksp_fg_present>(GetProcAddress(g_fgDll, "ksp_fg_present"));
        g_fgResize = reinterpret_cast<PFN_ksp_fg_resize>(GetProcAddress(g_fgDll, "ksp_fg_resize"));
        g_fgShutdown = reinterpret_cast<PFN_ksp_fg_shutdown>(GetProcAddress(g_fgDll, "ksp_fg_shutdown"));
    }
    return TRUE;
}

static bool LoadFgEngine() {
    InitOnceExecuteOnce(&g_fgDllOnce, LoadFgEngineCallback, nullptr, nullptr);
    return g_fgDll && g_fgInit && g_fgGetShared && g_fgPresent && g_fgResize;
}

class ProxyD3D11SwapChain final : public IDXGISwapChain1 {
public:
    ProxyD3D11SwapChain(ID3D11Device* dev, IDXGIFactory2* factory, const DXGI_SWAP_CHAIN_DESC& desc)
        : m_ref(1), m_dev(dev), m_factory(factory), m_desc(desc), m_presentCount(0), m_fullscreen(FALSE) {
        if (m_dev) m_dev->AddRef();
        if (m_factory) m_factory->AddRef();
        g_activeSwapChain = this;
    }

    ~ProxyD3D11SwapChain() {
        if (g_activeSwapChain == this) {
            if (g_fgShutdown) g_fgShutdown();
            g_activeSwapChain = nullptr;
        }
        if (m_factory) m_factory->Release();
        if (m_dev) m_dev->Release();
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppvObject) override {
        if (!ppvObject) return E_POINTER;
        if (riid == __uuidof(IUnknown) ||
            riid == __uuidof(IDXGIObject) ||
            riid == __uuidof(IDXGIDeviceSubObject) ||
            riid == __uuidof(IDXGISwapChain) ||
            riid == __uuidof(IDXGISwapChain1)) {
            *ppvObject = static_cast<IDXGISwapChain1*>(this);
            AddRef();
            return S_OK;
        }
        *ppvObject = nullptr;
        return E_NOINTERFACE;
    }

    ULONG STDMETHODCALLTYPE AddRef() override {
        return static_cast<ULONG>(InterlockedIncrement(&m_ref));
    }

    ULONG STDMETHODCALLTYPE Release() override {
        ULONG r = static_cast<ULONG>(InterlockedDecrement(&m_ref));
        if (r == 0) delete this;
        return r;
    }

    HRESULT STDMETHODCALLTYPE SetPrivateData(REFGUID, UINT, const void*) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE SetPrivateDataInterface(REFGUID, const IUnknown*) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE GetPrivateData(REFGUID, UINT*, void*) override { return DXGI_ERROR_NOT_FOUND; }
    HRESULT STDMETHODCALLTYPE GetParent(REFIID riid, void** ppParent) override {
        if (!m_factory) return E_FAIL;
        return m_factory->QueryInterface(riid, ppParent);
    }

    HRESULT STDMETHODCALLTYPE GetDevice(REFIID riid, void** ppDevice) override {
        if (!m_dev) return E_FAIL;
        return m_dev->QueryInterface(riid, ppDevice);
    }

    HRESULT STDMETHODCALLTYPE Present(UINT SyncInterval, UINT Flags) override {
        if (!m_dev || !g_fgPresent) return E_FAIL;
        ID3D11DeviceContext* ctx = nullptr;
        m_dev->GetImmediateContext(&ctx);
        if (!ctx) return E_FAIL;
        int32_t rc = g_fgPresent(ctx, SyncInterval, Flags, nullptr, 0);
        ctx->Release();
        m_presentCount++;
        return (rc == 0) ? S_OK : static_cast<HRESULT>(rc);
    }

    HRESULT STDMETHODCALLTYPE GetBuffer(UINT Buffer, REFIID riid, void** ppSurface) override {
        if (!ppSurface) return E_POINTER;
        *ppSurface = nullptr;
        if (Buffer != 0 || !g_fgGetShared) return DXGI_ERROR_INVALID_CALL;
        void* bb = nullptr;
        g_fgGetShared(&bb, nullptr, nullptr, nullptr);
        if (!bb) return E_FAIL;
        return static_cast<ID3D11Texture2D*>(bb)->QueryInterface(riid, ppSurface);
    }

    HRESULT STDMETHODCALLTYPE SetFullscreenState(BOOL Fullscreen, IDXGIOutput*) override {
        m_fullscreen = Fullscreen;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetFullscreenState(BOOL* pFullscreen, IDXGIOutput** ppTarget) override {
        if (pFullscreen) *pFullscreen = m_fullscreen;
        if (ppTarget) *ppTarget = nullptr;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetDesc(DXGI_SWAP_CHAIN_DESC* pDesc) override {
        if (!pDesc) return E_POINTER;
        *pDesc = m_desc;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE ResizeBuffers(UINT BufferCount, UINT Width, UINT Height, DXGI_FORMAT NewFormat, UINT SwapChainFlags) override {
        (void)BufferCount;
        (void)SwapChainFlags;
        if (Width == 0 || Height == 0) {
            RECT rc = {};
            if (GetClientRect(m_desc.OutputWindow, &rc)) {
                Width = static_cast<UINT>(rc.right - rc.left);
                Height = static_cast<UINT>(rc.bottom - rc.top);
            }
        }
        if (Width == 0 || Height == 0 || !g_fgResize) return E_INVALIDARG;
        int32_t rc = g_fgResize(Width, Height);
        if (rc != 0) return E_FAIL;
        m_desc.BufferDesc.Width = Width;
        m_desc.BufferDesc.Height = Height;
        if (NewFormat != DXGI_FORMAT_UNKNOWN) {
            m_desc.BufferDesc.Format = NewFormat;
        }
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE ResizeTarget(const DXGI_MODE_DESC* pNewTargetParameters) override {
        if (pNewTargetParameters) {
            m_desc.BufferDesc = *pNewTargetParameters;
        }
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetContainingOutput(IDXGIOutput** ppOutput) override {
        if (!ppOutput) return E_POINTER;
        *ppOutput = nullptr;
        if (!m_factory) return DXGI_ERROR_NOT_FOUND;
        IDXGIAdapter* ad = nullptr;
        if (SUCCEEDED(m_factory->EnumAdapters(0, &ad)) && ad) {
            HRESULT hr = ad->EnumOutputs(0, ppOutput);
            ad->Release();
            return hr;
        }
        return DXGI_ERROR_NOT_FOUND;
    }

    HRESULT STDMETHODCALLTYPE GetFrameStatistics(DXGI_FRAME_STATISTICS* pStats) override {
        if (!pStats) return E_POINTER;
        memset(pStats, 0, sizeof(*pStats));
        pStats->PresentCount = m_presentCount;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetLastPresentCount(UINT* pLastPresentCount) override {
        if (!pLastPresentCount) return E_POINTER;
        *pLastPresentCount = m_presentCount;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetDesc1(DXGI_SWAP_CHAIN_DESC1* pDesc) override {
        if (!pDesc) return E_POINTER;
        memset(pDesc, 0, sizeof(*pDesc));
        pDesc->Width = m_desc.BufferDesc.Width;
        pDesc->Height = m_desc.BufferDesc.Height;
        pDesc->Format = m_desc.BufferDesc.Format;
        pDesc->SampleDesc = m_desc.SampleDesc;
        pDesc->BufferUsage = m_desc.BufferUsage;
        pDesc->BufferCount = m_desc.BufferCount;
        pDesc->Scaling = DXGI_SCALING_STRETCH;
        pDesc->SwapEffect = m_desc.SwapEffect;
        pDesc->AlphaMode = DXGI_ALPHA_MODE_UNSPECIFIED;
        pDesc->Flags = m_desc.Flags;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetFullscreenDesc(DXGI_SWAP_CHAIN_FULLSCREEN_DESC* pDesc) override {
        if (!pDesc) return E_POINTER;
        memset(pDesc, 0, sizeof(*pDesc));
        pDesc->RefreshRate = m_desc.BufferDesc.RefreshRate;
        pDesc->Windowed = m_desc.Windowed;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetHwnd(HWND* pHwnd) override {
        if (!pHwnd) return E_POINTER;
        *pHwnd = m_desc.OutputWindow;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetCoreWindow(REFIID, void** ppUnk) override {
        if (ppUnk) *ppUnk = nullptr;
        return E_NOINTERFACE;
    }

    HRESULT STDMETHODCALLTYPE Present1(UINT SyncInterval, UINT PresentFlags, const DXGI_PRESENT_PARAMETERS*) override {
        return Present(SyncInterval, PresentFlags);
    }

    BOOL STDMETHODCALLTYPE IsTemporaryMonoSupported() override { return FALSE; }
    HRESULT STDMETHODCALLTYPE GetRestrictToOutput(IDXGIOutput** ppRestrictToOutput) override {
        if (ppRestrictToOutput) *ppRestrictToOutput = nullptr;
        return E_NOTIMPL;
    }
    HRESULT STDMETHODCALLTYPE SetBackgroundColor(const DXGI_RGBA*) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE GetBackgroundColor(DXGI_RGBA* pColor) override {
        if (pColor) memset(pColor, 0, sizeof(*pColor));
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetRotation(DXGI_MODE_ROTATION) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE GetRotation(DXGI_MODE_ROTATION* pRotation) override {
        if (pRotation) *pRotation = DXGI_MODE_ROTATION_IDENTITY;
        return S_OK;
    }

private:
    volatile LONG m_ref;
    ID3D11Device* m_dev;
    IDXGIFactory2* m_factory;
    DXGI_SWAP_CHAIN_DESC m_desc;
    UINT m_presentCount;
    BOOL m_fullscreen;
};

class ProxyDXGIFactory final : public IDXGIFactory2 {
public:
    explicit ProxyDXGIFactory(IDXGIFactory2* realFactory)
        : m_ref(1), m_real(realFactory) {
        if (m_real) m_real->AddRef();
    }

    ~ProxyDXGIFactory() {
        if (m_real) m_real->Release();
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppvObject) override {
        if (!ppvObject) return E_POINTER;
        if (riid == __uuidof(IUnknown) ||
            riid == __uuidof(IDXGIObject) ||
            riid == __uuidof(IDXGIFactory) ||
            riid == __uuidof(IDXGIFactory1) ||
            riid == __uuidof(IDXGIFactory2)) {
            *ppvObject = static_cast<IDXGIFactory2*>(this);
            AddRef();
            return S_OK;
        }
        return m_real->QueryInterface(riid, ppvObject);
    }

    ULONG STDMETHODCALLTYPE AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&m_ref)); }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG r = static_cast<ULONG>(InterlockedDecrement(&m_ref));
        if (r == 0) delete this;
        return r;
    }

    HRESULT STDMETHODCALLTYPE SetPrivateData(REFGUID n, UINT s, const void* d) override { return m_real->SetPrivateData(n, s, d); }
    HRESULT STDMETHODCALLTYPE SetPrivateDataInterface(REFGUID n, const IUnknown* u) override { return m_real->SetPrivateDataInterface(n, u); }
    HRESULT STDMETHODCALLTYPE GetPrivateData(REFGUID n, UINT* s, void* d) override { return m_real->GetPrivateData(n, s, d); }
    HRESULT STDMETHODCALLTYPE GetParent(REFIID r, void** p) override { return m_real->GetParent(r, p); }

    HRESULT STDMETHODCALLTYPE EnumAdapters(UINT a, IDXGIAdapter** p) override { return m_real->EnumAdapters(a, p); }
    HRESULT STDMETHODCALLTYPE MakeWindowAssociation(HWND h, UINT f) override { return m_real->MakeWindowAssociation(h, f); }
    HRESULT STDMETHODCALLTYPE GetWindowAssociation(HWND* h) override { return m_real->GetWindowAssociation(h); }

    HRESULT STDMETHODCALLTYPE CreateSwapChain(IUnknown* pDevice, DXGI_SWAP_CHAIN_DESC* pDesc, IDXGISwapChain** ppSwapChain) override {
        if (pDevice && pDesc && ppSwapChain && pDesc->OutputWindow &&
            pDesc->BufferDesc.Width >= 320 && pDesc->BufferDesc.Height >= 240) {
            ID3D11Device* d11 = nullptr;
            if (SUCCEEDED(pDevice->QueryInterface(__uuidof(ID3D11Device), reinterpret_cast<void**>(&d11))) && d11) {
                if (LoadFgEngine()) {
                    if (g_fgInit(pDesc->OutputWindow, pDesc->BufferDesc.Width, pDesc->BufferDesc.Height, pDesc->BufferDesc.Format, d11) == 0) {
                        *ppSwapChain = new ProxyD3D11SwapChain(d11, m_real, *pDesc);
                        d11->Release();
                        return S_OK;
                    }
                }
                d11->Release();
            }
        }
        return m_real->CreateSwapChain(pDevice, pDesc, ppSwapChain);
    }

    HRESULT STDMETHODCALLTYPE CreateSoftwareAdapter(HMODULE m, IDXGIAdapter** p) override { return m_real->CreateSoftwareAdapter(m, p); }
    HRESULT STDMETHODCALLTYPE EnumAdapters1(UINT a, IDXGIAdapter1** p) override { return m_real->EnumAdapters1(a, p); }
    BOOL STDMETHODCALLTYPE IsCurrent() override { return m_real->IsCurrent(); }
    BOOL STDMETHODCALLTYPE IsWindowedStereoEnabled() override { return m_real->IsWindowedStereoEnabled(); }

    HRESULT STDMETHODCALLTYPE CreateSwapChainForHwnd(
        IUnknown* pDevice, HWND hWnd, const DXGI_SWAP_CHAIN_DESC1* pDesc,
        const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* pFullscreenDesc, IDXGIOutput* pRestrictToOutput,
        IDXGISwapChain1** ppSwapChain) override {
        if (pDevice && hWnd && pDesc && ppSwapChain && pDesc->Width >= 320 && pDesc->Height >= 240) {
            ID3D11Device* d11 = nullptr;
            if (SUCCEEDED(pDevice->QueryInterface(__uuidof(ID3D11Device), reinterpret_cast<void**>(&d11))) && d11) {
                if (LoadFgEngine()) {
                    if (g_fgInit(hWnd, pDesc->Width, pDesc->Height, pDesc->Format, d11) == 0) {
                        DXGI_SWAP_CHAIN_DESC scd = {};
                        scd.BufferDesc.Width = pDesc->Width;
                        scd.BufferDesc.Height = pDesc->Height;
                        scd.BufferDesc.Format = pDesc->Format;
                        scd.SampleDesc = pDesc->SampleDesc;
                        scd.BufferUsage = pDesc->BufferUsage;
                        scd.BufferCount = pDesc->BufferCount;
                        scd.OutputWindow = hWnd;
                        scd.Windowed = pFullscreenDesc ? pFullscreenDesc->Windowed : TRUE;
                        scd.SwapEffect = pDesc->SwapEffect;
                        scd.Flags = pDesc->Flags;
                        *ppSwapChain = new ProxyD3D11SwapChain(d11, m_real, scd);
                        d11->Release();
                        return S_OK;
                    }
                }
                d11->Release();
            }
        }
        return m_real->CreateSwapChainForHwnd(pDevice, hWnd, pDesc, pFullscreenDesc, pRestrictToOutput, ppSwapChain);
    }

    HRESULT STDMETHODCALLTYPE CreateSwapChainForCoreWindow(IUnknown* d, IUnknown* w, const DXGI_SWAP_CHAIN_DESC1* p, IDXGIOutput* o, IDXGISwapChain1** s) override {
        return m_real->CreateSwapChainForCoreWindow(d, w, p, o, s);
    }
    HRESULT STDMETHODCALLTYPE GetSharedResourceAdapterLuid(HANDLE h, LUID* l) override { return m_real->GetSharedResourceAdapterLuid(h, l); }
    HRESULT STDMETHODCALLTYPE RegisterStereoStatusWindow(HWND h, UINT m, DWORD* c) override { return m_real->RegisterStereoStatusWindow(h, m, c); }
    HRESULT STDMETHODCALLTYPE RegisterStereoStatusEvent(HANDLE h, DWORD* c) override { return m_real->RegisterStereoStatusEvent(h, c); }
    void STDMETHODCALLTYPE UnregisterStereoStatus(DWORD c) override { m_real->UnregisterStereoStatus(c); }
    HRESULT STDMETHODCALLTYPE RegisterOcclusionStatusWindow(HWND h, UINT m, DWORD* c) override { return m_real->RegisterOcclusionStatusWindow(h, m, c); }
    HRESULT STDMETHODCALLTYPE RegisterOcclusionStatusEvent(HANDLE h, DWORD* c) override { return m_real->RegisterOcclusionStatusEvent(h, c); }
    void STDMETHODCALLTYPE UnregisterOcclusionStatus(DWORD c) override { m_real->UnregisterOcclusionStatus(c); }
    HRESULT STDMETHODCALLTYPE CreateSwapChainForComposition(IUnknown* d, const DXGI_SWAP_CHAIN_DESC1* p, IDXGIOutput* o, IDXGISwapChain1** s) override {
        return m_real->CreateSwapChainForComposition(d, p, o, s);
    }

private:
    volatile LONG m_ref;
    IDXGIFactory2* m_real;
};

static HRESULT WrapFactory(HRESULT hr, REFIID riid, void** ppFactory) {
    if (FAILED(hr) || !ppFactory || !*ppFactory) return hr;
    IUnknown* unk = static_cast<IUnknown*>(*ppFactory);
    IDXGIFactory2* f2 = nullptr;
    if (SUCCEEDED(unk->QueryInterface(__uuidof(IDXGIFactory2), reinterpret_cast<void**>(&f2))) && f2) {
        auto* proxy = new ProxyDXGIFactory(f2);
        f2->Release();
        HRESULT qhr = proxy->QueryInterface(riid, ppFactory);
        proxy->Release();
        unk->Release();
        return qhr;
    }
    return hr;
}

extern "C" HRESULT WINAPI CreateDXGIFactory(REFIID riid, void** ppFactory) {
    if (!InitRealDxgi() || !g_pCreateDXGIFactory) return E_FAIL;
    return WrapFactory(g_pCreateDXGIFactory(riid, ppFactory), riid, ppFactory);
}

extern "C" HRESULT WINAPI CreateDXGIFactory1(REFIID riid, void** ppFactory) {
    if (!InitRealDxgi() || !g_pCreateDXGIFactory1) return E_FAIL;
    return WrapFactory(g_pCreateDXGIFactory1(riid, ppFactory), riid, ppFactory);
}

extern "C" HRESULT WINAPI CreateDXGIFactory2(UINT Flags, REFIID riid, void** ppFactory) {
    if (!InitRealDxgi() || !g_pCreateDXGIFactory2) return E_FAIL;
    return WrapFactory(g_pCreateDXGIFactory2(Flags, riid, ppFactory), riid, ppFactory);
}

extern "C" HRESULT WINAPI DXGIGetDebugInterface1(UINT Flags, REFIID riid, void** pDebug) {
    if (!InitRealDxgi() || !g_pDXGIGetDebugInterface1) return E_FAIL;
    return g_pDXGIGetDebugInterface1(Flags, riid, pDebug);
}

extern "C" HRESULT WINAPI DXGIDeclareAdapterRemovalSupport() {
    if (!InitRealDxgi() || !g_pDXGIDeclareAdapterRemovalSupport) return S_OK;
    return g_pDXGIDeclareAdapterRemovalSupport();
}
