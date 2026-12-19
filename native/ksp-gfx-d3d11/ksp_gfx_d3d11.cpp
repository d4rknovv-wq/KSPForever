#include "unity_api.h"

#include <d3d11.h>
#include <dxgi.h>
#include <stdint.h>
#include <string.h>
#include <windows.h>

#include "nvsdk_ngx.h"
#include "nvsdk_ngx_defs.h"
#include "nvsdk_ngx_helpers.h"
#include "nvsdk_ngx_helpers_d3d.h"

#include "generated/fsr1_easu_cs.h"
#include "generated/fsr1_rcas_cs.h"
#include "generated/taau_temporal_cs.h"
#include "generated/dlss_prep_cs.h"
#include "generated/fg_export_cs.h"
#include "generated/reactive_mask_cs.h"

#pragma pack(push, 8)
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
    uint32_t mode;   // 0=Off, 1=Fsr1, 2=Taau, 3=Dlss
    uint32_t flags;  // bit0=resetHistory, bit1=hasMotionVectors
    float jitterX;
    float jitterY;
    float sharpness;
    uint32_t quality; // 0=NativeAA/DLAA, 1=UltraQ, 2=Quality, 3=Balanced, 4=Perf
};
#pragma pack(pop)

struct UpscaleCB {
    float srcSize[2];
    float dstSize[2];
    float invSrcSize[2];
    float invDstSize[2];
    float jitterPx[2];
    float blendAlpha;
    uint32_t resetHistory;
    uint32_t hasMotionVectors;
    float sharpness;
    float pad[2];
};

static const char* kProjectId = "a4d9f1b2-8c7e-4a3b-9e6d-2f1c0b8a7e5d";

static IUnityInterfaces* g_unityInterfaces = nullptr;
static IUnityGraphics* g_unityGraphics = nullptr;
static ID3D11Device* g_device = nullptr;
static ID3D11DeviceContext* g_context = nullptr;
static bool g_ownsContext = false;

static ID3D11ComputeShader* g_easuCS = nullptr;
static ID3D11ComputeShader* g_rcasCS = nullptr;
static ID3D11ComputeShader* g_taauCS = nullptr;
static ID3D11ComputeShader* g_dlssPrepCS = nullptr;
static ID3D11ComputeShader* g_fgExportCS = nullptr;
static ID3D11ComputeShader* g_reactiveCS = nullptr;
static ID3D11Buffer* g_cb = nullptr;
static ID3D11SamplerState* g_linearClamp = nullptr;

static ID3D11Texture2D* g_tempTex = nullptr;
static ID3D11ShaderResourceView* g_tempSRV = nullptr;
static ID3D11UnorderedAccessView* g_tempUAV = nullptr;

// Lightweight per-texture SRV/UAV caches to avoid Create/Release COM overhead every frame
struct SrvCacheEntry {
    ID3D11Texture2D* tex;
    uint32_t w;
    uint32_t h;
    DXGI_FORMAT fmt;
    ID3D11ShaderResourceView* srv;
};
struct UavCacheEntry {
    ID3D11Texture2D* tex;
    uint32_t w;
    uint32_t h;
    DXGI_FORMAT fmt;
    ID3D11UnorderedAccessView* uav;
};
static constexpr uint32_t kSrvCacheSize = 16;
static constexpr uint32_t kUavCacheSize = 8;
static SrvCacheEntry g_srvCache[kSrvCacheSize] = {};
static UavCacheEntry g_uavCache[kUavCacheSize] = {};
static uint32_t g_srvCacheNext = 0;
static uint32_t g_uavCacheNext = 0;

static ID3D11Texture2D* g_histTex = nullptr;
static ID3D11ShaderResourceView* g_histSRV = nullptr;

static ID3D11Texture2D* g_reactiveTex = nullptr;
static ID3D11UnorderedAccessView* g_reactiveUAV = nullptr;
static ID3D11Texture2D* g_prevSrcTex = nullptr;
static ID3D11ShaderResourceView* g_prevSrcSRV = nullptr;
static uint32_t g_reactW = 0;
static uint32_t g_reactH = 0;
static bool g_prevSrcValid = false;

static ID3D11Texture2D* g_dlssColorTex = nullptr;
static ID3D11UnorderedAccessView* g_dlssColorUAV = nullptr;
static ID3D11Texture2D* g_dlssDepthTex = nullptr;
static ID3D11UnorderedAccessView* g_dlssDepthUAV = nullptr;
static ID3D11Texture2D* g_dlssMvTex = nullptr;
static ID3D11UnorderedAccessView* g_dlssMvUAV = nullptr;
static uint32_t g_dlssInW = 0;
static uint32_t g_dlssInH = 0;

static uint32_t g_allocW = 0;
static uint32_t g_allocH = 0;
static DXGI_FORMAT g_allocFmt = DXGI_FORMAT_UNKNOWN;
static bool g_histValid = false;

// NVIDIA NGX / DLSS state
static bool g_ngxInitialized = false;
static NVSDK_NGX_Parameter* g_ngxParams = nullptr;
static NVSDK_NGX_Handle* g_dlssHandle = nullptr;
static uint32_t g_dlssSrcW = 0;
static uint32_t g_dlssSrcH = 0;
static uint32_t g_dlssDstW = 0;
static uint32_t g_dlssDstH = 0;
static uint32_t g_dlssQuality = 0xFFFFFFFFu;
static uint32_t g_dlssPreset = 0xFFFFFFFFu;
static bool g_dlssMvLowRes = false;

static KspGfxStatus g_status = {};
static LARGE_INTEGER g_qpcFreq = {};

// NVIDIA Reflex via NVAPI dynamic interface (no __try/__except)
#pragma pack(push, 8)
struct NvSetSleepModeParamsV1 {
    uint32_t version;
    uint8_t bLowLatencyMode;
    uint8_t bLowLatencyBoost;
    uint32_t minimumIntervalUs;
    uint8_t bUseMarkersToOptimize;
    uint8_t bUseMinQueueTime;
    uint8_t rsvd[30];
};

struct NvLatencyMarkerParamsV1 {
    uint32_t version;
    uint64_t frameID;
    uint32_t markerType;
    uint64_t rsvd0;
    uint8_t rsvd[56];
};
#pragma pack(pop)

typedef void* (__cdecl* PFN_NvAPI_QueryInterface)(uint32_t id);
typedef int32_t (__cdecl* PFN_NvAPI_Initialize)();
typedef int32_t (__cdecl* PFN_NvAPI_Unload)();
typedef int32_t (__cdecl* PFN_NvAPI_D3D_SetSleepMode)(IUnknown* pDev, NvSetSleepModeParamsV1* pParams);
typedef int32_t (__cdecl* PFN_NvAPI_D3D_Sleep)(IUnknown* pDev);
typedef int32_t (__cdecl* PFN_NvAPI_D3D_SetLatencyMarker)(IUnknown* pDev, NvLatencyMarkerParamsV1* pParams);

static HMODULE g_nvapiDll = nullptr;
static bool g_nvapiInitialized = false;
static PFN_NvAPI_Unload g_nvUnload = nullptr;
static PFN_NvAPI_D3D_SetSleepMode g_nvSetSleepMode = nullptr;
static PFN_NvAPI_D3D_Sleep g_nvSleep = nullptr;
static PFN_NvAPI_D3D_SetLatencyMarker g_nvSetMarker = nullptr;
static uint32_t g_reflexMode = 0;
static uint64_t g_reflexFrameId = 0;

// Optional dynamic bridge to ksp_fg_dx12.dll (loaded by dxgi.dll proxy)
#pragma pack(push, 8)
struct KspFgStatus {
    uint32_t dx12Ready;
    uint32_t slReady;
    uint32_t dlssgSupported;
    uint32_t dlssgActive;
    uint32_t dlssgStatus;
    uint32_t maxFramesToGen;
    uint32_t presentedFrames;
    int32_t lastError;
    uint32_t fsr3Available;
    uint32_t fgMultiplier;
};

