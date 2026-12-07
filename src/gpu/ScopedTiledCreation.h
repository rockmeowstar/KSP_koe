#pragma once
#include "TiledTextureUpload.h"
#include <MinHook.h>
#include <stdexcept>
#include <wrl/client.h>

class ScopedTiledCreation
{
    using Create = HRESULT (STDMETHODCALLTYPE*)(ID3D11Device*, const D3D11_TEXTURE2D_DESC*,
        const D3D11_SUBRESOURCE_DATA*, ID3D11Texture2D**);
    inline static Create original = nullptr;
    inline static thread_local ScopedTiledCreation* armed = nullptr;

    ID3D11Device* owner;
    ID3D11Device2* device;
    ID3D11DeviceContext2* context;
    ID3D11Buffer* pool;
    UINT capacity, next = 0, converted = 0;
    void* target = nullptr;

    static HRESULT STDMETHODCALLTYPE Intercept(ID3D11Device* sender, const D3D11_TEXTURE2D_DESC* desc,
        const D3D11_SUBRESOURCE_DATA* initial, ID3D11Texture2D** output)
    {
        auto* batch = armed;
        if (!batch || sender != batch->owner || !desc || !initial || !output)
            return original(sender, desc, initial, output);
        armed = nullptr;
        Microsoft::WRL::ComPtr<ID3D11Texture2D> candidate;
        UINT tiles = 0;
        const auto prepare = TiledTextureUpload::Prepare(batch->device, *desc, &candidate, &tiles);
        if (SUCCEEDED(prepare) && SUCCEEDED(TiledTextureUpload::Fill(batch->context, candidate.Get(), batch->pool,
            batch->next, tiles, batch->capacity, initial, desc->MipLevels)))
        {
            *output = candidate.Detach();
            batch->next += tiles;
            ++batch->converted;
            return S_OK;
        }
        return original(sender, desc, initial, output);
    }

public:
    ScopedTiledCreation(ID3D11Device* base, ID3D11Device2* extended, ID3D11DeviceContext2* renderContext,
        ID3D11Buffer* tilePool, UINT poolTiles)
        : owner(base), device(extended), context(renderContext), pool(tilePool), capacity(poolTiles)
    {
        if (!owner || !device || !context || !pool || !capacity || original)
            throw std::invalid_argument("Invalid tiled creation session");
        const auto init = MH_Initialize();
        if (init != MH_OK && init != MH_ERROR_ALREADY_INITIALIZED)
            throw std::runtime_error("Initialize creation detour");
        target = (*reinterpret_cast<void***>(owner))[5]; // ID3D11Device::CreateTexture2D
        void* trampoline = nullptr;
        if (MH_CreateHook(target, reinterpret_cast<void*>(Intercept), &trampoline) != MH_OK)
            throw std::runtime_error("Create texture detour");
        original = reinterpret_cast<Create>(trampoline);
        if (MH_EnableHook(target) != MH_OK)
        {
            MH_RemoveHook(target);
            original = nullptr;
            throw std::runtime_error("Enable texture detour");
        }
    }

    ScopedTiledCreation(const ScopedTiledCreation&) = delete;
    ScopedTiledCreation& operator=(const ScopedTiledCreation&) = delete;
    ~ScopedTiledCreation()
    {
        MH_DisableHook(target);
        MH_RemoveHook(target);
        original = nullptr;
    }

    HRESULT CreateOne(const D3D11_TEXTURE2D_DESC& desc, const D3D11_SUBRESOURCE_DATA* initial,
        ID3D11Texture2D** texture)
    {
        if (armed) return E_UNEXPECTED;
        armed = this;
        const auto status = owner->CreateTexture2D(&desc, initial, texture);
        armed = nullptr;
        return status;
    }

    UINT Converted() const { return converted; }
    UINT UsedTiles() const { return next; }
};
