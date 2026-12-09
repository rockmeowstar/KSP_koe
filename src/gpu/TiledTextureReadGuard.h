#pragma once
#include "TiledTextureResidency.h"
#include <algorithm>
#include <array>
#include <functional>
#include <iterator>
#include <memory>
#include <mutex>
#include <shared_mutex>
#include <stdexcept>
#include <unordered_map>

class TiledTextureReadGuard
{
    using Context = ID3D11DeviceContext2;
    using Restore = std::function<HRESULT(TiledTextureResidency&)>;
    struct Entry { TiledTextureResidency* texture; Restore restore; };
    struct ViewLife { std::atomic<bool> alive{true}; };
    struct CachedView
    {
        ID3D11ShaderResourceView* view = nullptr;
        const Entry* entry = nullptr;
        UINT64 version = 0;
        std::shared_ptr<ViewLife> life;
    };
    inline static const GUID viewTag{0x184caa19, 0xde6b, 0x4e70, {0x94, 0xdf, 0x8b, 0x2d, 0x02, 0x4d, 0x4f, 0xb0}};

    class ViewExpiry final : public IUnknown
    {
        std::atomic<ULONG> refs{1};
        std::shared_ptr<ViewLife> life;
    public:
        explicit ViewExpiry(std::shared_ptr<ViewLife> value) : life(std::move(value)) {}
        ~ViewExpiry() { life->alive = false; }
        HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** output) override
        {
            if (!output) return E_POINTER;
            *output = nullptr;
            if (iid != __uuidof(IUnknown)) return E_NOINTERFACE;
            *output = static_cast<IUnknown*>(this);
            AddRef();
            return S_OK;
        }
        ULONG STDMETHODCALLTYPE AddRef() override { return ++refs; }
        ULONG STDMETHODCALLTYPE Release() override
        {
            const auto rest = --refs;
            if (!rest) delete this;
            return rest;
        }
    };

    Context* context;
    std::shared_mutex registry;
    std::unordered_map<ID3D11Resource*, Entry> tracked;
    std::atomic<size_t> trackedCount{0};
    std::atomic<UINT64> registryVersion{0};
    std::array<CachedView, 2048> views{};
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
    bool memoizeViews = false;
#endif

    // The caller keeps the resource alive until after its use. Publication
    // happens before the original creation call exposes the resource.
    const Entry* Find(ID3D11Resource* resource)
    {
        if (!trackedCount.load(std::memory_order_acquire)) return nullptr;
        std::shared_lock lock(registry);
        const auto found = tracked.find(resource);
        return found == tracked.end() ? nullptr : &found->second;
    }

    HRESULT PrepareRead(ID3D11Resource* resource)
    {
        const auto entry = Find(resource);
        if (entry) entry->texture->NoteOrbitUse();
        return entry ? entry->texture->EnsureReadable(entry->restore) : S_OK;
    }

    const Entry* LookupView(ID3D11ShaderResourceView* view)
    {
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
        if (!memoizeViews)
        {
            Microsoft::WRL::ComPtr<ID3D11Resource> resource;
            view->GetResource(&resource);
            return Find(resource.Get());
        }
#endif
        const auto pointer = reinterpret_cast<uintptr_t>(view) >> 4;
        auto& cached = views[(pointer ^ (pointer >> 11)) & (views.size() - 1)];
        const auto version = registryVersion.load(std::memory_order_acquire);
        if (cached.view == view && cached.version == version && cached.life && cached.life->alive.load())
            return cached.entry;

        Microsoft::WRL::ComPtr<ID3D11Resource> resource;
        view->GetResource(&resource);
        const auto entry = Find(resource.Get());
        try
        {
            auto life = std::make_shared<ViewLife>();
            Microsoft::WRL::ComPtr<ViewExpiry> watcher;
            watcher.Attach(new ViewExpiry(life));
            if (SUCCEEDED(view->SetPrivateDataInterface(viewTag, watcher.Get())))
                cached = {view, entry, version, std::move(life)};
        }
        catch (const std::bad_alloc&) { /* The uncached read remains valid. */ }
        return entry;
    }

public:
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
    // Only the render thread looks up views and enables memoization.
    void EnableViewCache() { memoizeViews = true; }
