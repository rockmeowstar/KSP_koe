#pragma once
#include <d3d11.h>
#include <dxgi.h>
#include <wrl/client.h>
#include <vector>

struct TextureResidency
{
    UINT width, height, mips, format, status;
};

inline HRESULT ReadTextureResidency(ID3D11Resource* const* textures, UINT count, TextureResidency* output)
{
    using Microsoft::WRL::ComPtr;
    if (!textures || !count || !output) return E_INVALIDARG;
    ComPtr<ID3D11Device> device;
    std::vector<ComPtr<IDXGIResource>> resources(count);
    std::vector<IUnknown*> objects(count);
    std::vector<DXGI_RESIDENCY> statuses(count);
    for (UINT index = 0; index < count; ++index)
    {
        if (!textures[index]) return E_POINTER;
        ComPtr<ID3D11Texture2D> texture;
        HRESULT result = textures[index]->QueryInterface(IID_PPV_ARGS(&texture));
        if (FAILED(result)) return result;
        ComPtr<ID3D11Device> owner;
        texture->GetDevice(&owner);
        if (device && owner.Get() != device.Get()) return E_INVALIDARG;
        device = owner;
        result = texture.As(&resources[index]);
        if (FAILED(result)) return result;
        objects[index] = resources[index].Get();
        D3D11_TEXTURE2D_DESC desc{};
        texture->GetDesc(&desc);
        output[index] = {desc.Width, desc.Height, desc.MipLevels, static_cast<UINT>(desc.Format), 0};
    }
    ComPtr<IDXGIDevice> dxgi;
    HRESULT result = device.As(&dxgi);
    if (FAILED(result)) return result;
    result = dxgi->QueryResourceResidency(objects.data(), statuses.data(), count);
    if (FAILED(result)) return result;
    for (UINT index = 0; index < count; ++index) output[index].status = statuses[index];
    return result;
}