struct KspFgFrameConstants {
    float viewToClip[16];
    float clipToView[16];
    float clipToPrevClip[16];
    float prevClipToClip[16];
    float jitterX;
    float jitterY;
    float mvScaleX;
    float mvScaleY;
    float cameraNear;
    float cameraFar;
    float cameraFovRad;
    float cameraAspect;
    uint32_t reset;
    uint32_t depthInverted;
    float cameraPos[3];
    float cameraUp[3];
    float cameraRight[3];
    float cameraFwd[3];
};
#pragma pack(pop)

typedef void (*PFN_fg_get_shared)(void**, void**, void**, void**);
typedef int32_t (*PFN_fg_set_enabled)(uint32_t, uint32_t);
typedef int32_t (*PFN_fg_set_mult)(uint32_t);
typedef int32_t (*PFN_fg_set_dlssg_mode)(uint32_t);
typedef int32_t (*PFN_fg_set_dlssg_preset)(uint32_t);
typedef void (*PFN_fg_submit_cam)(const KspFgFrameConstants*, uint32_t);
typedef void (*PFN_fg_get_status)(KspFgStatus*);

static HMODULE g_fgBridgeDll = nullptr;
static PFN_fg_get_shared g_fgGetShared = nullptr;
static PFN_fg_set_enabled g_fgSetEnabled = nullptr;
static PFN_fg_set_mult g_fgSetMult = nullptr;
static PFN_fg_set_dlssg_mode g_fgSetDlssgMode = nullptr;
static PFN_fg_set_dlssg_preset g_fgSetDlssgPreset = nullptr;
static PFN_fg_submit_cam g_fgSubmitCam = nullptr;
static PFN_fg_get_status g_fgGetStatus = nullptr;
static uint32_t g_fgEnabled = 0;
static uint32_t g_fgMultiplier = 2;
static KspFgFrameConstants g_fgConsts = {};
static bool g_fgHasConsts = false;

static bool ResolveFgBridge() {
    if (g_fgBridgeDll && g_fgGetShared && g_fgSetEnabled && g_fgSubmitCam && g_fgGetStatus) return true;
    HMODULE m = GetModuleHandleW(L"ksp_fg_dx12.dll");
    if (!m) return false;
    g_fgBridgeDll = m;
    g_fgGetShared = reinterpret_cast<PFN_fg_get_shared>(GetProcAddress(m, "ksp_fg_get_shared_d3d11_textures"));
    g_fgSetEnabled = reinterpret_cast<PFN_fg_set_enabled>(GetProcAddress(m, "ksp_fg_set_enabled"));
    g_fgSetMult = reinterpret_cast<PFN_fg_set_mult>(GetProcAddress(m, "ksp_fg_set_multiplier"));
    g_fgSetDlssgMode = reinterpret_cast<PFN_fg_set_dlssg_mode>(GetProcAddress(m, "ksp_fg_set_dlssg_mode"));
    g_fgSetDlssgPreset = reinterpret_cast<PFN_fg_set_dlssg_preset>(GetProcAddress(m, "ksp_fg_set_dlssg_preset"));
    g_fgSubmitCam = reinterpret_cast<PFN_fg_submit_cam>(GetProcAddress(m, "ksp_fg_submit_camera_constants"));
    g_fgGetStatus = reinterpret_cast<PFN_fg_get_status>(GetProcAddress(m, "ksp_fg_get_status"));
    return g_fgGetShared && g_fgSetEnabled && g_fgSubmitCam && g_fgGetStatus;
}

static void ApplyReflexInternal(uint32_t mode) {
    g_reflexMode = (mode > 2u) ? 2u : mode;
    if (!g_status.reflexAvailable || !g_device || !g_nvSetSleepMode) return;

    NvSetSleepModeParamsV1 p = {};
    p.version = static_cast<uint32_t>(sizeof(p)) | (1u << 16);
    p.bLowLatencyMode = (g_reflexMode > 0u) ? 1u : 0u;
    p.bLowLatencyBoost = (g_reflexMode >= 2u) ? 1u : 0u;
    p.minimumIntervalUs = 0u;
    p.bUseMarkersToOptimize = (g_reflexMode > 0u) ? 1u : 0u;
    g_nvSetSleepMode(g_device, &p);
}

static void SetReflexMarker(uint32_t markerType, uint64_t frameId) {
    if (ResolveFgBridge()) return;
    if (!g_status.reflexAvailable || g_reflexMode == 0u || !g_device || !g_nvSetMarker) return;
    NvLatencyMarkerParamsV1 m = {};
    m.version = static_cast<uint32_t>(sizeof(m)) | (1u << 16);
    m.frameID = frameId;
    m.markerType = markerType;
    g_nvSetMarker(g_device, &m);
}

static void InitReflex(ID3D11Device* dev) {
    g_status.reflexAvailable = 0;
    if (!dev) return;
    if (ResolveFgBridge()) {
        // Streamline on D3D12 owns Reflex sleep/markers when ksp_fg_dx12.dll is loaded
        g_status.reflexAvailable = 1;
        return;
    }

    if (!g_nvapiDll) {
        g_nvapiDll = LoadLibraryW(L"nvapi64.dll");
    }
    if (!g_nvapiDll) return;

    auto qi = reinterpret_cast<PFN_NvAPI_QueryInterface>(GetProcAddress(g_nvapiDll, "nvapi_QueryInterface"));
    if (!qi) return;

    auto nvInit = reinterpret_cast<PFN_NvAPI_Initialize>(qi(0x0150E828u));
    g_nvUnload = reinterpret_cast<PFN_NvAPI_Unload>(qi(0xD22BDD7Eu));
    g_nvSetSleepMode = reinterpret_cast<PFN_NvAPI_D3D_SetSleepMode>(qi(0xAC1CA9E0u));
    g_nvSleep = reinterpret_cast<PFN_NvAPI_D3D_Sleep>(qi(0x852CD1D2u));
    g_nvSetMarker = reinterpret_cast<PFN_NvAPI_D3D_SetLatencyMarker>(qi(0xD9984C05u));

    if (!nvInit || !g_nvSetSleepMode || !g_nvSleep) return;
    if (!g_nvapiInitialized) {
        if (nvInit() != 0) return;
        g_nvapiInitialized = true;
    }

    NvSetSleepModeParamsV1 p = {};
    p.version = static_cast<uint32_t>(sizeof(p)) | (1u << 16);
    p.bLowLatencyMode = (g_reflexMode > 0u) ? 1u : 0u;
    p.bLowLatencyBoost = (g_reflexMode >= 2u) ? 1u : 0u;
    p.bUseMarkersToOptimize = (g_reflexMode > 0u) ? 1u : 0u;
    if (g_nvSetSleepMode(dev, &p) == 0) {
        g_status.reflexAvailable = 1;
    }
}

static void ShutdownReflex() {
    if (g_status.reflexAvailable && g_device && g_nvSetSleepMode) {
        NvSetSleepModeParamsV1 p = {};
        p.version = static_cast<uint32_t>(sizeof(p)) | (1u << 16);
        g_nvSetSleepMode(g_device, &p);
    }
    g_status.reflexAvailable = 0;
}

static void SafeRelease(IUnknown* p) {
    if (p) p->Release();
}

