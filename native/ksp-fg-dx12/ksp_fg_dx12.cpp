#define KSP_FG_EXPORTS
#define NOMINMAX
#include "ksp_fg_dx12.h"

#include <d3d11_4.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <stdio.h>
#include <string.h>

#include "sl.h"
#include "sl_consts.h"
#include "sl_dlss_g.h"
#include "sl_helpers.h"
#include "sl_pcl.h"
#include "sl_reflex.h"

#include "nvapi.h"
#include "NvApiDriverSettings.h"

#include "generated/fg_mfg_interp_cs.h"

static constexpr uint32_t kBackBufferCount = 3;
static constexpr uint32_t kMfgAllocCount = 6;
static constexpr const char* kProjectId = "a4d9f1b2-8c7e-4a3b-9e6d-2f1c0b8a7e5d";

static KspFgStatus g_status = {};
static uint32_t g_width = 0;
static uint32_t g_height = 0;
static DXGI_FORMAT g_bbFormat = DXGI_FORMAT_R8G8B8A8_UNORM;
static DXGI_FORMAT g_d11BbFormat = DXGI_FORMAT_R8G8B8A8_UNORM;
static uint32_t g_fgMode = 0;       // 0=Off, 1=DLSS-G, 2=FSR FG, 3=Multi-FG
static uint32_t g_fgMultiplier = 2; // 2..6
static uint32_t g_dlssgSubMode = 0; // 0=eOn, 1=eAuto, 2=eDynamic
static uint32_t g_dlssgPreset = 2;  // 1=A, 2=B, 3=C (default B)
static bool g_dynamicMfgSupported = false;
static uint32_t g_reflexMode = 2;   // 0=Off, 1=On, 2=On+Boost

static CRITICAL_SECTION g_constLock = {};
static bool g_constLockInit = false;
static KspFgFrameConstants g_pendingConsts = {};
static bool g_hasPendingConsts = false;
static uint32_t g_pendingHasHudLess = 0;

static ID3D11Device5* g_d11Dev5 = nullptr;
static IDXGIFactory4* g_factory = nullptr;
static ID3D12Device* g_d12Dev = nullptr;
static ID3D12Device* g_nativeD12Dev = nullptr;
static ID3D12CommandQueue* g_queue = nullptr;
static IDXGISwapChain3* g_swapChain = nullptr;
static ID3D12Resource* g_bbResources[kBackBufferCount] = {};
static ID3D12CommandAllocator* g_cmdAllocs[kBackBufferCount] = {};
static ID3D12CommandAllocator* g_mfgAllocs[kMfgAllocCount] = {};
static uint64_t g_mfgFenceValues[kMfgAllocCount] = {};
static uint32_t g_mfgAllocCursor = 0;
static ID3D12GraphicsCommandList* g_cmdList = nullptr;

static ID3D12Fence* g_frameFence = nullptr;
static HANDLE g_frameFenceEvent = nullptr;
static uint64_t g_frameFenceValues[kBackBufferCount] = {};
static uint64_t g_nextFrameFenceVal = 1;

// Shared DX11 <-> DX12 synchronization fence
static ID3D11Fence* g_d11SharedFence = nullptr;
static ID3D12Fence* g_d12SharedFence = nullptr;
static HANDLE g_sharedFenceHandle = nullptr;
static uint64_t g_sharedFenceVal = 0;

// Shared DX11 <-> DX12 textures
static ID3D11Texture2D* g_d11Backbuffer = nullptr;
static ID3D12Resource* g_d12Backbuffer = nullptr;
static HANDLE g_hBackbuffer = nullptr;

static ID3D11Texture2D* g_d11HudLess = nullptr;
static ID3D12Resource* g_d12HudLess = nullptr;
static HANDLE g_hHudLess = nullptr;

static ID3D11Texture2D* g_d11Depth = nullptr;
static ID3D12Resource* g_d12Depth = nullptr;
static HANDLE g_hDepth = nullptr;

static ID3D11Texture2D* g_d11Mv = nullptr;
static ID3D12Resource* g_d12Mv = nullptr;
static HANDLE g_hMv = nullptr;

// Multi-FG (x2..x6) D3D12 compute pipeline state
static ID3D12RootSignature* g_mfgRootSig = nullptr;
static ID3D12PipelineState* g_mfgPso = nullptr;
static ID3D12DescriptorHeap* g_mfgHeap = nullptr;
static UINT g_mfgDescInc = 0;
static ID3D12Resource* g_d12PrevHudLess = nullptr;
static ID3D12Resource* g_d12PrevDepth = nullptr;
static ID3D12Resource* g_d12MfgOut = nullptr;
static bool g_hasPrevHudLess = false;

static uint32_t g_frameCounter = 0;

static void SlLogCallback(sl::LogType type, const char* msg) {
    if (!msg) return;
    if (type >= sl::LogType::eWarn || strstr(msg, "shouldInterpolate") || strstr(msg, "slOnPluginStartup")) {
        printf("[SL:%d] %s", static_cast<int>(type), msg);
    }
}

template <typename T>
static void SafeRelease(T*& p) {
    if (p) {
        p->Release();
        p = nullptr;
    }
}

static void SafeCloseHandle(HANDLE& h) {
    if (h) {
        CloseHandle(h);
        h = nullptr;
    }
}

static void GetModuleDir(wchar_t* outDir, DWORD maxChars) {
    outDir[0] = L'\0';
    HMODULE hMod = nullptr;
    if (GetModuleHandleExW(
            GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
            reinterpret_cast<LPCWSTR>(&GetModuleDir),
            &hMod) && hMod) {
        DWORD len = GetModuleFileNameW(hMod, outDir, maxChars);
        if (len > 0 && len < maxChars) {
            for (DWORD i = len; i > 0; --i) {
                if (outDir[i - 1] == L'\\' || outDir[i - 1] == L'/') {
                    outDir[i - 1] = L'\0';
                    break;
                }
            }
        }
    }
    if (outDir[0] == L'\0') {
        GetCurrentDirectoryW(maxChars, outDir);
    }
}

static void ProbeFidelityFx(const wchar_t* pluginDir) {
    wchar_t path[MAX_PATH] = {};
    wsprintfW(path, L"%s\\amd_fidelityfx_loader_dx12.dll", pluginDir);
    DWORD attr = GetFileAttributesW(path);
    g_status.fsr3Available = (attr != INVALID_FILE_ATTRIBUTES) ? 1u : 0u;
}

static void WaitForGpuIdle() {
    if (!g_queue || !g_frameFence || !g_frameFenceEvent) return;
    const uint64_t val = g_nextFrameFenceVal++;
    if (SUCCEEDED(g_queue->Signal(g_frameFence, val))) {
        if (g_frameFence->GetCompletedValue() < val) {
            g_frameFence->SetEventOnCompletion(val, g_frameFenceEvent);
            WaitForSingleObject(g_frameFenceEvent, 2000);
        }
    }
}

static void ReleaseMfgResources() {
    SafeRelease(g_d12MfgOut);
    SafeRelease(g_d12PrevDepth);
    SafeRelease(g_d12PrevHudLess);
    g_hasPrevHudLess = false;
}

