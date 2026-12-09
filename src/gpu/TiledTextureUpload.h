#pragma once
#include <d3d11_2.h>

namespace TiledTextureUpload
{
// Only this renderer-owned upload bypasses the ordinary write observer.
inline thread_local ID3D11Resource* restoring = nullptr;

inline UINT BlockBytes(DXGI_FORMAT format)
{
    switch (format)
    {
    case DXGI_FORMAT_BC1_UNORM:
    case DXGI_FORMAT_BC1_UNORM_SRGB:
    case DXGI_FORMAT_BC4_UNORM: return 8;
    case DXGI_FORMAT_BC3_UNORM:
    case DXGI_FORMAT_BC3_UNORM_SRGB:
    case DXGI_FORMAT_BC7_UNORM:
    case DXGI_FORMAT_BC7_UNORM_SRGB: return 16;
    default: return 0;
    }
}

struct Layout
{
    UINT bytes, extent;
    UINT Units(UINT dimension) const { return ((dimension ? dimension : 1) + extent - 1) / extent; }
};

inline Layout StorageLayout(DXGI_FORMAT format)
{
    if (const auto bytes = BlockBytes(format)) return {bytes, 4};
    switch (format)
    {
    case DXGI_FORMAT_R8_UNORM:
    case DXGI_FORMAT_A8_UNORM: return {1, 1};
    case DXGI_FORMAT_R8G8B8A8_UNORM:
    case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB: return {4, 1};
    default: return {0, 1};
    }
}

inline bool Eligible(const D3D11_TEXTURE2D_DESC& desc)
{
    return StorageLayout(desc.Format).bytes && desc.Width && desc.Height && desc.MipLevels &&
        desc.MipLevels <= D3D11_REQ_MIP_LEVELS && desc.ArraySize == 1 && desc.SampleDesc.Count == 1 &&
        !desc.SampleDesc.Quality && desc.BindFlags == D3D11_BIND_SHADER_RESOURCE &&
        desc.Usage == D3D11_USAGE_DEFAULT && !desc.CPUAccessFlags && !desc.MiscFlags;
}

inline HRESULT CreateUnbacked(ID3D11Device2* device, const D3D11_TEXTURE2D_DESC& original,
    ID3D11Texture2D** texture)
{
    if (!device || !texture) return E_POINTER;
    *texture = nullptr;
    if (!Eligible(original)) return E_INVALIDARG;
    auto tiled = original;
    tiled.MiscFlags = D3D11_RESOURCE_MISC_TILED;
    return device->CreateTexture2D(&tiled, nullptr, texture);
}

inline HRESULT Prepare(ID3D11Device2* device, const D3D11_TEXTURE2D_DESC& original,
    ID3D11Texture2D** texture, UINT* tiles)
{
    if (!tiles) return E_POINTER;
    *tiles = 0;
    const auto hr = CreateUnbacked(device, original, texture);
    if (FAILED(hr)) return hr;
    device->GetResourceTiling(*texture, tiles, nullptr, nullptr, nullptr, 0, nullptr);
    if (*tiles) return S_OK;
    (*texture)->Release();
    *texture = nullptr;
    return E_FAIL;
}

inline HRESULT Validate(const D3D11_TEXTURE2D_DESC& desc, const D3D11_SUBRESOURCE_DATA* initial, UINT subresources)
{
    if (!initial) return E_POINTER;
    const auto layout = StorageLayout(desc.Format);
    if (!layout.bytes || !subresources || subresources > D3D11_REQ_MIP_LEVELS ||
        subresources != desc.MipLevels || desc.ArraySize != 1) return E_INVALIDARG;
    for (UINT mip = 0; mip < subresources; ++mip)
    {
        const UINT width = desc.Width >> mip;
        const UINT rowBytes = layout.Units(width) * layout.bytes;
        if (!initial[mip].pSysMem || initial[mip].SysMemPitch < rowBytes) return E_INVALIDARG;
    }
    return S_OK;
}

inline HRESULT Validate(ID3D11Texture2D* texture, const D3D11_SUBRESOURCE_DATA* initial, UINT subresources)
{
    if (!texture) return E_POINTER;
    D3D11_TEXTURE2D_DESC desc{};
    texture->GetDesc(&desc);
    return Validate(desc, initial, subresources);
}

inline void Write(ID3D11DeviceContext2* context, ID3D11Texture2D* texture,
    const D3D11_SUBRESOURCE_DATA* initial, UINT subresources)
{
    const auto previous = restoring;
    restoring = texture;
    for (UINT mip = 0; mip < subresources; ++mip)
        context->UpdateSubresource1(texture, mip, nullptr, initial[mip].pSysMem, initial[mip].SysMemPitch, 0, 0);
    restoring = previous;
}

inline HRESULT Fill(ID3D11DeviceContext2* context, ID3D11Texture2D* texture, ID3D11Buffer* pool,
    UINT tileOffset, UINT tiles, UINT poolTiles, const D3D11_SUBRESOURCE_DATA* initial, UINT subresources)
{
    if (!context || !pool) return E_POINTER;
    if (!tiles || tileOffset > poolTiles || tiles > poolTiles - tileOffset) return E_INVALIDARG;
    const auto validation = Validate(texture, initial, subresources);
    if (FAILED(validation)) return validation;
    const UINT flag = 0;
    const auto result = context->UpdateTileMappings(texture, 1, nullptr, nullptr,
        pool, 1, &flag, &tileOffset, &tiles, 0);
    if (FAILED(result)) return result;
    Write(context, texture, initial, subresources);
    return S_OK;
}
}