static void GetPluginDirectory(wchar_t* outDir, DWORD maxChars) {
    outDir[0] = L'\0';
    HMODULE hMod = nullptr;
    if (GetModuleHandleExW(
            GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
            reinterpret_cast<LPCWSTR>(&GetPluginDirectory),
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

static void ReleaseDlssFeature() {
    if (g_dlssHandle) {
        NVSDK_NGX_D3D11_ReleaseFeature(g_dlssHandle);
        g_dlssHandle = nullptr;
    }
    g_dlssSrcW = 0;
    g_dlssSrcH = 0;
    g_dlssDstW = 0;
    g_dlssDstH = 0;
    g_dlssQuality = 0xFFFFFFFFu;
    g_dlssMvLowRes = false;
}

static void ShutdownNgx() {
    ReleaseDlssFeature();
    if (g_ngxParams) {
        NVSDK_NGX_D3D11_DestroyParameters(g_ngxParams);
        g_ngxParams = nullptr;
    }
    if (g_ngxInitialized) {
        NVSDK_NGX_D3D11_Shutdown1(g_device);
        g_ngxInitialized = false;
    }
    g_status.dlssAvailable = 0;
}

static void InitNgx(ID3D11Device* dev) {
    ShutdownNgx();
    if (!dev) return;

    wchar_t pluginDir[MAX_PATH] = {};
    GetPluginDirectory(pluginDir, MAX_PATH);
    const wchar_t* searchPaths[1] = { pluginDir };

    NVSDK_NGX_FeatureCommonInfo commonInfo = {};
    commonInfo.PathListInfo.Path = searchPaths;
    commonInfo.PathListInfo.Length = 1;

    NVSDK_NGX_Result res = NVSDK_NGX_D3D11_Init_with_ProjectID(
        kProjectId,
        NVSDK_NGX_ENGINE_TYPE_UNITY,
        "2019.4",
        pluginDir,
        dev,
        &commonInfo,
        NVSDK_NGX_Version_API);

    if (NVSDK_NGX_FAILED(res)) {
        g_status.dlssAvailable = 0;
        return;
    }
    g_ngxInitialized = true;

    res = NVSDK_NGX_D3D11_GetCapabilityParameters(&g_ngxParams);
    if (NVSDK_NGX_FAILED(res) || !g_ngxParams) {
        ShutdownNgx();
        return;
    }

    int ssAvailable = 0;
    int needsDriverUpdate = 0;
    if (NVSDK_NGX_FAILED(g_ngxParams->Get(NVSDK_NGX_Parameter_SuperSampling_Available, &ssAvailable)) || ssAvailable == 0) {
        ShutdownNgx();
        return;
    }
    if (NVSDK_NGX_SUCCEED(g_ngxParams->Get(NVSDK_NGX_Parameter_SuperSampling_NeedsUpdatedDriver, &needsDriverUpdate)) && needsDriverUpdate != 0) {
        ShutdownNgx();
        return;
    }

    g_status.dlssAvailable = 1;
}

static NVSDK_NGX_PerfQuality_Value MapPerfQuality(uint32_t q) {
    switch (q) {
        case 0: return NVSDK_NGX_PerfQuality_Value_DLAA;
        case 1: return NVSDK_NGX_PerfQuality_Value_UltraQuality;
        case 2: return NVSDK_NGX_PerfQuality_Value_MaxQuality;
        case 3: return NVSDK_NGX_PerfQuality_Value_Balanced;
        case 4: return NVSDK_NGX_PerfQuality_Value_MaxPerf;
        default: return NVSDK_NGX_PerfQuality_Value_MaxQuality;
    }
}

static bool EnsureDlssFeature(uint32_t srcW, uint32_t srcH, uint32_t dstW, uint32_t dstH, uint32_t quality, uint32_t presetChoice, bool mvLowRes) {
    if (!g_ngxInitialized || !g_ngxParams || g_status.dlssAvailable == 0) return false;
    if (g_dlssHandle &&
        g_dlssSrcW == srcW && g_dlssSrcH == srcH &&
        g_dlssDstW == dstW && g_dlssDstH == dstH &&
        g_dlssQuality == quality && g_dlssPreset == presetChoice && g_dlssMvLowRes == mvLowRes) {
        return true;
    }

    ReleaseDlssFeature();

    unsigned int ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_K;
    switch (presetChoice) {
        case 0u: ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_K; break;
        case 1u: ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_J; break;
        case 2u: ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_Default; break;
        case 3u: ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_E; break;
        case 4u: ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_F; break;
        case 5u: ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_L; break;
        case 6u: ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_M; break;
        default: ngxPreset = NVSDK_NGX_DLSS_Hint_Render_Preset_K; break;
    }
    NVSDK_NGX_Parameter_SetUI(g_ngxParams, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_DLAA, ngxPreset);
    NVSDK_NGX_Parameter_SetUI(g_ngxParams, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_UltraQuality, ngxPreset);
    NVSDK_NGX_Parameter_SetUI(g_ngxParams, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_Quality, ngxPreset);
    NVSDK_NGX_Parameter_SetUI(g_ngxParams, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_Balanced, ngxPreset);
    NVSDK_NGX_Parameter_SetUI(g_ngxParams, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_Performance, ngxPreset);
    NVSDK_NGX_Parameter_SetUI(g_ngxParams, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_UltraPerformance, ngxPreset);

    NVSDK_NGX_DLSS_Create_Params createParams = {};
    createParams.Feature.InWidth = srcW;
    createParams.Feature.InHeight = srcH;
    createParams.Feature.InTargetWidth = dstW;
    createParams.Feature.InTargetHeight = dstH;
    createParams.Feature.InPerfQualityValue = MapPerfQuality(quality);

    // KSP OnRenderImage operates on post-tonemap LDR [0..1] color; AutoExposure improves temporal stability.
    int flags = NVSDK_NGX_DLSS_Feature_Flags_DepthInverted | NVSDK_NGX_DLSS_Feature_Flags_AutoExposure;
    if (mvLowRes) {
        flags |= NVSDK_NGX_DLSS_Feature_Flags_MVLowRes;
    }
    createParams.InFeatureCreateFlags = flags;
    createParams.InEnableOutputSubrects = false;

    NVSDK_NGX_Result res = NGX_D3D11_CREATE_DLSS_EXT(g_context, &g_dlssHandle, g_ngxParams, &createParams);
    if (NVSDK_NGX_FAILED(res) && quality == 1) {
        createParams.Feature.InPerfQualityValue = NVSDK_NGX_PerfQuality_Value_MaxQuality;
        res = NGX_D3D11_CREATE_DLSS_EXT(g_context, &g_dlssHandle, g_ngxParams, &createParams);
    }
    if (NVSDK_NGX_FAILED(res) || !g_dlssHandle) {
        g_dlssHandle = nullptr;
        return false;
    }

    g_dlssSrcW = srcW;
    g_dlssSrcH = srcH;
    g_dlssDstW = dstW;
    g_dlssDstH = dstH;
    g_dlssQuality = quality;
    g_dlssPreset = presetChoice;
    g_dlssMvLowRes = mvLowRes;
    return true;
}

static void ReleaseDlssPrepTextures() {
    SafeRelease(g_dlssMvUAV); g_dlssMvUAV = nullptr;
    SafeRelease(g_dlssMvTex); g_dlssMvTex = nullptr;
    SafeRelease(g_dlssDepthUAV); g_dlssDepthUAV = nullptr;
    SafeRelease(g_dlssDepthTex); g_dlssDepthTex = nullptr;
    SafeRelease(g_dlssColorUAV); g_dlssColorUAV = nullptr;
    SafeRelease(g_dlssColorTex); g_dlssColorTex = nullptr;
    g_dlssInW = 0;
    g_dlssInH = 0;
}

static bool EnsureDlssPrepTextures(uint32_t w, uint32_t h) {
    if (g_dlssColorTex && g_dlssDepthTex && g_dlssMvTex && g_dlssInW == w && g_dlssInH == h) {
        return true;
    }
    ReleaseDlssPrepTextures();

    D3D11_TEXTURE2D_DESC td = {};
    td.Width = w;
    td.Height = h;
    td.MipLevels = 1;
    td.ArraySize = 1;
    td.SampleDesc.Count = 1;
    td.Usage = D3D11_USAGE_DEFAULT;
    td.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_UNORDERED_ACCESS;

    td.Format = DXGI_FORMAT_R16G16B16A16_FLOAT;
    if (FAILED(g_device->CreateTexture2D(&td, nullptr, &g_dlssColorTex)) ||
        FAILED(g_device->CreateUnorderedAccessView(g_dlssColorTex, nullptr, &g_dlssColorUAV))) {
        ReleaseDlssPrepTextures();
        return false;
    }

    td.Format = DXGI_FORMAT_R32_FLOAT;
    if (FAILED(g_device->CreateTexture2D(&td, nullptr, &g_dlssDepthTex)) ||
        FAILED(g_device->CreateUnorderedAccessView(g_dlssDepthTex, nullptr, &g_dlssDepthUAV))) {
        ReleaseDlssPrepTextures();
        return false;
    }

    td.Format = DXGI_FORMAT_R16G16_FLOAT;
    if (FAILED(g_device->CreateTexture2D(&td, nullptr, &g_dlssMvTex)) ||
        FAILED(g_device->CreateUnorderedAccessView(g_dlssMvTex, nullptr, &g_dlssMvUAV))) {
        ReleaseDlssPrepTextures();
        return false;
    }

    g_dlssInW = w;
    g_dlssInH = h;
    return true;
}

static void ReleaseReactiveTextures() {
    SafeRelease(g_prevSrcSRV); g_prevSrcSRV = nullptr;
    SafeRelease(g_prevSrcTex); g_prevSrcTex = nullptr;
    SafeRelease(g_reactiveUAV); g_reactiveUAV = nullptr;
    SafeRelease(g_reactiveTex); g_reactiveTex = nullptr;
    g_reactW = 0;
    g_reactH = 0;
    g_prevSrcValid = false;
}

static bool EnsureReactiveTextures(uint32_t w, uint32_t h) {
    if (g_reactiveTex && g_prevSrcTex && g_reactW == w && g_reactH == h) return true;
    ReleaseReactiveTextures();

    D3D11_TEXTURE2D_DESC rd = {};
    rd.Width = w; rd.Height = h; rd.MipLevels = 1; rd.ArraySize = 1;
    rd.Format = DXGI_FORMAT_R8_UNORM;
    rd.SampleDesc.Count = 1;
    rd.Usage = D3D11_USAGE_DEFAULT;
    rd.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_UNORDERED_ACCESS;
    if (FAILED(g_device->CreateTexture2D(&rd, nullptr, &g_reactiveTex)) ||
        FAILED(g_device->CreateUnorderedAccessView(g_reactiveTex, nullptr, &g_reactiveUAV))) {
        ReleaseReactiveTextures();
        return false;
    }

    D3D11_TEXTURE2D_DESC pd = rd;
    pd.Format = DXGI_FORMAT_R16G16B16A16_FLOAT;
    pd.BindFlags = D3D11_BIND_SHADER_RESOURCE;
    if (FAILED(g_device->CreateTexture2D(&pd, nullptr, &g_prevSrcTex)) ||
        FAILED(g_device->CreateShaderResourceView(g_prevSrcTex, nullptr, &g_prevSrcSRV))) {
        ReleaseReactiveTextures();
        return false;
    }

    g_reactW = w;
    g_reactH = h;
    g_prevSrcValid = false;
    return true;
}

static void ReleaseViewCaches() {
    for (uint32_t i = 0; i < kSrvCacheSize; i++) {
        SafeRelease(g_srvCache[i].srv);
        g_srvCache[i] = {};
    }
    for (uint32_t i = 0; i < kUavCacheSize; i++) {
        SafeRelease(g_uavCache[i].uav);
        g_uavCache[i] = {};
    }
    g_srvCacheNext = 0;
    g_uavCacheNext = 0;
}

static void ReleaseWorkTextures() {
    ReleaseViewCaches();
    ReleaseReactiveTextures();
    ReleaseDlssPrepTextures();
    SafeRelease(g_tempUAV); g_tempUAV = nullptr;
    SafeRelease(g_tempSRV); g_tempSRV = nullptr;
    SafeRelease(g_tempTex); g_tempTex = nullptr;
    SafeRelease(g_histSRV); g_histSRV = nullptr;
    SafeRelease(g_histTex); g_histTex = nullptr;
    g_allocW = 0;
    g_allocH = 0;
    g_allocFmt = DXGI_FORMAT_UNKNOWN;
    g_histValid = false;
}

static void ReleasePipelineObjects() {
    ShutdownReflex();
    ShutdownNgx();
    ReleaseWorkTextures();
    SafeRelease(g_linearClamp); g_linearClamp = nullptr;
    SafeRelease(g_cb); g_cb = nullptr;
    SafeRelease(g_reactiveCS); g_reactiveCS = nullptr;
    SafeRelease(g_fgExportCS); g_fgExportCS = nullptr;
    SafeRelease(g_dlssPrepCS); g_dlssPrepCS = nullptr;
    SafeRelease(g_taauCS); g_taauCS = nullptr;
    SafeRelease(g_rcasCS); g_rcasCS = nullptr;
    SafeRelease(g_easuCS); g_easuCS = nullptr;
    if (g_ownsContext && g_context) {
        g_context->Release();
    }
    g_context = nullptr;
    g_ownsContext = false;
    g_device = nullptr;
    g_status.fsr1Ready = 0;
    g_status.taauReady = 0;
    g_status.d3d11Ready = 0;
}

static bool InitPipelineObjects(ID3D11Device* dev, ID3D11DeviceContext* ctx, bool ownsCtx) {
    if (!dev || !ctx) return false;
    QueryPerformanceFrequency(&g_qpcFreq);
    g_device = dev;
    g_context = ctx;
    g_ownsContext = ownsCtx;

    HRESULT hr = dev->CreateComputeShader(g_fsr1_easu_cs, sizeof(g_fsr1_easu_cs), nullptr, &g_easuCS);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    hr = dev->CreateComputeShader(g_fsr1_rcas_cs, sizeof(g_fsr1_rcas_cs), nullptr, &g_rcasCS);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    hr = dev->CreateComputeShader(g_taau_temporal_cs, sizeof(g_taau_temporal_cs), nullptr, &g_taauCS);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    hr = dev->CreateComputeShader(g_dlss_prep_cs, sizeof(g_dlss_prep_cs), nullptr, &g_dlssPrepCS);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    hr = dev->CreateComputeShader(g_fg_export_cs, sizeof(g_fg_export_cs), nullptr, &g_fgExportCS);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    hr = dev->CreateComputeShader(g_reactive_mask_cs, sizeof(g_reactive_mask_cs), nullptr, &g_reactiveCS);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    D3D11_BUFFER_DESC cbd = {};
    cbd.ByteWidth = sizeof(UpscaleCB);
    cbd.Usage = D3D11_USAGE_DYNAMIC;
    cbd.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
    cbd.CPUAccessFlags = D3D11_CPU_ACCESS_WRITE;
    hr = dev->CreateBuffer(&cbd, nullptr, &g_cb);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    D3D11_SAMPLER_DESC sd = {};
    sd.Filter = D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT;
    sd.AddressU = D3D11_TEXTURE_ADDRESS_CLAMP;
    sd.AddressV = D3D11_TEXTURE_ADDRESS_CLAMP;
    sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
    sd.ComparisonFunc = D3D11_COMPARISON_NEVER;
    sd.MaxLOD = D3D11_FLOAT32_MAX;
    hr = dev->CreateSamplerState(&sd, &g_linearClamp);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    InitNgx(dev);
    InitReflex(dev);

    g_status.d3d11Ready = 1;
    g_status.fsr1Ready = 1;
    g_status.taauReady = 1;
    g_status.lastErrorCode = 0;
    return true;
}

static bool EnsureWorkTextures(uint32_t w, uint32_t h, DXGI_FORMAT fmt) {
    if (g_tempTex && g_histTex && g_allocW == w && g_allocH == h && g_allocFmt == fmt) {
        return true;
    }
    ReleaseWorkTextures();

    D3D11_TEXTURE2D_DESC td = {};
    td.Width = w;
    td.Height = h;
    td.MipLevels = 1;
    td.ArraySize = 1;
    td.Format = fmt;
    td.SampleDesc.Count = 1;
    td.Usage = D3D11_USAGE_DEFAULT;
    td.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_UNORDERED_ACCESS;

    HRESULT hr = g_device->CreateTexture2D(&td, nullptr, &g_tempTex);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    hr = g_device->CreateShaderResourceView(g_tempTex, nullptr, &g_tempSRV);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    hr = g_device->CreateUnorderedAccessView(g_tempTex, nullptr, &g_tempUAV);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; ReleaseWorkTextures(); return false; }

    D3D11_TEXTURE2D_DESC hd = td;
    hd.BindFlags = D3D11_BIND_SHADER_RESOURCE;
    hr = g_device->CreateTexture2D(&hd, nullptr, &g_histTex);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    hr = g_device->CreateShaderResourceView(g_histTex, nullptr, &g_histSRV);
    if (FAILED(hr)) { g_status.lastErrorCode = (int32_t)hr; return false; }

    g_allocW = w;
    g_allocH = h;
    g_allocFmt = fmt;
    g_histValid = false;
    return true;
}

static ID3D11Texture2D* ResolveTexture2D(void* nativePtr) {
    if (!nativePtr) return nullptr;
    IUnknown* unk = static_cast<IUnknown*>(nativePtr);
    ID3D11Texture2D* tex = nullptr;
    if (SUCCEEDED(unk->QueryInterface(__uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&tex))) && tex) {
        return tex;
    }
    ID3D11View* view = nullptr;
    if (SUCCEEDED(unk->QueryInterface(__uuidof(ID3D11View), reinterpret_cast<void**>(&view))) && view) {
        ID3D11Resource* res = nullptr;
        view->GetResource(&res);
        view->Release();
        if (res) {
            res->QueryInterface(__uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&tex));
            res->Release();
        }
    }
    return tex;
}