static void ReleaseMfgPipeline() {
    ReleaseMfgResources();
    SafeRelease(g_mfgHeap);
    SafeRelease(g_mfgPso);
    SafeRelease(g_mfgRootSig);
}

static bool InitMfgPipeline() {
    ReleaseMfgPipeline();
    ID3D12Device* dev = g_nativeD12Dev ? g_nativeD12Dev : g_d12Dev;
    if (!dev) return false;

    D3D12_DESCRIPTOR_RANGE ranges[2] = {};
    ranges[0].RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_SRV;
    ranges[0].NumDescriptors = 6;
    ranges[0].BaseShaderRegister = 0;
    ranges[0].OffsetInDescriptorsFromTableStart = 0;

    ranges[1].RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_UAV;
    ranges[1].NumDescriptors = 1;
    ranges[1].BaseShaderRegister = 0;
    ranges[1].OffsetInDescriptorsFromTableStart = 0;

    D3D12_ROOT_PARAMETER params[3] = {};
    params[0].ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS;
    params[0].Constants.ShaderRegister = 0;
    params[0].Constants.Num32BitValues = 8;
    params[0].ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL;

    params[1].ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
    params[1].DescriptorTable.NumDescriptorRanges = 1;
    params[1].DescriptorTable.pDescriptorRanges = &ranges[0];
    params[1].ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL;

    params[2].ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
    params[2].DescriptorTable.NumDescriptorRanges = 1;
    params[2].DescriptorTable.pDescriptorRanges = &ranges[1];
    params[2].ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL;

    D3D12_STATIC_SAMPLER_DESC samp = {};
    samp.Filter = D3D12_FILTER_MIN_MAG_LINEAR_MIP_POINT;
    samp.AddressU = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
    samp.AddressV = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
    samp.AddressW = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
    samp.ComparisonFunc = D3D12_COMPARISON_FUNC_NEVER;
    samp.MaxLOD = D3D12_FLOAT32_MAX;
    samp.ShaderRegister = 0;
    samp.ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL;

    D3D12_ROOT_SIGNATURE_DESC rsd = {};
    rsd.NumParameters = 3;
    rsd.pParameters = params;
    rsd.NumStaticSamplers = 1;
    rsd.pStaticSamplers = &samp;
    rsd.Flags = D3D12_ROOT_SIGNATURE_FLAG_NONE;

    ID3DBlob* sigBlob = nullptr;
    ID3DBlob* errBlob = nullptr;
    HRESULT hr = D3D12SerializeRootSignature(&rsd, D3D_ROOT_SIGNATURE_VERSION_1, &sigBlob, &errBlob);
    if (errBlob) errBlob->Release();
    if (FAILED(hr) || !sigBlob) return false;

    hr = dev->CreateRootSignature(0, sigBlob->GetBufferPointer(), sigBlob->GetBufferSize(), IID_PPV_ARGS(&g_mfgRootSig));
    sigBlob->Release();
    if (FAILED(hr) || !g_mfgRootSig) return false;

    D3D12_COMPUTE_PIPELINE_STATE_DESC psoDesc = {};
    psoDesc.pRootSignature = g_mfgRootSig;
    psoDesc.CS.pShaderBytecode = g_fg_mfg_interp_cs;
    psoDesc.CS.BytecodeLength = sizeof(g_fg_mfg_interp_cs);
    hr = dev->CreateComputePipelineState(&psoDesc, IID_PPV_ARGS(&g_mfgPso));
    if (FAILED(hr) || !g_mfgPso) return false;

    D3D12_DESCRIPTOR_HEAP_DESC hd = {};
    hd.NumDescriptors = 7;
    hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV;
    hd.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
    hr = dev->CreateDescriptorHeap(&hd, IID_PPV_ARGS(&g_mfgHeap));
    if (FAILED(hr) || !g_mfgHeap) return false;

    g_mfgDescInc = dev->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
    return true;
}

static bool CreateMfgWorkTextures(uint32_t w, uint32_t h) {
    ReleaseMfgResources();
    ID3D12Device* dev = g_nativeD12Dev ? g_nativeD12Dev : g_d12Dev;
    if (!dev || !g_mfgHeap) return false;

    D3D12_HEAP_PROPERTIES hp = {};
    hp.Type = D3D12_HEAP_TYPE_DEFAULT;

    D3D12_RESOURCE_DESC rd = {};
    rd.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
    rd.Width = w;
    rd.Height = h;
    rd.DepthOrArraySize = 1;
    rd.MipLevels = 1;
    rd.Format = DXGI_FORMAT_R16G16B16A16_FLOAT;
    rd.SampleDesc.Count = 1;
    rd.Layout = D3D12_TEXTURE_LAYOUT_UNKNOWN;
    rd.Flags = D3D12_RESOURCE_FLAG_NONE;

    if (FAILED(dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &rd, D3D12_RESOURCE_STATE_COMMON, nullptr, IID_PPV_ARGS(&g_d12PrevHudLess)))) {
        return false;
    }

    rd.Format = DXGI_FORMAT_R32_FLOAT;
    if (FAILED(dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &rd, D3D12_RESOURCE_STATE_COMMON, nullptr, IID_PPV_ARGS(&g_d12PrevDepth)))) {
        ReleaseMfgResources();
        return false;
    }

    rd.Format = g_bbFormat;
    rd.Flags = D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
    if (FAILED(dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &rd, D3D12_RESOURCE_STATE_COMMON, nullptr, IID_PPV_ARGS(&g_d12MfgOut)))) {
        ReleaseMfgResources();
        return false;
    }

    // Populate descriptors: t0=PrevHudLess, t1=CurrHudLess, t2=CurrBackbuffer, t3=MV, t4=Depth, t5=PrevDepth, u0=MfgOut
    D3D12_CPU_DESCRIPTOR_HANDLE cpu = g_mfgHeap->GetCPUDescriptorHandleForHeapStart();

    D3D12_SHADER_RESOURCE_VIEW_DESC srv = {};
    srv.Shader4ComponentMapping = D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING;
    srv.ViewDimension = D3D12_SRV_DIMENSION_TEXTURE2D;
    srv.Texture2D.MipLevels = 1;

    srv.Format = DXGI_FORMAT_R16G16B16A16_FLOAT;
    dev->CreateShaderResourceView(g_d12PrevHudLess, &srv, cpu);
    cpu.ptr += g_mfgDescInc;

    dev->CreateShaderResourceView(g_d12HudLess, &srv, cpu);
    cpu.ptr += g_mfgDescInc;

    srv.Format = g_bbFormat;
    dev->CreateShaderResourceView(g_d12Backbuffer, &srv, cpu);
    cpu.ptr += g_mfgDescInc;

    srv.Format = DXGI_FORMAT_R16G16_FLOAT;
    dev->CreateShaderResourceView(g_d12Mv, &srv, cpu);
    cpu.ptr += g_mfgDescInc;

    srv.Format = DXGI_FORMAT_R32_FLOAT;
    dev->CreateShaderResourceView(g_d12Depth, &srv, cpu);
    cpu.ptr += g_mfgDescInc;

    dev->CreateShaderResourceView(g_d12PrevDepth, &srv, cpu);
    cpu.ptr += g_mfgDescInc;

    D3D12_UNORDERED_ACCESS_VIEW_DESC uav = {};
    uav.Format = g_bbFormat;
    uav.ViewDimension = D3D12_UAV_DIMENSION_TEXTURE2D;
    dev->CreateUnorderedAccessView(g_d12MfgOut, nullptr, &uav, cpu);

    g_hasPrevHudLess = false;
    return true;
}

