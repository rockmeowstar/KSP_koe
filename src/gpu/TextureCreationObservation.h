#pragma once
#include <atomic>
#include <MinHook.h>
#include "TiledTextureUpload.h"

namespace TextureCreationObservation
{
static const GUID tag{0x39333104, 0xe5d7, 0x40a5, {0xaf, 0xe7, 0x62, 0x7d, 0xee, 0x86, 0x43, 0xd8}};
using Create = HRESULT (STDMETHODCALLTYPE*)(ID3D11Device*, const D3D11_TEXTURE2D_DESC*,
    const D3D11_SUBRESOURCE_DATA*, ID3D11Texture2D**);
struct Observation { UINT thread, completeUpload, supportedShape; };
static Create original = nullptr;
static ID3D11Device* owner = nullptr;
static std::atomic<DWORD> renderThread{0};

static HRESULT STDMETHODCALLTYPE Observe(ID3D11Device* device, const D3D11_TEXTURE2D_DESC* desc,
    const D3D11_SUBRESOURCE_DATA* initial, ID3D11Texture2D** output)
{
    const auto hr = original(device, desc, initial, output);
    if (FAILED(hr) || device != owner || !desc || !output || !*output) return hr;
    D3D11_TEXTURE2D_DESC actual{};
    (*output)->GetDesc(&actual);
    Observation data{GetCurrentThreadId(), 0, 0};
    if (TiledTextureUpload::Eligible(actual))
    {
        data.supportedShape = 1;
        data.completeUpload = SUCCEEDED(TiledTextureUpload::Validate(actual, initial, actual.MipLevels));
    }
    (*output)->SetPrivateData(tag, sizeof(data), &data);
    return hr;
}

static void __stdcall OnRenderThread(int) { renderThread.store(GetCurrentThreadId()); }
}

extern "C" __declspec(dllexport) void* __cdecl SoeCreationRenderEvent()
{
    return reinterpret_cast<void*>(TextureCreationObservation::OnRenderThread);
}

extern "C" __declspec(dllexport) HRESULT __cdecl SoeWatchTextureDevice(ID3D11Device* device)
{
    using namespace TextureCreationObservation;
    if (!device) return E_POINTER;
    if (original) return device == owner ? S_FALSE : E_INVALIDARG;
    const auto init = MH_Initialize();
    if (init != MH_OK && init != MH_ERROR_ALREADY_INITIALIZED) return E_FAIL;
    auto* target = (*reinterpret_cast<void***>(device))[5];
    void* trampoline = nullptr;
    if (MH_CreateHook(target, reinterpret_cast<void*>(Observe), &trampoline) != MH_OK) return E_FAIL;
    original = reinterpret_cast<Create>(trampoline);
    owner = device;
    if (MH_EnableHook(target) == MH_OK) return S_OK;
    MH_RemoveHook(target);
    original = nullptr;
    owner = nullptr;
    return E_FAIL;
}

extern "C" __declspec(dllexport) HRESULT __cdecl SoeWatchTextureCreation(ID3D11Resource* source)
{
    if (!source) return E_POINTER;
    Microsoft::WRL::ComPtr<ID3D11Device> device;
    source->GetDevice(&device);
    return SoeWatchTextureDevice(device.Get());
}