static DXGI_FORMAT TypelessToSrvFormat(DXGI_FORMAT fmt) {
    switch (fmt) {
        case DXGI_FORMAT_R16G16B16A16_TYPELESS: return DXGI_FORMAT_R16G16B16A16_FLOAT;
        case DXGI_FORMAT_R32G32B32A32_TYPELESS: return DXGI_FORMAT_R32G32B32A32_FLOAT;
        case DXGI_FORMAT_R8G8B8A8_TYPELESS: return DXGI_FORMAT_R8G8B8A8_UNORM;
        case DXGI_FORMAT_B8G8R8A8_TYPELESS: return DXGI_FORMAT_B8G8R8A8_UNORM;
        case DXGI_FORMAT_R10G10B10A2_TYPELESS: return DXGI_FORMAT_R10G10B10A2_UNORM;
        case DXGI_FORMAT_R16G16_TYPELESS: return DXGI_FORMAT_R16G16_FLOAT;
        case DXGI_FORMAT_R32G32_TYPELESS: return DXGI_FORMAT_R32G32_FLOAT;
        case DXGI_FORMAT_R24G8_TYPELESS: return DXGI_FORMAT_R24_UNORM_X8_TYPELESS;
        case DXGI_FORMAT_R32_TYPELESS: return DXGI_FORMAT_R32_FLOAT;
        case DXGI_FORMAT_R16_TYPELESS: return DXGI_FORMAT_R16_UNORM;
        case DXGI_FORMAT_R32G8X24_TYPELESS: return DXGI_FORMAT_R32_FLOAT_X8X24_TYPELESS;
        default: return fmt;
    }
}

