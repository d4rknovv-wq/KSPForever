#pragma once

#include <dxgi.h>
#include <stdint.h>
#include <windows.h>

#ifdef KSP_FG_EXPORTS
#define KSP_FG_API extern "C" __declspec(dllexport)
#else
#define KSP_FG_API extern "C" __declspec(dllimport)
#endif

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

KSP_FG_API int32_t ksp_fg_init(
    HWND hwnd,
    uint32_t width,
    uint32_t height,
    DXGI_FORMAT backbufferFmt,
    void* d3d11Device);

KSP_FG_API void ksp_fg_get_shared_d3d11_textures(
    void** outBackbuffer,
    void** outHudLess,
    void** outDepth,
    void** outMv);

// fgMode: 0=Off, 1=DLSS-G, 2=FSR FG, 3=Multi-FG (x2..x6)
KSP_FG_API int32_t ksp_fg_set_enabled(uint32_t fgMode, uint32_t reflexMode);
KSP_FG_API int32_t ksp_fg_set_multiplier(uint32_t multiplier);
// dlssgSubMode: 0=eOn, 1=eAuto, 2=eDynamic
KSP_FG_API int32_t ksp_fg_set_dlssg_mode(uint32_t subMode);
// preset: 1=A, 2=B, 3=C (NVAPI DRS driver profile override for KSP_x64.exe)
KSP_FG_API int32_t ksp_fg_set_dlssg_preset(uint32_t preset);

KSP_FG_API void ksp_fg_submit_camera_constants(
    const KspFgFrameConstants* consts,
    uint32_t hasHudLessDepthMv);

KSP_FG_API int32_t ksp_fg_present(
    void* d3d11Context,
    uint32_t syncInterval,
    uint32_t presentFlags,
    const KspFgFrameConstants* consts,
    uint32_t hasHudLessDepthMv);

KSP_FG_API int32_t ksp_fg_resize(uint32_t width, uint32_t height);
KSP_FG_API void ksp_fg_get_status(KspFgStatus* out);
KSP_FG_API void ksp_fg_shutdown();
