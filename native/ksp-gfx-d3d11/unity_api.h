#pragma once

#include <stdint.h>
#include <d3d11.h>

#define UNITY_INTERFACE_API __stdcall
#define UNITY_INTERFACE_EXPORT __declspec(dllexport)

struct UnityInterfaceGUID {
    uint64_t m_GUIDHigh;
    uint64_t m_GUIDLow;
};

struct IUnityInterface {};

struct IUnityInterfaces {
    IUnityInterface* (UNITY_INTERFACE_API* GetInterface)(UnityInterfaceGUID guid);
    void (UNITY_INTERFACE_API* RegisterInterface)(UnityInterfaceGUID guid, IUnityInterface* ptr);
    IUnityInterface* (UNITY_INTERFACE_API* GetInterfaceSplit)(uint64_t guidHigh, uint64_t guidLow);
    void (UNITY_INTERFACE_API* RegisterInterfaceSplit)(uint64_t guidHigh, uint64_t guidLow, IUnityInterface* ptr);
};

typedef enum UnityGfxRenderer {
    kUnityGfxRendererD3D11 = 2,
} UnityGfxRenderer;

typedef enum UnityGfxDeviceEventType {
    kUnityGfxDeviceEventInitialize = 0,
    kUnityGfxDeviceEventShutdown = 1,
    kUnityGfxDeviceEventBeforeReset = 2,
    kUnityGfxDeviceEventAfterReset = 3,
} UnityGfxDeviceEventType;

typedef void (UNITY_INTERFACE_API* IUnityGraphicsDeviceEventCallback)(UnityGfxDeviceEventType eventType);
typedef void (UNITY_INTERFACE_API* UnityRenderingEventAndData)(int eventId, void* data);

struct IUnityGraphics {
    UnityGfxRenderer (UNITY_INTERFACE_API* GetRenderer)();
    void (UNITY_INTERFACE_API* RegisterDeviceEventCallback)(IUnityGraphicsDeviceEventCallback callback);
    void (UNITY_INTERFACE_API* UnregisterDeviceEventCallback)(IUnityGraphicsDeviceEventCallback callback);
    int (UNITY_INTERFACE_API* ReserveEventIDRange)(int count);
};

struct IUnityGraphicsD3D11 {
    ID3D11Device* (UNITY_INTERFACE_API* GetDevice)();
};

static const UnityInterfaceGUID kUnityGraphicsGUID = {
    0x7CBA0A9CA4DDB544ULL, 0x8C5AD4926EB17B11ULL
};

static const UnityInterfaceGUID kUnityGraphicsD3D11GUID = {
    0xAAB37EF87A87D748ULL, 0xBF76967F07EFB177ULL
};