static DXGI_FORMAT FormatToUavFormat(DXGI_FORMAT fmt) {
    DXGI_FORMAT srv = TypelessToSrvFormat(fmt);
    if (srv == DXGI_FORMAT_R8G8B8A8_UNORM_SRGB) return DXGI_FORMAT_R8G8B8A8_UNORM;
    if (srv == DXGI_FORMAT_B8G8R8A8_UNORM_SRGB) return DXGI_FORMAT_B8G8R8A8_UNORM;
    return srv;
}

static ID3D11ShaderResourceView* CreateSrvSafe(ID3D11Texture2D* tex) {
    if (!tex || !g_device) return nullptr;
    D3D11_TEXTURE2D_DESC td = {};
    tex->GetDesc(&td);
    DXGI_FORMAT srvFmt = TypelessToSrvFormat(td.Format);

    ID3D11ShaderResourceView* srv = nullptr;
    if (srvFmt != td.Format) {
        D3D11_SHADER_RESOURCE_VIEW_DESC sd = {};
        sd.Format = srvFmt;
        sd.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
        sd.Texture2D.MipLevels = 1;
        g_device->CreateShaderResourceView(tex, &sd, &srv);
    } else {
        g_device->CreateShaderResourceView(tex, nullptr, &srv);
    }
    return srv;
}

static ID3D11UnorderedAccessView* CreateUavSafe(ID3D11Texture2D* tex, HRESULT* outHr) {
    if (!tex || !g_device) {
        if (outHr) *outHr = E_INVALIDARG;
        return nullptr;
    }
    D3D11_TEXTURE2D_DESC td = {};
    tex->GetDesc(&td);
    DXGI_FORMAT uavFmt = FormatToUavFormat(td.Format);

    D3D11_UNORDERED_ACCESS_VIEW_DESC ud = {};
    ud.Format = uavFmt;
    ud.ViewDimension = D3D11_UAV_DIMENSION_TEXTURE2D;
    ud.Texture2D.MipSlice = 0;

    ID3D11UnorderedAccessView* uav = nullptr;
    HRESULT hr = g_device->CreateUnorderedAccessView(tex, &ud, &uav);
    if (outHr) *outHr = hr;
    return uav;
}

static ID3D11ShaderResourceView* GetOrCreateSrv(ID3D11Texture2D* tex) {
    if (!tex || !g_device) return nullptr;
    D3D11_TEXTURE2D_DESC td = {};
    tex->GetDesc(&td);
    for (uint32_t i = 0; i < kSrvCacheSize; i++) {
        SrvCacheEntry& e = g_srvCache[i];
        if (e.srv && e.tex == tex && e.w == td.Width && e.h == td.Height && e.fmt == td.Format) {
            return e.srv;
        }
    }
    ID3D11ShaderResourceView* srv = CreateSrvSafe(tex);
    if (!srv) return nullptr;
    SrvCacheEntry& slot = g_srvCache[g_srvCacheNext % kSrvCacheSize];
    g_srvCacheNext++;
    SafeRelease(slot.srv);
    slot.tex = tex;
    slot.w = td.Width;
    slot.h = td.Height;
    slot.fmt = td.Format;
    slot.srv = srv;
    return srv;
}

static ID3D11UnorderedAccessView* GetOrCreateUav(ID3D11Texture2D* tex, HRESULT* outHr) {
    if (!tex || !g_device) {
        if (outHr) *outHr = E_INVALIDARG;
        return nullptr;
    }
    D3D11_TEXTURE2D_DESC td = {};
    tex->GetDesc(&td);
    for (uint32_t i = 0; i < kUavCacheSize; i++) {
        UavCacheEntry& e = g_uavCache[i];
        if (e.uav && e.tex == tex && e.w == td.Width && e.h == td.Height && e.fmt == td.Format) {
            if (outHr) *outHr = S_OK;
            return e.uav;
        }
    }
    ID3D11UnorderedAccessView* uav = CreateUavSafe(tex, outHr);
    if (!uav) return nullptr;
    UavCacheEntry& slot = g_uavCache[g_uavCacheNext % kUavCacheSize];
    g_uavCacheNext++;
    SafeRelease(slot.uav);
    slot.tex = tex;
    slot.w = td.Width;
    slot.h = td.Height;
    slot.fmt = td.Format;
    slot.uav = uav;
    return uav;
}

