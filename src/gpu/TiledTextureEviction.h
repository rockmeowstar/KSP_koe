#pragma once
#include "TiledTextureAdmission.h"

// Own only the resources currently eligible for a conservative command-list fallback.
// All calls run on the immediate renderer thread.
class TiledTextureEviction
{
    using Resource = Microsoft::WRL::ComPtr<ID3D11Resource>;
    TiledTextureReadGuard& guard;
    Microsoft::WRL::ComPtr<ID3D11Buffer> idle;
    std::vector<Resource> held;
    bool allowed = true;

public:
    TiledTextureEviction(TiledTextureReadGuard& registry, ID3D11Device2* device) : guard(registry)
    {
        D3D11_BUFFER_DESC shape{};
        shape.ByteWidth = 65536;
        shape.MiscFlags = D3D11_RESOURCE_MISC_TILE_POOL;
        if (!device || FAILED(device->CreateBuffer(&shape, nullptr, &idle)))
            throw std::runtime_error("Create shared idle tile");
    }

    size_t ReleaseReadyReferences()
    {
        const auto oldSize = held.size();
        held.erase(std::remove_if(held.begin(), held.end(), [](const Resource& item) {
            const auto record = TiledTextureAdmission::Find(item.Get());
            return !record || record->Ready();
        }), held.end());
        return oldSize - held.size();
    }

    size_t Trim(ID3D11Resource* const* requested, size_t count)
    {
        if (!allowed || !requested || !count) return 0;
        ReleaseReadyReferences();
        std::vector<TiledTextureResidency*> pending;
        pending.reserve(count);
        for (size_t index = 0; index < count; ++index)
        {
            const auto record = TiledTextureAdmission::Find(requested[index]);
            if (record && record->Ready()) pending.push_back(record);
        }
        const auto less = std::less<TiledTextureResidency*>{};
        std::sort(pending.begin(), pending.end(), less);
        pending.erase(std::unique(pending.begin(), pending.end()), pending.end());
        std::vector<HRESULT> results(pending.size());
        held.reserve(held.size() + pending.size());
        guard.TryEvictBatch(pending.data(), pending.size(), idle.Get(), results.data());
        size_t trimmed = 0;
        for (size_t index = 0; index < pending.size(); ++index)
        {
            if (!pending[index]->Ready()) held.emplace_back(pending[index]->Resource());
            if (results[index] == S_OK) ++trimmed;
        }
        return trimmed;
    }

    size_t RetrimRestored(const std::vector<Resource>& additional)
    {
        if (!allowed) return 0;
        std::vector<Resource> retained;
        std::vector<ID3D11Resource*> requested;
        const auto consider = [&](const Resource& item) {
            const auto state = TiledTextureAdmission::Find(item.Get());
            if (!state || !state->Ready()) return;
            retained.push_back(item);
            requested.push_back(item.Get());
        };
        for (const auto& item : held) consider(item);
        for (const auto& item : additional) consider(item);
        return Trim(requested.data(), requested.size());
    }

    HRESULT PrepareCommandList()
    {
        allowed = false;
        for (const auto& resource : held)
        {
            const auto ready = guard.PrepareResource(resource.Get());
            if (FAILED(ready)) return ready;
        }
        held.clear();
        return S_OK;
    }

    bool CanTrim() const { return allowed; }
};
