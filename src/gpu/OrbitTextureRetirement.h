#pragma once
#include "TiledTextureEviction.h"

// An event query covers the batch's last submitted GPU work. Native reads
// during observation disqualify resources even after they are unbound.
class OrbitTextureRetirement
{
    using Resource = Microsoft::WRL::ComPtr<ID3D11Resource>;
    using Query = Microsoft::WRL::ComPtr<ID3D11Query>;
    struct Candidate
    {
        Resource resource;
        TiledTextureResidency* residency;
        UINT64 bytes;
    };

    std::mutex mutex;
    std::vector<Resource> requested;
    std::vector<Candidate> candidates;
    Query barrier;
    HRESULT status = S_FALSE;
    UINT eligible = 0, evicted = 0, polls = 0;
    UINT64 bytes = 0;
    std::atomic<bool> cancelled{false};

    void Finish(HRESULT result)
    {
        for (const auto& candidate : candidates) candidate.residency->StopOrbitWatch();
        candidates.clear();
        requested.clear();
        barrier.Reset();
        status = result;
    }

public:
    HRESULT Queue(ID3D11Resource* const* textures, UINT count)
    {
        if (!textures || !count || count > 4096) return E_INVALIDARG;
        std::unique_lock lock(mutex, std::try_to_lock);
        if (!lock || status == E_PENDING) return E_PENDING;
        requested.reserve(count);
        for (UINT index = 0; index < count; ++index)
            if (textures[index]) requested.emplace_back(textures[index]);
        evicted = eligible = polls = 0;
        bytes = 0;
        cancelled = false;
        status = E_PENDING;
        return S_OK;
    }

    void Cancel()
    {
        cancelled = true;
    }

    HRESULT Read(UINT& tested, UINT& released, UINT64& releasedBytes)
    {
        std::unique_lock lock(mutex, std::try_to_lock);
        if (!lock) return E_PENDING;
        tested = eligible;
        released = evicted;
        releasedBytes = bytes;
        return status;
    }

    void Render(ID3D11Device* device, ID3D11DeviceContext2* context, TiledTextureEviction& eviction)
    {
        std::unique_lock lock(mutex, std::try_to_lock);
        if (!lock || status != E_PENDING) return;
        try
        {
            if (cancelled) { Finish(S_FALSE); return; }
            if (!eviction.CanTrim()) { Finish(E_ACCESSDENIED); return; }
            if (!barrier)
            {
                candidates.reserve(requested.size());
                for (const auto& resource : requested)
                {
                    auto* state = TiledTextureAdmission::Find(resource.Get());
                    if (!state || !state->CanWatchOrbit()) continue;
                    candidates.push_back({resource, state, state->BackingBytes()});
                    state->WatchOrbit();
                }
                eligible = static_cast<UINT>(candidates.size());
                requested.clear();
                if (!eligible) { Finish(S_OK); return; }
                const D3D11_QUERY_DESC description{D3D11_QUERY_EVENT, 0};
                const auto created = device->CreateQuery(&description, &barrier);
                if (FAILED(created)) { Finish(created); return; }
                context->End(barrier.Get());
                return;
            }
            if (++polls < 3) return;
            const auto completed = context->GetData(barrier.Get(), nullptr, 0, D3D11_ASYNC_GETDATA_DONOTFLUSH);
            if (completed == S_FALSE)
            {
                if (polls >= 240) Finish(E_ABORT);
                return;
            }
            if (FAILED(completed)) { Finish(completed); return; }
            std::vector<ID3D11Resource*> dormant;
            dormant.reserve(candidates.size());
            for (const auto& item : candidates)
                if (item.residency->StopOrbitWatch() && item.residency->CanWatchOrbit())
                    dormant.push_back(item.resource.Get());
            evicted = static_cast<UINT>(eviction.Trim(dormant.data(), dormant.size()));
            for (const auto& item : candidates)
                if (!item.residency->Ready()) bytes += item.bytes;
            Finish(S_OK);
        }
        catch (...) { Finish(E_FAIL); }
    }
};