static void WriteCB(const KspGfxFrameDesc& d, uint32_t resetHist, uint32_t hasMV, float sharpnessOverride) {
    D3D11_MAPPED_SUBRESOURCE mapped = {};
    if (SUCCEEDED(g_context->Map(g_cb, 0, D3D11_MAP_WRITE_DISCARD, 0, &mapped))) {
        UpscaleCB* cb = reinterpret_cast<UpscaleCB*>(mapped.pData);
        cb->srcSize[0] = static_cast<float>(d.srcWidth);
        cb->srcSize[1] = static_cast<float>(d.srcHeight);
        cb->dstSize[0] = static_cast<float>(d.dstWidth);
        cb->dstSize[1] = static_cast<float>(d.dstHeight);
        cb->invSrcSize[0] = 1.0f / static_cast<float>(d.srcWidth);
        cb->invSrcSize[1] = 1.0f / static_cast<float>(d.srcHeight);
        cb->invDstSize[0] = 1.0f / static_cast<float>(d.dstWidth);
        cb->invDstSize[1] = 1.0f / static_cast<float>(d.dstHeight);
        cb->jitterPx[0] = d.jitterX;
        cb->jitterPx[1] = d.jitterY;
        cb->blendAlpha = 0.14f;
        cb->resetHistory = resetHist;
        cb->hasMotionVectors = hasMV;
        cb->sharpness = sharpnessOverride;
        cb->pad[0] = 0.0f;
        cb->pad[1] = 0.0f;
        g_context->Unmap(g_cb, 0);
    }
}

static void UnbindCS() {
    ID3D11ShaderResourceView* nullSrvs[4] = { nullptr, nullptr, nullptr, nullptr };
    ID3D11UnorderedAccessView* nullUav[3] = { nullptr, nullptr, nullptr };
    g_context->CSSetShaderResources(0, 4, nullSrvs);
    g_context->CSSetUnorderedAccessViews(0, 3, nullUav, nullptr);
}