static void ReleaseSharedTextures() {
    ReleaseMfgResources();

    SafeRelease(g_d12Mv);
    SafeRelease(g_d11Mv);
    SafeCloseHandle(g_hMv);

    SafeRelease(g_d12Depth);
    SafeRelease(g_d11Depth);
    SafeCloseHandle(g_hDepth);

    SafeRelease(g_d12HudLess);
    SafeRelease(g_d11HudLess);
    SafeCloseHandle(g_hHudLess);

    SafeRelease(g_d12Backbuffer);
    SafeRelease(g_d11Backbuffer);
    SafeCloseHandle(g_hBackbuffer);
}

static bool CreateSharedTexPair(
    uint32_t w,
    uint32_t h,
    DXGI_FORMAT fmt,
    bool allowUav,
    ID3D11Texture2D** outD11,
    ID3D12Resource** outD12,
    HANDLE* outHandle) {
    D3D11_TEXTURE2D_DESC td = {};
    td.Width = w;
    td.Height = h;
    td.MipLevels = 1;
    td.ArraySize = 1;
    td.Format = fmt;
    td.SampleDesc.Count = 1;
    td.Usage = D3D11_USAGE_DEFAULT;
    td.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET | (allowUav ? D3D11_BIND_UNORDERED_ACCESS : 0u);
    td.MiscFlags = D3D11_RESOURCE_MISC_SHARED_NTHANDLE | D3D11_RESOURCE_MISC_SHARED;

    HRESULT hr = g_d11Dev5->CreateTexture2D(&td, nullptr, outD11);
    if (FAILED(hr) || !*outD11) {
        g_status.lastError = static_cast<int32_t>(hr);
        return false;
    }

    IDXGIResource1* dxgiRes = nullptr;
    hr = (*outD11)->QueryInterface(IID_PPV_ARGS(&dxgiRes));
    if (FAILED(hr) || !dxgiRes) {
        g_status.lastError = static_cast<int32_t>(hr);
        return false;
    }

    hr = dxgiRes->CreateSharedHandle(nullptr, GENERIC_ALL, nullptr, outHandle);
    dxgiRes->Release();
    if (FAILED(hr) || !*outHandle) {
        g_status.lastError = static_cast<int32_t>(hr);
        return false;
    }

    ID3D12Device* opener = g_nativeD12Dev ? g_nativeD12Dev : g_d12Dev;
    hr = opener->OpenSharedHandle(*outHandle, IID_PPV_ARGS(outD12));
    if (FAILED(hr) || !*outD12) {
        g_status.lastError = static_cast<int32_t>(hr);
        return false;
    }
    return true;
}

static bool CreateAllSharedTextures(uint32_t w, uint32_t h) {
    ReleaseSharedTextures();
    if (!CreateSharedTexPair(w, h, g_d11BbFormat, false, &g_d11Backbuffer, &g_d12Backbuffer, &g_hBackbuffer)) return false;
    if (!CreateSharedTexPair(w, h, DXGI_FORMAT_R16G16B16A16_FLOAT, true, &g_d11HudLess, &g_d12HudLess, &g_hHudLess)) return false;
    if (!CreateSharedTexPair(w, h, DXGI_FORMAT_R32_FLOAT, true, &g_d11Depth, &g_d12Depth, &g_hDepth)) return false;
    if (!CreateSharedTexPair(w, h, DXGI_FORMAT_R16G16_FLOAT, true, &g_d11Mv, &g_d12Mv, &g_hMv)) return false;
    if (g_mfgPso) {
        CreateMfgWorkTextures(w, h);
    }
    return true;
}

static void AcquireSwapchainBuffers() {
    for (uint32_t i = 0; i < kBackBufferCount; i++) {
        SafeRelease(g_bbResources[i]);
        g_swapChain->GetBuffer(i, IID_PPV_ARGS(&g_bbResources[i]));
    }
}

static sl::float4x4 ToSlMatrix(const float m[16]) {
    sl::float4x4 out;
    for (int r = 0; r < 4; r++) {
        out.row[r] = sl::float4(m[r * 4 + 0], m[r * 4 + 1], m[r * 4 + 2], m[r * 4 + 3]);
    }
    return out;
}

static void SetIdentityMatrix(sl::float4x4& m) {
    m.row[0] = sl::float4(1, 0, 0, 0);
    m.row[1] = sl::float4(0, 1, 0, 0);
    m.row[2] = sl::float4(0, 0, 1, 0);
    m.row[3] = sl::float4(0, 0, 0, 1);
}

static void TransitionBarrier(ID3D12Resource* res, D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after) {
    D3D12_RESOURCE_BARRIER b = {};
    b.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    b.Transition.pResource = res;
    b.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    b.Transition.StateBefore = before;
    b.Transition.StateAfter = after;
    g_cmdList->ResourceBarrier(1, &b);
}