#endif
    enum class Stage { Vertex, Hull, Domain, Geometry, Pixel, Compute };
    explicit TiledTextureReadGuard(Context* renderer) : context(renderer)
    {
        if (!context || context->GetType() != D3D11_DEVICE_CONTEXT_IMMEDIATE)
            throw std::invalid_argument("Expected a serialized immediate context");
    }

    bool Register(TiledTextureResidency& texture, Restore restore)
    {
        if (!texture.Resource() || !restore) return false;
        std::unique_lock lock(registry);
        if (!tracked.emplace(texture.Resource(), Entry{&texture, std::move(restore)}).second) return false;
        trackedCount.store(tracked.size(), std::memory_order_release);
        ++registryVersion;
        return true;
    }

    void Forget(TiledTextureResidency& texture)
    {
        std::unique_lock lock(registry);
        const auto found = tracked.find(texture.Resource());
        if (found != tracked.end() && found->second.texture == &texture)
        {
            tracked.erase(found);
            trackedCount.store(tracked.size(), std::memory_order_release);
            ++registryVersion;
        }
    }

    size_t Count() const { return trackedCount.load(std::memory_order_acquire); }
    bool Tracks(ID3D11Resource* resource) { return resource && Find(resource) != nullptr; }
    HRESULT PrepareResource(ID3D11Resource* resource) { return resource ? PrepareRead(resource) : E_POINTER; }

    bool TracksAny(UINT count, ID3D11ShaderResourceView* const* views)
    {
        if (!Count() || !views || count > D3D11_COMMONSHADER_INPUT_RESOURCE_SLOT_COUNT) return false;
        for (UINT index = 0; index < count; ++index)
        {
            if (!views[index]) continue;
            Microsoft::WRL::ComPtr<ID3D11Resource> source;
            views[index]->GetResource(&source);
            if (Tracks(source.Get())) return true;
        }
        return false;
    }

    HRESULT PrepareBinding(UINT start, UINT count, ID3D11ShaderResourceView* const* views)
    {
        constexpr UINT slots = D3D11_COMMONSHADER_INPUT_RESOURCE_SLOT_COUNT;
        if (start > slots || count > slots - start || (count && !views)) return E_INVALIDARG;
        if (Count())
        {
            for (UINT index = 0; index < count; ++index)
            {
                if (!views[index]) continue;
                const auto entry = LookupView(views[index]);
                if (!entry) continue;
                entry->texture->NoteOrbitUse();
                const auto ready = entry->texture->EnsureReadable(entry->restore);
                if (FAILED(ready)) return ready;
            }
        }
        return S_OK;
    }

    HRESULT Bind(Stage stage, UINT start, UINT count, ID3D11ShaderResourceView* const* views)
    {
        const auto status = PrepareBinding(start, count, views);
        if (FAILED(status)) return status;
        return SubmitBindings(context, stage, start, count, views);
    }

    static HRESULT SubmitBindings(Context* context, Stage stage, UINT start, UINT count,
        ID3D11ShaderResourceView* const* views)
    {
        switch (stage)
        {
        case Stage::Vertex: context->VSSetShaderResources(start, count, views); break;
        case Stage::Hull: context->HSSetShaderResources(start, count, views); break;
        case Stage::Domain: context->DSSetShaderResources(start, count, views); break;
        case Stage::Geometry: context->GSSetShaderResources(start, count, views); break;
        case Stage::Pixel: context->PSSetShaderResources(start, count, views); break;
        case Stage::Compute: context->CSSetShaderResources(start, count, views); break;
        default: return E_INVALIDARG;
        }
        return S_OK;
    }

    HRESULT PrepareCopy(ID3D11Resource* destination, ID3D11Resource* source)
    {
        if (!destination || !source || destination == source) return E_INVALIDARG;
        const auto input = PrepareRead(source);
        if (FAILED(input)) return input;
        return PrepareRead(destination);
    }

    HRESULT PrepareMutation(ID3D11Resource* destination, ID3D11Resource* source, TiledTextureResidency*& written)
    {
        written = nullptr;
        const auto input = source ? Find(source) : nullptr;
        const auto output = destination ? Find(destination) : nullptr;
        if (!input && !output) return S_FALSE;
        if (!destination || destination == source) return E_INVALIDARG;
        if (input)
        {
            input->texture->NoteOrbitUse();
            const auto ready = input->texture->EnsureReadable(input->restore);
            if (FAILED(ready)) return ready;
        }
        if (output)
        {
            output->texture->NoteOrbitUse();
            const auto ready = output->texture->EnsureReadable(output->restore);
            if (FAILED(ready)) return ready;
            written = output->texture;
        }
        return S_OK;
    }

    void RecordWrite(ID3D11Resource* destination)
    {
        const auto altered = Find(destination);
        if (altered) altered->texture->MarkWritten();
    }

    HRESULT Copy(ID3D11Resource* destination, ID3D11Resource* source)
    {
        const auto status = PrepareCopy(destination, source);
        if (FAILED(status)) return status;
        context->CopyResource(destination, source);
        RecordWrite(destination);
        return S_OK;
    }

    void TryEvictBatch(TiledTextureResidency* const* textures, size_t count, ID3D11Buffer* idle,
        HRESULT* results)
    {
        if (!count) return;
        using Getter = void (STDMETHODCALLTYPE ID3D11DeviceContext::*)(UINT, UINT, ID3D11ShaderResourceView**);
        constexpr Getter stages[]{&ID3D11DeviceContext::VSGetShaderResources,
            &ID3D11DeviceContext::HSGetShaderResources, &ID3D11DeviceContext::DSGetShaderResources,
            &ID3D11DeviceContext::GSGetShaderResources, &ID3D11DeviceContext::PSGetShaderResources,
            &ID3D11DeviceContext::CSGetShaderResources};
        std::array<ID3D11ShaderResourceView*, D3D11_COMMONSHADER_INPUT_RESOURCE_SLOT_COUNT> views{};
        std::array<ID3D11Resource*, views.size() * std::size(stages)> bound{};
        auto end = bound.begin();
        for (const auto read : stages)
        {
            (context->*read)(0, static_cast<UINT>(views.size()), views.data());
            for (auto* value : views)
            {
                if (!value) continue;
                Microsoft::WRL::ComPtr<ID3D11Resource> resource;
                value->GetResource(&resource);
                value->Release();
                if (Find(resource.Get())) *end++ = resource.Get();
            }
        }
        const auto less = std::less<ID3D11Resource*>{};
        std::sort(bound.begin(), end, less);
        for (size_t index = 0; index < count; ++index)
        {
            auto* texture = textures[index];
            const auto found = texture ? Find(texture->Resource()) : nullptr;
            if (!found || found->texture != texture)
                results[index] = E_INVALIDARG;
            else if (std::binary_search(bound.begin(), end, texture->Resource(), less))
                results[index] = S_FALSE;
            else
                results[index] = texture->Evict(context, idle);
        }
    }

    HRESULT TryEvict(TiledTextureResidency& texture, ID3D11Buffer* idle)
    {
        auto* requested = &texture;
        HRESULT status = E_UNEXPECTED;
        TryEvictBatch(&requested, 1, idle, &status);
        return status;
    }
};