extern "C" UNITY_INTERFACE_EXPORT void ksp_gfx_execute_frame(const KspGfxFrameDesc* desc) {
    if (!desc || !g_status.d3d11Ready || desc->mode == 0) return;
    if (desc->srcWidth == 0 || desc->srcHeight == 0 || desc->dstWidth == 0 || desc->dstHeight == 0) return;

    LARGE_INTEGER t0 = {};
    QueryPerformanceCounter(&t0);

    SetReflexMarker(2u /* RENDERSUBMIT_START */, g_reflexFrameId);

    ID3D11Texture2D* srcTex = ResolveTexture2D(desc->srcColorTex);
    ID3D11Texture2D* dstTex = ResolveTexture2D(desc->dstColorTex);
    if (!srcTex || !dstTex) {
        SafeRelease(srcTex);
        SafeRelease(dstTex);
        g_status.lastErrorCode = -10;
        return;
    }

    D3D11_TEXTURE2D_DESC dstDesc = {};
    dstTex->GetDesc(&dstDesc);
    if (!(dstDesc.BindFlags & D3D11_BIND_UNORDERED_ACCESS)) {
        SafeRelease(srcTex);
        SafeRelease(dstTex);
        g_status.lastErrorCode = -11;
        return;
    }

    if (!EnsureWorkTextures(desc->dstWidth, desc->dstHeight, DXGI_FORMAT_R16G16B16A16_FLOAT)) {
        SafeRelease(srcTex);
        SafeRelease(dstTex);
        return;
    }

    HRESULT hr = S_OK;
    ID3D11ShaderResourceView* srcSRV = GetOrCreateSrv(srcTex);
    ID3D11UnorderedAccessView* dstUAV = GetOrCreateUav(dstTex, &hr);
    if (!srcSRV || FAILED(hr) || !dstUAV) {
        g_status.lastErrorCode = FAILED(hr) ? (int32_t)hr : -12;
        SafeRelease(srcTex);
        SafeRelease(dstTex);
        return;
    }

    const UINT gx = (desc->dstWidth + 7u) / 8u;
    const UINT gy = (desc->dstHeight + 7u) / 8u;

    // Unbind Unity's OM render targets / DSV so D3D11 never hits an OM/SRV hazard.
    ID3D11RenderTargetView* prevRtvs[8] = {};
    ID3D11DepthStencilView* prevDsv = nullptr;
    g_context->OMGetRenderTargets(8, prevRtvs, &prevDsv);
    ID3D11RenderTargetView* nullRtvs[8] = {};
    g_context->OMSetRenderTargets(8, nullRtvs, nullptr);

    g_context->CSSetConstantBuffers(0, 1, &g_cb);
    g_context->CSSetSamplers(0, 1, &g_linearClamp);

    ID3D11Texture2D* mvTex = ResolveTexture2D(desc->motionVecTex);
    ID3D11Texture2D* depthTex = ResolveTexture2D(desc->depthTex);
    bool dlssExecuted = false;

    if (desc->mode == 3 && g_status.dlssAvailable != 0 && mvTex != nullptr && depthTex != nullptr) {
        D3D11_TEXTURE2D_DESC srcDesc = {};
        D3D11_TEXTURE2D_DESC depthDesc = {};
        D3D11_TEXTURE2D_DESC mvDesc = {};
        srcTex->GetDesc(&srcDesc);
        depthTex->GetDesc(&depthDesc);
        mvTex->GetDesc(&mvDesc);

        ID3D11Texture2D* evalColor = srcTex;
        ID3D11Texture2D* evalDepth = depthTex;
        ID3D11Texture2D* evalMv = mvTex;
        uint32_t evalMvW = mvDesc.Width;
        uint32_t evalMvH = mvDesc.Height;
        bool prepOk = true;

        const bool needPrep = (srcDesc.Width != desc->srcWidth || srcDesc.Height != desc->srcHeight ||
                               depthDesc.Width != desc->srcWidth || depthDesc.Height != desc->srcHeight ||
                               mvDesc.Width != desc->srcWidth || mvDesc.Height != desc->srcHeight);
        if (needPrep) {
            prepOk = EnsureDlssPrepTextures(desc->srcWidth, desc->srcHeight);
            if (prepOk) {
                ID3D11ShaderResourceView* dSRV = GetOrCreateSrv(depthTex);
                ID3D11ShaderResourceView* mSRV = GetOrCreateSrv(mvTex);
                if (dSRV && mSRV) {
                    WriteCB(*desc, 0, 1, desc->sharpness);
                    ID3D11ShaderResourceView* prepSrvs[3] = { srcSRV, dSRV, mSRV };
                    ID3D11UnorderedAccessView* prepUavs[3] = { g_dlssColorUAV, g_dlssDepthUAV, g_dlssMvUAV };
                    g_context->CSSetShader(g_dlssPrepCS, nullptr, 0);
                    g_context->CSSetShaderResources(0, 3, prepSrvs);
                    g_context->CSSetUnorderedAccessViews(0, 3, prepUavs, nullptr);
                    g_context->Dispatch((desc->srcWidth + 7u) / 8u, (desc->srcHeight + 7u) / 8u, 1);
                    UnbindCS();

                    evalColor = g_dlssColorTex;
                    evalDepth = g_dlssDepthTex;
                    evalMv = g_dlssMvTex;
                    evalMvW = desc->srcWidth;
                    evalMvH = desc->srcHeight;
                } else {
                    prepOk = false;
                }
            }
        }

        const uint32_t presetChoice = (desc->flags >> 2) & 0xFu;
        const bool mvLowRes = (evalMvW == desc->srcWidth && evalMvH == desc->srcHeight);
        if (prepOk && EnsureDlssFeature(desc->srcWidth, desc->srcHeight, desc->dstWidth, desc->dstHeight, desc->quality, presetChoice, mvLowRes)) {
            ID3D11Resource* reactiveMask = nullptr;
            if (g_reactiveCS && EnsureReactiveTextures(desc->srcWidth, desc->srcHeight)) {
                ID3D11ShaderResourceView* cSRV = GetOrCreateSrv(evalColor);
                ID3D11ShaderResourceView* dSRV = GetOrCreateSrv(evalDepth);
                ID3D11ShaderResourceView* mSRV = GetOrCreateSrv(evalMv);
                if (cSRV) {
                    const uint32_t rstReact = ((desc->flags & 1u) != 0 || !g_prevSrcValid) ? 1u : 0u;
                    const uint32_t reactHasMv = (mSRV != nullptr) ? 1u : 0u;
                    WriteCB(*desc, rstReact, reactHasMv, desc->sharpness);
                    ID3D11ShaderResourceView* rSrvs[4] = { cSRV, g_prevSrcSRV, dSRV, mSRV };
                    g_context->CSSetSamplers(0, 1, &g_linearClamp);
                    g_context->CSSetShader(g_reactiveCS, nullptr, 0);
                    g_context->CSSetShaderResources(0, 4, rSrvs);
                    g_context->CSSetUnorderedAccessViews(0, 1, &g_reactiveUAV, nullptr);
                    g_context->Dispatch((desc->srcWidth + 7u) / 8u, (desc->srcHeight + 7u) / 8u, 1);
                    UnbindCS();
                    D3D11_TEXTURE2D_DESC ecDesc = {};
                    evalColor->GetDesc(&ecDesc);
                    if (ecDesc.Format == DXGI_FORMAT_R16G16B16A16_FLOAT &&
                        ecDesc.Width == desc->srcWidth && ecDesc.Height == desc->srcHeight) {
                        g_context->CopyResource(g_prevSrcTex, evalColor);
                        g_prevSrcValid = true;
                    }
                    reactiveMask = g_reactiveTex;
                }
            }

            const bool useRcas = (desc->sharpness > 0.001f);
            NVSDK_NGX_D3D11_DLSS_Eval_Params eval = {};
            eval.Feature.pInColor = evalColor;
            eval.Feature.pInOutput = useRcas ? g_tempTex : dstTex;
            eval.pInDepth = evalDepth;
            eval.pInMotionVectors = evalMv;
            eval.pInBiasCurrentColorMask = reactiveMask;
            eval.InJitterOffsetX = -desc->jitterX;
            eval.InJitterOffsetY = -desc->jitterY;
            eval.InRenderSubrectDimensions.Width = desc->srcWidth;
            eval.InRenderSubrectDimensions.Height = desc->srcHeight;
            eval.InReset = ((desc->flags & 1u) != 0) ? 1 : 0;
            eval.InMVScaleX = -static_cast<float>(evalMvW);
            eval.InMVScaleY = -static_cast<float>(evalMvH);

            NVSDK_NGX_Result ngxRes = NGX_D3D11_EVALUATE_DLSS_EXT(g_context, g_dlssHandle, g_ngxParams, &eval);
            if (NVSDK_NGX_SUCCEED(ngxRes)) {
                dlssExecuted = true;
                if (useRcas) {
                    g_context->CSSetConstantBuffers(0, 1, &g_cb);
                    g_context->CSSetSamplers(0, 1, &g_linearClamp);
                    WriteCB(*desc, 0, 1, desc->sharpness);
                    g_context->CSSetShader(g_rcasCS, nullptr, 0);
                    g_context->CSSetShaderResources(0, 1, &g_tempSRV);
                    g_context->CSSetUnorderedAccessViews(0, 1, &dstUAV, nullptr);
                    g_context->Dispatch(gx, gy, 1);
                    UnbindCS();
                }
            }
        }
    }

    if (!dlssExecuted) {
        // Rebind CB and sampler in case NGX_D3D11_EVALUATE_DLSS_EXT clobbered CS state before failing
        g_context->CSSetConstantBuffers(0, 1, &g_cb);
        g_context->CSSetSamplers(0, 1, &g_linearClamp);
        const bool useTaau = (desc->mode == 2 || desc->mode == 3 || desc->mode == 4);
        if (!useTaau) {
            // FSR 1.0: EASU (src -> temp) + RCAS (temp -> dst)
            WriteCB(*desc, 1, 0, desc->sharpness);
            g_context->CSSetShader(g_easuCS, nullptr, 0);
            g_context->CSSetShaderResources(0, 1, &srcSRV);
            g_context->CSSetUnorderedAccessViews(0, 1, &g_tempUAV, nullptr);
            g_context->Dispatch(gx, gy, 1);
            UnbindCS();

            g_context->CSSetShader(g_rcasCS, nullptr, 0);
            g_context->CSSetShaderResources(0, 1, &g_tempSRV);
            g_context->CSSetUnorderedAccessViews(0, 1, &dstUAV, nullptr);
            g_context->Dispatch(gx, gy, 1);
            UnbindCS();
        } else {
            // TAAU v2 / Native AA / FSR 3.1/4 (or DLSS fallback): direct Karis Catmull-Rom TAAU -> RCAS
            ID3D11ShaderResourceView* mvSRV = GetOrCreateSrv(mvTex);
            ID3D11ShaderResourceView* depthSRV = GetOrCreateSrv(depthTex);

            const uint32_t hasMV = ((desc->flags & 2u) != 0 && mvSRV != nullptr && depthSRV != nullptr) ? 1u : 0u;
            const uint32_t resetHist = ((desc->flags & 1u) != 0 || !g_histValid || hasMV == 0u) ? 1u : 0u;

            WriteCB(*desc, resetHist, hasMV, desc->sharpness);

            ID3D11ShaderResourceView* srvs[4] = { srcSRV, g_histSRV, mvSRV, depthSRV };
            g_context->CSSetShader(g_taauCS, nullptr, 0);
            g_context->CSSetShaderResources(0, 4, srvs);
            g_context->CSSetUnorderedAccessViews(0, 1, &g_tempUAV, nullptr);
            g_context->Dispatch(gx, gy, 1);
            UnbindCS();

            g_context->CopyResource(g_histTex, g_tempTex);
            g_histValid = true;

            g_context->CSSetShader(g_rcasCS, nullptr, 0);
            g_context->CSSetShaderResources(0, 1, &g_tempSRV);
            g_context->CSSetUnorderedAccessViews(0, 1, &dstUAV, nullptr);
            g_context->Dispatch(gx, gy, 1);
            UnbindCS();
        }
    }

    if (g_fgEnabled && g_fgExportCS && ResolveFgBridge()) {
        void *pBb = nullptr, *pHud = nullptr, *pDepth = nullptr, *pMv = nullptr;
        g_fgGetShared(&pBb, &pHud, &pDepth, &pMv);
        if (pHud && pDepth && pMv) {
            ID3D11Texture2D* hudTex = static_cast<ID3D11Texture2D*>(pHud);
            ID3D11Texture2D* dTex = static_cast<ID3D11Texture2D*>(pDepth);
            ID3D11Texture2D* mTex = static_cast<ID3D11Texture2D*>(pMv);
            D3D11_TEXTURE2D_DESC hd = {};
            hudTex->GetDesc(&hd);
            if (hd.Width == desc->dstWidth && hd.Height == desc->dstHeight) {
                ID3D11ShaderResourceView* dstSRV = CreateSrvSafe(dstTex);
                ID3D11ShaderResourceView* dSRV = CreateSrvSafe(depthTex);
                ID3D11ShaderResourceView* mSRV = CreateSrvSafe(mvTex);
                ID3D11UnorderedAccessView* hudUAV = CreateUavSafe(hudTex, nullptr);
                ID3D11UnorderedAccessView* dUAV = CreateUavSafe(dTex, nullptr);
                ID3D11UnorderedAccessView* mUAV = CreateUavSafe(mTex, nullptr);

                if (dstSRV && hudUAV && dUAV && mUAV) {
                    const uint32_t hasMv = (dSRV != nullptr && mSRV != nullptr && (desc->flags & 2u) != 0) ? 1u : 0u;
                    g_context->CSSetConstantBuffers(0, 1, &g_cb);
                    WriteCB(*desc, 0, hasMv, desc->sharpness);
                    ID3D11ShaderResourceView* exSrvs[3] = { dstSRV, dSRV, mSRV };
                    ID3D11UnorderedAccessView* exUavs[3] = { hudUAV, dUAV, mUAV };
                    g_context->CSSetShader(g_fgExportCS, nullptr, 0);
                    g_context->CSSetShaderResources(0, 3, exSrvs);
                    g_context->CSSetUnorderedAccessViews(0, 3, exUavs, nullptr);
                    g_context->Dispatch(gx, gy, 1);
                    UnbindCS();
                    if (g_fgHasConsts) {
                        g_fgSubmitCam(&g_fgConsts, hasMv);
                    }
                }
                SafeRelease(dstSRV);
                SafeRelease(dSRV);
                SafeRelease(mSRV);
                SafeRelease(hudUAV);
                SafeRelease(dUAV);
                SafeRelease(mUAV);
            }
        }
    }

    SafeRelease(mvTex);
    SafeRelease(depthTex);

    g_context->CSSetShader(nullptr, nullptr, 0);
    g_context->OMSetRenderTargets(8, prevRtvs, prevDsv);
    for (int i = 0; i < 8; i++) SafeRelease(prevRtvs[i]);
    SafeRelease(prevDsv);

    SafeRelease(srcTex);
    SafeRelease(dstTex);

    SetReflexMarker(3u /* RENDERSUBMIT_END */, g_reflexFrameId);

    LARGE_INTEGER t1 = {};
    QueryPerformanceCounter(&t1);
    if (g_qpcFreq.QuadPart > 0) {
        g_status.lastDispatchUs = static_cast<uint32_t>(
            ((t1.QuadPart - t0.QuadPart) * 1000000LL) / g_qpcFreq.QuadPart);
    }
    g_status.lastErrorCode = 0;
    g_status.dispatchCount++;
}