KSP_FG_API int32_t ksp_fg_init(
    HWND hwnd,
    uint32_t width,
    uint32_t height,
    DXGI_FORMAT backbufferFmt,
    void* d3d11Device) {
    ksp_fg_shutdown();
    memset(&g_status, 0, sizeof(g_status));
    g_status.fgMultiplier = g_fgMultiplier;

    if (!hwnd || width == 0 || height == 0 || !d3d11Device) {
        g_status.lastError = -1;
        return -1;
    }

    if (!g_constLockInit) {
        InitializeCriticalSection(&g_constLock);
        g_constLockInit = true;
    }
    g_hasPendingConsts = false;
    g_pendingHasHudLess = 0;

    g_width = width;
    g_height = height;
    if (backbufferFmt == DXGI_FORMAT_UNKNOWN) {
        g_bbFormat = DXGI_FORMAT_R8G8B8A8_UNORM;
        g_d11BbFormat = DXGI_FORMAT_R8G8B8A8_UNORM;
    } else if (backbufferFmt == DXGI_FORMAT_R8G8B8A8_UNORM_SRGB) {
        g_bbFormat = DXGI_FORMAT_R8G8B8A8_UNORM;
        g_d11BbFormat = DXGI_FORMAT_R8G8B8A8_TYPELESS;
    } else {
        g_bbFormat = backbufferFmt;
        g_d11BbFormat = backbufferFmt;
    }

    IUnknown* unk11 = static_cast<IUnknown*>(d3d11Device);
    HRESULT hr = unk11->QueryInterface(IID_PPV_ARGS(&g_d11Dev5));
    if (FAILED(hr) || !g_d11Dev5) {
        g_status.lastError = static_cast<int32_t>(hr);
        return -2;
    }

    IDXGIDevice* dxgiDev11 = nullptr;
    LUID targetLuid = {};
    if (SUCCEEDED(g_d11Dev5->QueryInterface(IID_PPV_ARGS(&dxgiDev11))) && dxgiDev11) {
        IDXGIAdapter* ad = nullptr;
        if (SUCCEEDED(dxgiDev11->GetAdapter(&ad)) && ad) {
            DXGI_ADAPTER_DESC desc = {};
            if (SUCCEEDED(ad->GetDesc(&desc))) {
                targetLuid = desc.AdapterLuid;
            }
            ad->Release();
        }
        dxgiDev11->Release();
    }

    wchar_t pluginDir[MAX_PATH] = {};
    GetModuleDir(pluginDir, MAX_PATH);
    ProbeFidelityFx(pluginDir);

    const wchar_t* pluginPaths[1] = { pluginDir };
    const sl::Feature features[3] = { sl::kFeatureDLSS_G, sl::kFeatureReflex, sl::kFeaturePCL };

    sl::Preferences pref = {};
    pref.flags = sl::PreferenceFlags::eUseFrameBasedResourceTagging;
    pref.featuresToLoad = features;
    pref.numFeaturesToLoad = 3;
    pref.pathsToPlugins = pluginPaths;
    pref.numPathsToPlugins = 1;
    pref.engine = sl::EngineType::eUnity;
    pref.engineVersion = "2019.4";
    pref.projectId = kProjectId;
    pref.renderAPI = sl::RenderAPI::eD3D12;
    pref.logLevel = sl::LogLevel::eDefault;
    pref.logMessageCallback = SlLogCallback;

    sl::Result slRes = slInit(pref, sl::kSDKVersion);
    if (slRes != sl::Result::eOk) {
        g_status.lastError = static_cast<int32_t>(slRes);
        ksp_fg_shutdown();
        return -3;
    }
    g_status.slReady = 1;

    sl::AdapterInfo adapterInfo = {};
    adapterInfo.deviceLUID = reinterpret_cast<uint8_t*>(&targetLuid);
    adapterInfo.deviceLUIDSizeInBytes = sizeof(LUID);
    if (slIsFeatureSupported(sl::kFeatureDLSS_G, adapterInfo) == sl::Result::eOk) {
        g_status.dlssgSupported = 1;
    }

    hr = CreateDXGIFactory2(0, IID_PPV_ARGS(&g_factory));
    if (FAILED(hr) || !g_factory) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -4;
    }

    IDXGIAdapter1* chosenAdapter = nullptr;
    for (UINT i = 0; ; i++) {
        IDXGIAdapter1* cand = nullptr;
        if (g_factory->EnumAdapters1(i, &cand) == DXGI_ERROR_NOT_FOUND) break;
        DXGI_ADAPTER_DESC1 d = {};
        if (SUCCEEDED(cand->GetDesc1(&d))) {
            if (memcmp(&d.AdapterLuid, &targetLuid, sizeof(LUID)) == 0) {
                chosenAdapter = cand;
                break;
            }
        }
        cand->Release();
    }

    hr = D3D12CreateDevice(chosenAdapter, D3D_FEATURE_LEVEL_12_0, IID_PPV_ARGS(&g_d12Dev));
    if (chosenAdapter) chosenAdapter->Release();
    if (FAILED(hr) || !g_d12Dev) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -5;
    }

    slRes = slSetD3DDevice(g_d12Dev);
    if (slRes != sl::Result::eOk) {
        g_status.lastError = static_cast<int32_t>(slRes);
        ksp_fg_shutdown();
        return -6;
    }

    if (slGetNativeInterface(g_d12Dev, reinterpret_cast<void**>(&g_nativeD12Dev)) != sl::Result::eOk) {
        g_nativeD12Dev = nullptr;
    }

    D3D12_COMMAND_QUEUE_DESC qd = {};
    qd.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
    qd.Priority = D3D12_COMMAND_QUEUE_PRIORITY_NORMAL;
    hr = g_d12Dev->CreateCommandQueue(&qd, IID_PPV_ARGS(&g_queue));
    if (FAILED(hr) || !g_queue) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -7;
    }

    DXGI_SWAP_CHAIN_DESC1 scd = {};
    scd.Width = width;
    scd.Height = height;
    scd.Format = g_bbFormat;
    scd.SampleDesc.Count = 1;
    scd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    scd.BufferCount = kBackBufferCount;
    scd.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    scd.Flags = DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING;

    IDXGISwapChain1* sc1 = nullptr;
    hr = g_factory->CreateSwapChainForHwnd(g_queue, hwnd, &scd, nullptr, nullptr, &sc1);
    if (FAILED(hr) || !sc1) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -8;
    }
    hr = sc1->QueryInterface(IID_PPV_ARGS(&g_swapChain));
    sc1->Release();
    if (FAILED(hr) || !g_swapChain) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -9;
    }

    AcquireSwapchainBuffers();

    for (uint32_t i = 0; i < kBackBufferCount; i++) {
        hr = g_d12Dev->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&g_cmdAllocs[i]));
        if (FAILED(hr)) {
            g_status.lastError = static_cast<int32_t>(hr);
            ksp_fg_shutdown();
            return -10;
        }
    }
    for (uint32_t i = 0; i < kMfgAllocCount; i++) {
        hr = g_d12Dev->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&g_mfgAllocs[i]));
        if (FAILED(hr)) {
            g_status.lastError = static_cast<int32_t>(hr);
            ksp_fg_shutdown();
            return -10;
        }
        g_mfgFenceValues[i] = 0;
    }
    g_mfgAllocCursor = 0;

    hr = g_d12Dev->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, g_cmdAllocs[0], nullptr, IID_PPV_ARGS(&g_cmdList));
    if (FAILED(hr) || !g_cmdList) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -11;
    }
    g_cmdList->Close();

    hr = g_d12Dev->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&g_frameFence));
    if (FAILED(hr)) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -12;
    }
    g_frameFenceEvent = CreateEventW(nullptr, FALSE, FALSE, nullptr);

    hr = g_d11Dev5->CreateFence(0, D3D11_FENCE_FLAG_SHARED, IID_PPV_ARGS(&g_d11SharedFence));
    if (FAILED(hr) || !g_d11SharedFence) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -13;
    }
    hr = g_d11SharedFence->CreateSharedHandle(nullptr, GENERIC_ALL, nullptr, &g_sharedFenceHandle);
    if (FAILED(hr) || !g_sharedFenceHandle) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -14;
    }
    ID3D12Device* fenceOpener = g_nativeD12Dev ? g_nativeD12Dev : g_d12Dev;
    hr = fenceOpener->OpenSharedHandle(g_sharedFenceHandle, IID_PPV_ARGS(&g_d12SharedFence));
    if (FAILED(hr) || !g_d12SharedFence) {
        g_status.lastError = static_cast<int32_t>(hr);
        ksp_fg_shutdown();
        return -15;
    }

    InitMfgPipeline();
    if (!CreateAllSharedTextures(width, height)) {
        ksp_fg_shutdown();
        return -16;
    }

    g_status.dx12Ready = 1;
    g_status.lastError = 0;
    return 0;
}

KSP_FG_API void ksp_fg_get_shared_d3d11_textures(
    void** outBackbuffer,
    void** outHudLess,
    void** outDepth,
    void** outMv) {
    if (outBackbuffer) *outBackbuffer = g_d11Backbuffer;
    if (outHudLess) *outHudLess = g_d11HudLess;
    if (outDepth) *outDepth = g_d11Depth;
    if (outMv) *outMv = g_d11Mv;
}

