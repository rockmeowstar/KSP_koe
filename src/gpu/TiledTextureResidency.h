#pragma once
#include "TiledTextureUpload.h"
#include <atomic>
#include <wrl/client.h>
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
#include <d3d11_4.h>
#endif

// The renderer serializes pool transitions with device-context use and holds
// the image alive during each call. Keeping it borrowed permits per-image state.
class TiledTextureResidency
{
    ID3D11Texture2D* image;
    Microsoft::WRL::ComPtr<ID3D11Buffer> backing;
    UINT tiles;
    bool mayBeMapped;
    std::atomic<bool> archiveCurrent{true};
    std::atomic<unsigned> orbitWatch{0};

#if defined(KOE_RETOOLED_TEXTURE_CACHE)
    class MappingAccess
    {
        Microsoft::WRL::ComPtr<ID3D11Multithread> protection;
    public:
        explicit MappingAccess(ID3D11DeviceContext2* context)
        {
            if (SUCCEEDED(context->QueryInterface(IID_PPV_ARGS(protection.GetAddressOf()))))
                protection->Enter();
        }
        ~MappingAccess() { if (protection) protection->Leave(); }
        MappingAccess(const MappingAccess&) = delete;
        MappingAccess& operator=(const MappingAccess&) = delete;
    };
#endif

    HRESULT NullMappings(ID3D11DeviceContext2* context) const
    {
        const UINT flags = D3D11_TILE_RANGE_NULL;
        return context->UpdateTileMappings(image, 1, nullptr, nullptr, nullptr,
            1, &flags, nullptr, &tiles, 0);
    }

public:
    TiledTextureResidency(ID3D11Texture2D* texture, UINT tileCount, bool previouslyMapped = true)
        : image(texture), tiles(tileCount), mayBeMapped(previouslyMapped) {}

    TiledTextureResidency(const TiledTextureResidency&) = delete;
    TiledTextureResidency& operator=(const TiledTextureResidency&) = delete;

    bool Ready() const { return backing.Get() != nullptr; }
    ID3D11Resource* Resource() const { return image; }
    void MarkWritten() { archiveCurrent = false; }
    void MarkArchived() { archiveCurrent = true; }
    bool CanWatchOrbit() const { return Ready() && archiveCurrent.load(std::memory_order_relaxed); }
    void WatchOrbit() { orbitWatch.store(1, std::memory_order_relaxed); }
    void NoteOrbitUse()
    {
        if (orbitWatch.load(std::memory_order_relaxed) != 1) return;
        unsigned watching = 1;
        orbitWatch.compare_exchange_strong(watching, 2, std::memory_order_relaxed);
    }
    bool StopOrbitWatch() { return orbitWatch.exchange(0, std::memory_order_relaxed) == 1; }
    UINT64 BackingBytes() const { return Ready() ? UINT64(tiles) * 65536u : 0; }

    template<class RestoreIfNeeded>
    HRESULT EnsureReadable(RestoreIfNeeded&& restore)
    {
        if (!backing)
        {
            const auto status = restore(*this);
            if (FAILED(status)) return status;
        }
        return backing ? S_OK : E_UNEXPECTED;
    }

    HRESULT Restore(ID3D11Device2* device, ID3D11DeviceContext2* context,
        const D3D11_SUBRESOURCE_DATA* data, UINT mipCount)
    {
        if (backing) return S_FALSE;
        if (!device || !context || !image) return E_INVALIDARG;
        if (!tiles) device->GetResourceTiling(image, &tiles, nullptr, nullptr, nullptr, 0, nullptr);
        if (!tiles || tiles > UINT_MAX / 65536u) return E_INVALIDARG;
        const auto valid = TiledTextureUpload::Validate(image, data, mipCount);
        if (FAILED(valid)) return valid;
        D3D11_BUFFER_DESC description{};
        description.ByteWidth = tiles * 65536u;
        description.Usage = D3D11_USAGE_DEFAULT;
        description.MiscFlags = D3D11_RESOURCE_MISC_TILE_POOL;
        Microsoft::WRL::ComPtr<ID3D11Buffer> target;
        auto status = device->CreateBuffer(&description, nullptr, &target);
        if (FAILED(status)) return status;
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
        // The archive data is ready. Keep mapping and writes together on the protected context.
        const MappingAccess mapping(context);
#endif
        if (mayBeMapped)
        {
            status = NullMappings(context);
            if (FAILED(status)) return status;
        }
        status = TiledTextureUpload::Fill(context, image, target.Get(), 0, tiles, tiles, data, mipCount);
        if (SUCCEEDED(status))
        {
            backing = std::move(target);
            mayBeMapped = true;
        }
        return status;
    }

    HRESULT Evict(ID3D11DeviceContext2* context, ID3D11Buffer* idlePool)
    {
        if (!context || !idlePool) return E_POINTER;
        if (!backing) return S_FALSE;
        if (!archiveCurrent) return E_ACCESSDENIED;
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
        const MappingAccess mapping(context);
#endif
        auto status = NullMappings(context);
        if (FAILED(status)) return status;
        auto old = std::move(backing);
        // Switching pools detaches the driver's old pool reference as well.
        status = context->ResizeTilePool(old.Get(), 0);
        if (FAILED(status)) return status;
        old.Reset();
        const UINT flags = 0, offset = 0, count = 1;
        const D3D11_TILED_RESOURCE_COORDINATE origin{};
        const D3D11_TILE_REGION_SIZE region{1, FALSE, 0, 0, 0};
        return context->UpdateTileMappings(image, 1, &origin, &region,
            idlePool, 1, &flags, &offset, &count, 0);
    }
};