static void UNITY_INTERFACE_API OnRenderEventAndData(int eventId, void* data) {
    if (eventId == 1 && data != nullptr) {
        ksp_gfx_execute_frame(reinterpret_cast<const KspGfxFrameDesc*>(data));
    }
}

static void UNITY_INTERFACE_API OnGraphicsDeviceEvent(UnityGfxDeviceEventType eventType) {
    if (eventType == kUnityGfxDeviceEventInitialize || eventType == kUnityGfxDeviceEventAfterReset) {
        if (!g_unityInterfaces) return;
        IUnityGraphicsD3D11* d3d11 = reinterpret_cast<IUnityGraphicsD3D11*>(
            g_unityInterfaces->GetInterfaceSplit(
                kUnityGraphicsD3D11GUID.m_GUIDHigh, kUnityGraphicsD3D11GUID.m_GUIDLow));
        if (d3d11) {
            ID3D11Device* dev = d3d11->GetDevice();
            if (dev) {
                ID3D11DeviceContext* ctx = nullptr;
                dev->GetImmediateContext(&ctx);
                if (ctx) {
                    ReleasePipelineObjects();
                    InitPipelineObjects(dev, ctx, true);
                }
            }
        }
    } else if (eventType == kUnityGfxDeviceEventShutdown || eventType == kUnityGfxDeviceEventBeforeReset) {
        ReleasePipelineObjects();
    }
}

extern "C" UNITY_INTERFACE_EXPORT void UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unityInterfaces) {
    g_unityInterfaces = unityInterfaces;
    if (!g_unityInterfaces) return;
    g_unityGraphics = reinterpret_cast<IUnityGraphics*>(
        g_unityInterfaces->GetInterfaceSplit(
            kUnityGraphicsGUID.m_GUIDHigh, kUnityGraphicsGUID.m_GUIDLow));
    if (g_unityGraphics) {
        g_unityGraphics->RegisterDeviceEventCallback(OnGraphicsDeviceEvent);
        if (g_unityGraphics->GetRenderer() == kUnityGfxRendererD3D11) {
            OnGraphicsDeviceEvent(kUnityGfxDeviceEventInitialize);
        }
    }
}

extern "C" UNITY_INTERFACE_EXPORT void UNITY_INTERFACE_API UnityPluginUnload() {
    if (g_unityGraphics) {
        g_unityGraphics->UnregisterDeviceEventCallback(OnGraphicsDeviceEvent);
    }
    ReleasePipelineObjects();
    g_unityGraphics = nullptr;
    g_unityInterfaces = nullptr;
}

extern "C" UNITY_INTERFACE_EXPORT uint32_t ksp_gfx_get_version() {
    return 1u;
}

extern "C" UNITY_INTERFACE_EXPORT void ksp_gfx_get_status(KspGfxStatus* out) {
    if (out) *out = g_status;
}

extern "C" UNITY_INTERFACE_EXPORT void* ksp_gfx_get_render_event_func() {
    return reinterpret_cast<void*>(&OnRenderEventAndData);
}

extern "C" UNITY_INTERFACE_EXPORT void ksp_gfx_init_standalone(void* d3d11Device, void* d3d11Context) {
    ReleasePipelineObjects();
    InitPipelineObjects(
        reinterpret_cast<ID3D11Device*>(d3d11Device),
        reinterpret_cast<ID3D11DeviceContext*>(d3d11Context),
        false);
}

extern "C" UNITY_INTERFACE_EXPORT int32_t ksp_gfx_set_reflex(uint32_t mode) {
    g_reflexMode = (mode > 2u) ? 2u : mode;
    if (ResolveFgBridge()) {
        g_fgSetEnabled(g_fgEnabled, g_reflexMode);
        return 0;
    }
    ApplyReflexInternal(mode);
    return g_status.reflexAvailable ? 0 : -1;
}

extern "C" UNITY_INTERFACE_EXPORT void ksp_gfx_reflex_sleep(uint64_t frameId) {
    g_reflexFrameId = frameId;
    if (g_fgEnabled || ResolveFgBridge()) return; // Streamline Reflex owns sleep when DX12 FG bridge is active
    if (!g_status.reflexAvailable || g_reflexMode == 0u || !g_device || !g_nvSleep) return;
    g_nvSleep(g_device);
    SetReflexMarker(0u /* SIMULATION_START */, frameId);
}

extern "C" UNITY_INTERFACE_EXPORT int32_t ksp_gfx_set_frame_gen(uint32_t enabled, uint32_t reflexMode) {
    g_fgEnabled = enabled;
    if (!ResolveFgBridge()) return -1;
    if (g_fgEnabled) {
        // Hand Reflex control over to Streamline while FG is active
        ApplyReflexInternal(0u);
    } else {
        ApplyReflexInternal(reflexMode);
    }
    return g_fgSetEnabled(g_fgEnabled, reflexMode);
}

extern "C" UNITY_INTERFACE_EXPORT int32_t ksp_gfx_set_fg_multiplier(uint32_t multiplier) {
    g_fgMultiplier = (multiplier < 2u) ? 2u : ((multiplier > 6u) ? 6u : multiplier);
    if (!ResolveFgBridge() || !g_fgSetMult) return -1;
    return g_fgSetMult(g_fgMultiplier);
}

extern "C" UNITY_INTERFACE_EXPORT int32_t ksp_gfx_set_dlssg_mode(uint32_t dlssgSubMode) {
    if (!ResolveFgBridge() || !g_fgSetDlssgMode) return -1;
    return g_fgSetDlssgMode(dlssgSubMode);
}

extern "C" UNITY_INTERFACE_EXPORT int32_t ksp_gfx_set_dlssg_preset(uint32_t preset) {
    if (!ResolveFgBridge() || !g_fgSetDlssgPreset) return -1;
    return g_fgSetDlssgPreset(preset);
}

extern "C" UNITY_INTERFACE_EXPORT void ksp_gfx_get_fg_status(KspFgStatus* out) {
    if (!out) return;
    memset(out, 0, sizeof(*out));
    if (ResolveFgBridge()) {
        g_fgGetStatus(out);
    }
}

extern "C" UNITY_INTERFACE_EXPORT void ksp_gfx_submit_fg_camera(const KspFgFrameConstants* consts) {
    if (consts) {
        g_fgConsts = *consts;
        g_fgHasConsts = true;
    }
}