KSP_FG_API int32_t ksp_fg_set_enabled(uint32_t fgMode, uint32_t reflexMode) {
    g_fgMode = (fgMode > 3u) ? 3u : fgMode;
    g_reflexMode = (reflexMode > 2u) ? 2u : reflexMode;
    if (g_fgMode == 1u && g_reflexMode == 0u) {
        g_reflexMode = 1u; // Streamline DLSS-G requires Reflex active
    }
    if (g_fgMode == 0u) {
        g_hasPrevHudLess = false;
    }
    g_status.dlssgActive = g_fgMode;
    return 0;
}

KSP_FG_API int32_t ksp_fg_set_multiplier(uint32_t multiplier) {
    if (multiplier < 2u) multiplier = 2u;
    if (multiplier > 6u) multiplier = 6u;
    g_fgMultiplier = multiplier;
    g_status.fgMultiplier = multiplier;
    return 0;
}

KSP_FG_API int32_t ksp_fg_set_dlssg_mode(uint32_t subMode) {
    g_dlssgSubMode = (subMode > 2u) ? 0u : subMode;
    return 0;
}

static void CopyNvUnicode(NvAPI_UnicodeString dst, const wchar_t* src) {
    if (!src) {
        dst[0] = 0;
        return;
    }
    size_t len = wcslen(src);
    if (len >= NVAPI_UNICODE_STRING_MAX) len = NVAPI_UNICODE_STRING_MAX - 1;
    memcpy(dst, src, len * sizeof(NvU16));
    dst[len] = 0;
}

static int32_t ApplyDlssgDrsPreset(uint32_t preset) {
    HMODULE nvapi = LoadLibraryW(L"nvapi64.dll");
    if (!nvapi) return -1;

    using FnQueryInterface = void* (*)(uint32_t);
    auto query = reinterpret_cast<FnQueryInterface>(GetProcAddress(nvapi, "nvapi_QueryInterface"));
    if (!query) {
        FreeLibrary(nvapi);
        return -2;
    }

    using FnInit = NvAPI_Status (*)();
    using FnCreateSession = NvAPI_Status (*)(NvDRSSessionHandle*);
    using FnDestroySession = NvAPI_Status (*)(NvDRSSessionHandle);
    using FnLoadSettings = NvAPI_Status (*)(NvDRSSessionHandle);
    using FnSaveSettings = NvAPI_Status (*)(NvDRSSessionHandle);
    using FnFindApp = NvAPI_Status (*)(NvDRSSessionHandle, NvAPI_UnicodeString, NvDRSProfileHandle*, NVDRS_APPLICATION_V1*);
    using FnFindProfile = NvAPI_Status (*)(NvDRSSessionHandle, NvAPI_UnicodeString, NvDRSProfileHandle*);
    using FnCreateProfile = NvAPI_Status (*)(NvDRSSessionHandle, NVDRS_PROFILE*, NvDRSProfileHandle*);
    using FnCreateApp = NvAPI_Status (*)(NvDRSSessionHandle, NvDRSProfileHandle, NVDRS_APPLICATION_V1*);
    using FnSetSetting = NvAPI_Status (*)(NvDRSSessionHandle, NvDRSProfileHandle, NVDRS_SETTING*);

    auto pInit = reinterpret_cast<FnInit>(query(0x0150e828u));
    auto pCreateSession = reinterpret_cast<FnCreateSession>(query(0x0694d52eu));
    auto pDestroySession = reinterpret_cast<FnDestroySession>(query(0xdad9cff8u));
    auto pLoadSettings = reinterpret_cast<FnLoadSettings>(query(0x375dbd6bu));
    auto pSaveSettings = reinterpret_cast<FnSaveSettings>(query(0xfcbc7e14u));
    auto pFindApp = reinterpret_cast<FnFindApp>(query(0xeee566b2u));
    auto pFindProfile = reinterpret_cast<FnFindProfile>(query(0x7e4a9a0bu));
    auto pCreateProfile = reinterpret_cast<FnCreateProfile>(query(0xcc176068u));
    auto pCreateApp = reinterpret_cast<FnCreateApp>(query(0x4347a9deu));
    auto pSetSetting = reinterpret_cast<FnSetSetting>(query(0x577dd202u));

    if (!pInit || !pCreateSession || !pDestroySession || !pLoadSettings || !pSaveSettings ||
        !pFindApp || !pFindProfile || !pCreateProfile || !pCreateApp || !pSetSetting) {
        FreeLibrary(nvapi);
        return -3;
    }

    NvAPI_Status st = pInit();
    if (st != NVAPI_OK) {
        FreeLibrary(nvapi);
        return static_cast<int32_t>(st);
    }

    NvDRSSessionHandle hSession = nullptr;
    st = pCreateSession(&hSession);
    if (st != NVAPI_OK || !hSession) {
        FreeLibrary(nvapi);
        return static_cast<int32_t>(st != NVAPI_OK ? st : -4);
    }

    st = pLoadSettings(hSession);
    if (st != NVAPI_OK) {
        pDestroySession(hSession);
        FreeLibrary(nvapi);
        return static_cast<int32_t>(st);
    }

    NvDRSProfileHandle hProfile = nullptr;
    NvAPI_UnicodeString appName = {};
    CopyNvUnicode(appName, L"KSP_x64.exe");

    NVDRS_APPLICATION_V1 app = {};
    app.version = NVDRS_APPLICATION_VER_V1;
    st = pFindApp(hSession, appName, &hProfile, &app);

    if (st != NVAPI_OK || !hProfile) {
        NvAPI_UnicodeString profName = {};
        CopyNvUnicode(profName, L"Kerbal Space Program");
        st = pFindProfile(hSession, profName, &hProfile);
        if (st != NVAPI_OK || !hProfile) {
            NVDRS_PROFILE prof = {};
            prof.version = NVDRS_PROFILE_VER;
            CopyNvUnicode(prof.profileName, L"Kerbal Space Program");
            st = pCreateProfile(hSession, &prof, &hProfile);
            if (st != NVAPI_OK || !hProfile) {
                pDestroySession(hSession);
                FreeLibrary(nvapi);
                return static_cast<int32_t>(st != NVAPI_OK ? st : -5);
            }
        }

        NVDRS_APPLICATION_V1 newApp = {};
        newApp.version = NVDRS_APPLICATION_VER_V1;
        newApp.isPredefined = 0;
        CopyNvUnicode(newApp.appName, L"KSP_x64.exe");
        CopyNvUnicode(newApp.userFriendlyName, L"Kerbal Space Program");
        NvAPI_Status addSt = pCreateApp(hSession, hProfile, &newApp);
        if (addSt != NVAPI_OK && addSt != NVAPI_EXECUTABLE_ALREADY_IN_USE) {
            pDestroySession(hSession);
            FreeLibrary(nvapi);
            return static_cast<int32_t>(addSt);
        }
    }

    NVDRS_SETTING sOverride = {};
    sOverride.version = NVDRS_SETTING_VER;
    sOverride.settingId = NGX_DLSS_FG_OVERRIDE_ID;
    sOverride.settingType = NVDRS_DWORD_TYPE;
    sOverride.u32CurrentValue = NGX_DLSS_FG_OVERRIDE_ON;
    st = pSetSetting(hSession, hProfile, &sOverride);
    if (st != NVAPI_OK) {
        pDestroySession(hSession);
        FreeLibrary(nvapi);
        return static_cast<int32_t>(st);
    }

    NVDRS_SETTING sPreset = {};
    sPreset.version = NVDRS_SETTING_VER;
    sPreset.settingId = NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID;
    sPreset.settingType = NVDRS_DWORD_TYPE;
    sPreset.u32CurrentValue = preset;
    st = pSetSetting(hSession, hProfile, &sPreset);
    if (st != NVAPI_OK) {
        pDestroySession(hSession);
        FreeLibrary(nvapi);
        return static_cast<int32_t>(st);
    }

    st = pSaveSettings(hSession);
    pDestroySession(hSession);
    FreeLibrary(nvapi);
    return static_cast<int32_t>(st);
}

