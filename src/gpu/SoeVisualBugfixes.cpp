// SPDX-License-Identifier: MIT
#define WIN32_LEAN_AND_MEAN
#include <d3d11.h>
#include <memory>
#include "MinHook.h"
#include "VisualShaderFix.h"

namespace {
using CreateShader = HRESULT(STDMETHODCALLTYPE *)(ID3D11Device *, const void *, SIZE_T,
                                                   ID3D11ClassLinkage *, ID3D11PixelShader **);
CreateShader originalCreate{};

HRESULT STDMETHODCALLTYPE CreateCorrectedShader(ID3D11Device *device, const void *bytes, SIZE_T length,
                                                ID3D11ClassLinkage *linkage, ID3D11PixelShader **output)
{
    if (output) {
        unsigned fix;
        try {
            std::vector<unsigned char> corrected;
            if (KoeVisualFix::Resolve(bytes, length, corrected, fix)) {
                ID3D11PixelShader *replacement{};
                HRESULT result = originalCreate(device, corrected.data(), corrected.size(), linkage, &replacement);
                KoeVisualFix::Created(fix, SUCCEEDED(result) && replacement != nullptr);
                if (SUCCEEDED(result) && replacement) {
                    *output = replacement;
                    return result;
                }
                if (replacement) replacement->Release();
            }
        } catch (...) {
            // Keep the original shader available even if a replacement cannot be built.
        }
    }
    return originalCreate(device, bytes, length, linkage, output);
}
}

extern "C" __declspec(dllexport) int InstallSoeVisualBugfixes(const wchar_t *wet, const wchar_t *horizon)
{
    if (!wet && !horizon) return 0;
    const int configuration = KoeVisualFix::Configure(wet, horizon);
    if (configuration) return configuration;

    ID3D11Device *device{};
    if (FAILED(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr, 0,
                                D3D11_SDK_VERSION, &device, nullptr, nullptr)))
        return -4;
    auto releaseDevice = [](ID3D11Device *value) { value->Release(); };
    std::unique_ptr<ID3D11Device, decltype(releaseDevice)> owner(device, releaseDevice);
    auto status = MH_Initialize();
    if (status != MH_OK && status != MH_ERROR_ALREADY_INITIALIZED) return -5;

    // ID3D11Device::CreatePixelShader follows the three IUnknown methods and twelve device methods.
    void *target = (*reinterpret_cast<void ***>(device))[15];
    if (MH_CreateHook(target, reinterpret_cast<void *>(CreateCorrectedShader),
                      reinterpret_cast<void **>(&originalCreate)) != MH_OK) {
        if (status == MH_OK) MH_Uninitialize();
        return -6;
    }
    if (MH_EnableHook(target) != MH_OK) {
        MH_RemoveHook(target);
        if (status == MH_OK) MH_Uninitialize();
        return -7;
    }
    return 0;
}

extern "C" __declspec(dllexport) void ReadSoeVisualBugfixes(long long *values)
{
    if (!values) return;
    for (unsigned i = 0; i < 2; ++i) {
        values[i] = KoeVisualFix::replacements[i].load();
        values[i + 2] = KoeVisualFix::rejected[i].load();
    }
}