KSP_FG_API int32_t ksp_fg_set_dlssg_preset(uint32_t preset) {
    if (preset < 1u || preset > 3u) preset = 2u; // Default Preset B
    g_dlssgPreset = preset;
    return ApplyDlssgDrsPreset(g_dlssgPreset);
}

KSP_FG_API void ksp_fg_submit_camera_constants(
    const KspFgFrameConstants* consts,
    uint32_t hasHudLessDepthMv) {
    if (!g_constLockInit) return;
    EnterCriticalSection(&g_constLock);
    if (consts) {
        g_pendingConsts = *consts;
        g_hasPendingConsts = true;
    }
    g_pendingHasHudLess = hasHudLessDepthMv;
    LeaveCriticalSection(&g_constLock);
}

static void PresentMfgInterpolated(float t, uint32_t hasMv) {
    if (!g_mfgPso || !g_d12PrevHudLess || !g_d12MfgOut) return;

    const UINT bbIdx = g_swapChain->GetCurrentBackBufferIndex();
    const uint32_t mfgIdx = g_mfgAllocCursor % kMfgAllocCount;
    g_mfgAllocCursor++;
    ID3D12CommandAllocator* alloc = g_mfgAllocs[mfgIdx] ? g_mfgAllocs[mfgIdx] : g_cmdAllocs[bbIdx];
    uint64_t& waitFenceVal = g_mfgAllocs[mfgIdx] ? g_mfgFenceValues[mfgIdx] : g_frameFenceValues[bbIdx];
    if (g_frameFence->GetCompletedValue() < waitFenceVal) {
        g_frameFence->SetEventOnCompletion(waitFenceVal, g_frameFenceEvent);
        WaitForSingleObject(g_frameFenceEvent, 2000);
    }

    alloc->Reset();
    g_cmdList->Reset(alloc, g_mfgPso);

    ID3D12DescriptorHeap* heaps[1] = { g_mfgHeap };
    g_cmdList->SetDescriptorHeaps(1, heaps);
    g_cmdList->SetComputeRootSignature(g_mfgRootSig);

    struct MfgConstants {
        float w, h, invW, invH, t, uiThresh;
        uint32_t hasMv, pad;
    } cb = {
        static_cast<float>(g_width),
        static_cast<float>(g_height),
        1.0f / static_cast<float>(g_width),
        1.0f / static_cast<float>(g_height),
        t,
        0.02f,
        hasMv,
        0u
    };
    g_cmdList->SetComputeRoot32BitConstants(0, 8, &cb, 0);

    D3D12_GPU_DESCRIPTOR_HANDLE gpu = g_mfgHeap->GetGPUDescriptorHandleForHeapStart();
    g_cmdList->SetComputeRootDescriptorTable(1, gpu);
    gpu.ptr += static_cast<UINT64>(g_mfgDescInc) * 6u;
    g_cmdList->SetComputeRootDescriptorTable(2, gpu);

    TransitionBarrier(g_d12MfgOut, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    g_cmdList->Dispatch((g_width + 7u) / 8u, (g_height + 7u) / 8u, 1);

    TransitionBarrier(g_d12MfgOut, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_SOURCE);
    TransitionBarrier(g_bbResources[bbIdx], D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_COPY_DEST);
    g_cmdList->CopyResource(g_bbResources[bbIdx], g_d12MfgOut);
    TransitionBarrier(g_d12MfgOut, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_COMMON);
    TransitionBarrier(g_bbResources[bbIdx], D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PRESENT);

    g_cmdList->Close();
    ID3D12CommandList* lists[1] = { g_cmdList };
    g_queue->ExecuteCommandLists(1, lists);
    g_swapChain->Present(0, DXGI_PRESENT_ALLOW_TEARING);

    const uint64_t fVal = g_nextFrameFenceVal++;
    g_queue->Signal(g_frameFence, fVal);
    waitFenceVal = fVal;
    g_status.presentedFrames++;
}

KSP_FG_API int32_t ksp_fg_present(
    void* d3d11Context,
    uint32_t syncInterval,
    uint32_t presentFlags,
    const KspFgFrameConstants* consts,
    uint32_t hasHudLessDepthMv) {
    if (!g_status.dx12Ready || !d3d11Context) return -1;

    KspFgFrameConstants localConsts = {};
    const KspFgFrameConstants* useConsts = consts;
    uint32_t useHudLess = hasHudLessDepthMv;
    if (!useConsts && g_constLockInit) {
        EnterCriticalSection(&g_constLock);
        if (g_hasPendingConsts) {
            localConsts = g_pendingConsts;
            useConsts = &localConsts;
            useHudLess = g_pendingHasHudLess;
        }
        g_pendingHasHudLess = 0;
        LeaveCriticalSection(&g_constLock);
    }

    ID3D11DeviceContext4* ctx4 = nullptr;
    IUnknown* unkCtx = static_cast<IUnknown*>(d3d11Context);
    if (FAILED(unkCtx->QueryInterface(IID_PPV_ARGS(&ctx4))) || !ctx4) {
        return -2;
    }

    g_sharedFenceVal++;
    ctx4->Signal(g_d11SharedFence, g_sharedFenceVal);
    ctx4->Flush();

    g_queue->Wait(g_d12SharedFence, g_sharedFenceVal);

    const bool useMfg = (g_fgMode == 2u || g_fgMode == 3u) && g_mfgPso != nullptr;
    const bool useSlDlssg = (g_fgMode == 1u && g_status.dlssgSupported != 0);

    // Emit interpolated intermediate frames (k = 1..M-1) with zero CPU stall on Unity's render thread
    if (useMfg && g_hasPrevHudLess && g_fgMultiplier >= 2u) {
        for (uint32_t k = 1; k < g_fgMultiplier; k++) {
            const float t = static_cast<float>(k) / static_cast<float>(g_fgMultiplier);
            PresentMfgInterpolated(t, useHudLess ? 1u : 0u);
        }
    }

    sl::FrameToken* frameToken = nullptr;
    uint32_t frameIdx = g_frameCounter++;
    slGetNewFrameToken(frameToken, &frameIdx);

    if (frameToken) {
        sl::ReflexOptions reflexOpt = {};
        if (g_reflexMode == 2u) {
            reflexOpt.mode = sl::ReflexMode::eLowLatencyWithBoost;
        } else if (g_reflexMode == 1u) {
            reflexOpt.mode = sl::ReflexMode::eLowLatency;
        } else {
            reflexOpt.mode = sl::ReflexMode::eOff;
        }
        slReflexSetOptions(reflexOpt);
        if (g_reflexMode > 0u) {
            slReflexSleep(*frameToken);
            slPCLSetMarker(sl::PCLMarker::eSimulationStart, *frameToken);
        }

        sl::Constants slConsts = {};
        if (useConsts) {
            slConsts.cameraViewToClip = ToSlMatrix(useConsts->viewToClip);
            slConsts.clipToCameraView = ToSlMatrix(useConsts->clipToView);
            slConsts.clipToPrevClip = ToSlMatrix(useConsts->clipToPrevClip);
            slConsts.prevClipToClip = ToSlMatrix(useConsts->prevClipToClip);
            slConsts.jitterOffset = sl::float2(useConsts->jitterX, useConsts->jitterY);
            slConsts.mvecScale = sl::float2(useConsts->mvScaleX, useConsts->mvScaleY);
            slConsts.cameraNear = useConsts->cameraNear > 0.0f ? useConsts->cameraNear : 0.1f;
            slConsts.cameraFar = useConsts->cameraFar > 0.0f ? useConsts->cameraFar : 100000.0f;
            slConsts.cameraFOV = useConsts->cameraFovRad > 0.0f ? useConsts->cameraFovRad : 1.0472f;
            slConsts.cameraAspectRatio = useConsts->cameraAspect > 0.0f ? useConsts->cameraAspect : (static_cast<float>(g_width) / static_cast<float>(g_height));
            slConsts.depthInverted = useConsts->depthInverted ? sl::Boolean::eTrue : sl::Boolean::eFalse;
            slConsts.reset = useConsts->reset ? sl::Boolean::eTrue : sl::Boolean::eFalse;
            slConsts.cameraPos = sl::float3(useConsts->cameraPos[0], useConsts->cameraPos[1], useConsts->cameraPos[2]);
            slConsts.cameraUp = sl::float3(useConsts->cameraUp[0], useConsts->cameraUp[1], useConsts->cameraUp[2]);
            slConsts.cameraRight = sl::float3(useConsts->cameraRight[0], useConsts->cameraRight[1], useConsts->cameraRight[2]);
            slConsts.cameraFwd = sl::float3(useConsts->cameraFwd[0], useConsts->cameraFwd[1], useConsts->cameraFwd[2]);
        } else {
            SetIdentityMatrix(slConsts.cameraViewToClip);
            SetIdentityMatrix(slConsts.clipToCameraView);
            SetIdentityMatrix(slConsts.clipToPrevClip);
            SetIdentityMatrix(slConsts.prevClipToClip);
            slConsts.jitterOffset = sl::float2(0.0f, 0.0f);
            slConsts.mvecScale = sl::float2(1.0f, 1.0f);
            slConsts.cameraNear = 0.1f;
            slConsts.cameraFar = 100000.0f;
            slConsts.cameraFOV = 1.0472f;
            slConsts.cameraAspectRatio = static_cast<float>(g_width) / static_cast<float>(g_height);
            slConsts.depthInverted = sl::Boolean::eTrue;
            slConsts.reset = sl::Boolean::eFalse;
            slConsts.cameraPos = sl::float3(0.0f, 0.0f, 0.0f);
            slConsts.cameraUp = sl::float3(0.0f, 1.0f, 0.0f);
            slConsts.cameraRight = sl::float3(1.0f, 0.0f, 0.0f);
            slConsts.cameraFwd = sl::float3(0.0f, 0.0f, 1.0f);
        }
        slConsts.cameraPinholeOffset = sl::float2(0.0f, 0.0f);
        slConsts.cameraMotionIncluded = sl::Boolean::eTrue;
        slConsts.motionVectors3D = sl::Boolean::eFalse;

        sl::ViewportHandle vp(0u);
        slSetConstants(slConsts, *frameToken, vp);

        uint32_t slGenCount = 1u;
        if (g_status.maxFramesToGen > 0u) {
            slGenCount = (g_fgMultiplier > 1u) ? (g_fgMultiplier - 1u) : 1u;
            if (slGenCount > g_status.maxFramesToGen) {
                slGenCount = g_status.maxFramesToGen;
            }
        }
        sl::DLSSGMode slMode = sl::DLSSGMode::eOff;
        if (useSlDlssg) {
            if (g_dlssgSubMode == 1u) {
                slMode = sl::DLSSGMode::eAuto;
            } else if (g_dlssgSubMode == 2u && g_dynamicMfgSupported) {
                slMode = sl::DLSSGMode::eDynamic;
            } else {
                slMode = sl::DLSSGMode::eOn;
            }
        }
        sl::DLSSGOptions fgOpt = {};
        fgOpt.mode = slMode;
        fgOpt.flags = sl::DLSSGFlags::eRetainResourcesWhenOff | sl::DLSSGFlags::eEnableFullscreenMenuDetection;
        fgOpt.enableUserInterfaceRecomposition = sl::Boolean::eTrue;
        fgOpt.numFramesToGenerate = slGenCount;
        fgOpt.numBackBuffers = kBackBufferCount;
        fgOpt.colorWidth = g_width;
        fgOpt.colorHeight = g_height;
        fgOpt.colorBufferFormat = static_cast<uint32_t>(g_bbFormat);
        fgOpt.mvecDepthWidth = g_width;
        fgOpt.mvecDepthHeight = g_height;
        fgOpt.mvecBufferFormat = static_cast<uint32_t>(DXGI_FORMAT_R16G16_FLOAT);
        fgOpt.depthBufferFormat = static_cast<uint32_t>(DXGI_FORMAT_R32_FLOAT);
        fgOpt.hudLessBufferFormat = static_cast<uint32_t>(DXGI_FORMAT_R16G16B16A16_FLOAT);
        slDLSSGSetOptions(vp, fgOpt);

        if (g_reflexMode > 0u) {
            slPCLSetMarker(sl::PCLMarker::eSimulationEnd, *frameToken);
            slPCLSetMarker(sl::PCLMarker::eRenderSubmitStart, *frameToken);
        }
    }

    const UINT bbIdx = g_swapChain->GetCurrentBackBufferIndex();
    if (g_frameFence->GetCompletedValue() < g_frameFenceValues[bbIdx]) {
        g_frameFence->SetEventOnCompletion(g_frameFenceValues[bbIdx], g_frameFenceEvent);
        WaitForSingleObject(g_frameFenceEvent, 2000);
    }

    g_cmdAllocs[bbIdx]->Reset();
    g_cmdList->Reset(g_cmdAllocs[bbIdx], nullptr);

    if (frameToken && useSlDlssg && useHudLess) {
        sl::ViewportHandle vp(0u);
        sl::Extent ext = { 0u, 0u, g_width, g_height };
        sl::Resource depthRes(sl::ResourceType::eTex2d, g_d12Depth, D3D12_RESOURCE_STATE_COMMON);
        sl::Resource mvRes(sl::ResourceType::eTex2d, g_d12Mv, D3D12_RESOURCE_STATE_COMMON);
        sl::Resource hudRes(sl::ResourceType::eTex2d, g_d12HudLess, D3D12_RESOURCE_STATE_COMMON);

        sl::ResourceTag tags[3] = {
            sl::ResourceTag(&depthRes, sl::kBufferTypeDepth, sl::ResourceLifecycle::eValidUntilPresent, &ext),
            sl::ResourceTag(&mvRes, sl::kBufferTypeMotionVectors, sl::ResourceLifecycle::eValidUntilPresent, &ext),
            sl::ResourceTag(&hudRes, sl::kBufferTypeHUDLessColor, sl::ResourceLifecycle::eValidUntilPresent, &ext),
        };
        slSetTagForFrame(*frameToken, vp, tags, 3, g_cmdList);
    }

    TransitionBarrier(g_d12Backbuffer, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_COPY_SOURCE);
    TransitionBarrier(g_bbResources[bbIdx], D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_COPY_DEST);
    g_cmdList->CopyResource(g_bbResources[bbIdx], g_d12Backbuffer);
    TransitionBarrier(g_d12Backbuffer, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_COMMON);
    TransitionBarrier(g_bbResources[bbIdx], D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PRESENT);

    // Save current HUD-less frame and depth for next Multi-FG interpolation cycle
    if (useMfg && g_d12PrevHudLess && g_d12PrevDepth) {
        TransitionBarrier(g_d12HudLess, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_COPY_SOURCE);
        TransitionBarrier(g_d12PrevHudLess, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_COPY_DEST);
        g_cmdList->CopyResource(g_d12PrevHudLess, g_d12HudLess);
        TransitionBarrier(g_d12HudLess, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_COMMON);
        TransitionBarrier(g_d12PrevHudLess, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_COMMON);

        TransitionBarrier(g_d12Depth, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_COPY_SOURCE);
        TransitionBarrier(g_d12PrevDepth, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_COPY_DEST);
        g_cmdList->CopyResource(g_d12PrevDepth, g_d12Depth);
        TransitionBarrier(g_d12Depth, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_COMMON);
        TransitionBarrier(g_d12PrevDepth, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_COMMON);
        g_hasPrevHudLess = true;
    }

    g_cmdList->Close();
    ID3D12CommandList* lists[1] = { g_cmdList };
    g_queue->ExecuteCommandLists(1, lists);

    if (frameToken && g_reflexMode > 0u) {
        slPCLSetMarker(sl::PCLMarker::eRenderSubmitEnd, *frameToken);
        slPCLSetMarker(sl::PCLMarker::ePresentStart, *frameToken);
    }

    const UINT si = (g_fgMode != 0u) ? 0u : syncInterval;
    const UINT pf = (g_fgMode != 0u && si == 0u) ? DXGI_PRESENT_ALLOW_TEARING : presentFlags;
    HRESULT hr = g_swapChain->Present(si, pf);

    if (frameToken && g_reflexMode > 0u) {
        slPCLSetMarker(sl::PCLMarker::ePresentEnd, *frameToken);
    }

    // Reverse D3D12 -> D3D11 fence sync prevents Unity from overwriting shared textures while D3D12 reads them
    g_sharedFenceVal++;
    g_queue->Signal(g_d12SharedFence, g_sharedFenceVal);
    ctx4->Wait(g_d11SharedFence, g_sharedFenceVal);
    ctx4->Release();

    const uint64_t fVal = g_nextFrameFenceVal++;
    g_queue->Signal(g_frameFence, fVal);
    g_frameFenceValues[bbIdx] = fVal;

    if (useSlDlssg) {
        sl::DLSSGState state = {};
        sl::ViewportHandle vp(0u);
        if (slDLSSGGetState(vp, state, nullptr) == sl::Result::eOk) {
            g_status.dlssgStatus = static_cast<uint32_t>(state.status);
            g_status.maxFramesToGen = state.numFramesToGenerateMax;
            g_status.presentedFrames += state.numFramesActuallyPresented;
            g_dynamicMfgSupported = (state.bIsDynamicMFGSupported == sl::Boolean::eTrue);
        }
    } else if (useMfg) {
        g_status.dlssgStatus = 0u;
        g_status.presentedFrames++;
    } else {
        g_status.presentedFrames++;
    }

    g_status.lastError = SUCCEEDED(hr) ? 0 : static_cast<int32_t>(hr);
    return g_status.lastError;
}

KSP_FG_API int32_t ksp_fg_resize(uint32_t width, uint32_t height) {
    if (!g_status.dx12Ready || width == 0 || height == 0) return -1;
    if (g_status.slReady && g_status.dlssgSupported) {
        sl::DLSSGOptions offOpt = {};
        offOpt.mode = sl::DLSSGMode::eOff;
        slDLSSGSetOptions(sl::ViewportHandle(0u), offOpt);
    }
    WaitForGpuIdle();
    for (uint32_t i = 0; i < kBackBufferCount; i++) {
        SafeRelease(g_bbResources[i]);
    }
    HRESULT hr = g_swapChain->ResizeBuffers(kBackBufferCount, width, height, g_bbFormat, DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING);
    if (FAILED(hr)) {
        g_status.lastError = static_cast<int32_t>(hr);
        return -2;
    }
    g_width = width;
    g_height = height;
    AcquireSwapchainBuffers();
    if (!CreateAllSharedTextures(width, height)) return -3;
    return 0;
}

KSP_FG_API void ksp_fg_get_status(KspFgStatus* out) {
    if (out) *out = g_status;
}

KSP_FG_API void ksp_fg_shutdown() {
    if (g_status.slReady && g_status.dlssgSupported) {
        sl::DLSSGOptions offOpt = {};
        offOpt.mode = sl::DLSSGMode::eOff;
        slDLSSGSetOptions(sl::ViewportHandle(0u), offOpt);
    }
    WaitForGpuIdle();
    ReleaseMfgPipeline();
    ReleaseSharedTextures();

    SafeRelease(g_d12SharedFence);
    SafeRelease(g_d11SharedFence);
    SafeCloseHandle(g_sharedFenceHandle);

    if (g_frameFenceEvent) {
        CloseHandle(g_frameFenceEvent);
        g_frameFenceEvent = nullptr;
    }
    SafeRelease(g_frameFence);
    SafeRelease(g_cmdList);
    for (uint32_t i = 0; i < kMfgAllocCount; i++) {
        SafeRelease(g_mfgAllocs[i]);
        g_mfgFenceValues[i] = 0;
    }
    for (uint32_t i = 0; i < kBackBufferCount; i++) {
        SafeRelease(g_cmdAllocs[i]);
        SafeRelease(g_bbResources[i]);
    }
    SafeRelease(g_swapChain);
    SafeRelease(g_queue);
    SafeRelease(g_nativeD12Dev);
    SafeRelease(g_d12Dev);
    SafeRelease(g_factory);
    SafeRelease(g_d11Dev5);

    if (g_status.slReady) {
        slShutdown();
        g_status.slReady = 0;
    }
    g_status.dx12Ready = 0;
}
