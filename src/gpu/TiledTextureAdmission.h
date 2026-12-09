#pragma once
#include "PackedMipArchive.h"
#include "TiledTextureReadGuard.h"
#include "ColdAdmissionPhase.h"
#include <d3d11_4.h>
#include <functional>

class TiledTextureAdmission
{
    inline static const GUID tag{0xc57f14bf, 0xd9be, 0x4253, {0x99, 0x97, 0x61, 0x83, 0x72, 0x03, 0xa2, 0x44}};

    class Record final : public IUnknown
    {
        std::atomic<ULONG> refs{1};
        std::weak_ptr<TiledTextureReadGuard> guard;
        std::shared_ptr<PackedMipArchive> archive;
        std::shared_ptr<ColdAdmissionPhase> phase;
        PackedMipArchive::Image archived;
        ID3D11Device2* device;
        ID3D11DeviceContext2* context;
        TiledTextureResidency residency;

    public:
        Record(const std::shared_ptr<TiledTextureReadGuard>& registry, std::shared_ptr<PackedMipArchive> store,
            PackedMipArchive::Image bytes, ID3D11Device2* adapter, ID3D11DeviceContext2* renderer,
            ID3D11Texture2D* image, std::shared_ptr<ColdAdmissionPhase> admissionPhase)
            : guard(registry), archive(std::move(store)), phase(std::move(admissionPhase)),
              archived(std::move(bytes)), device(adapter),
              context(renderer), residency(image, 0, false) {}

        HRESULT Attach(ID3D11Texture2D* texture, TiledTextureReadGuard& registry)
        {
            const auto marked = texture->SetPrivateDataInterface(tag, this);
            if (FAILED(marked)) return marked;
            return registry.Register(residency, [this](TiledTextureResidency& state) {
#if !defined(KOE_RETOOLED_TEXTURE_CACHE)
                if (phase && !phase->Seal()) return E_PENDING;
#endif
                // Each image is fully registered before return from CreateTexture2D.
                // Its archive restore waits for its own published bytes.
                return archive->Restore(archived, state, device, context);
            }) ? S_OK : E_UNEXPECTED;
        }

        HRESULT Initialize(const D3D11_SUBRESOURCE_DATA* initial, UINT mips)
        {
            return residency.Restore(device, context, initial, mips);
        }

        TiledTextureResidency& Residency() { return residency; }
        bool AppendPrefetch(std::vector<PackedMipArchive::Span>& ranges, size_t& remaining) const
        {
            return archive->AppendPrefetchRanges(archived, ranges, remaining);
        }

        void Adopt(PackedMipArchive::Image bytes)
        {
            archived = std::move(bytes);
            residency.MarkArchived();
        }

        ~Record()
        {
            if (const auto owner = guard.lock()) owner->Forget(residency);
        }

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
            const auto remaining = --refs;
            if (!remaining) delete this;
            return remaining;
        }
    };

    std::shared_ptr<TiledTextureReadGuard> guard;
    std::shared_ptr<PackedMipArchive> archive;
    Microsoft::WRL::ComPtr<ID3D11Device2> device;
    Microsoft::WRL::ComPtr<ID3D11DeviceContext2> context;
    Microsoft::WRL::ComPtr<ID3D11Multithread> serialized;
    std::shared_ptr<ColdAdmissionPhase> phase;
    std::shared_ptr<ColdAdmissionPhase> bootPhase;

    struct ContextSection
    {
        ID3D11Multithread* context;
        explicit ContextSection(ID3D11Multithread* value) : context(value) { if (context) context->Enter(); }
        ~ContextSection() { if (context) context->Leave(); }
    };

    static Record* Lookup(ID3D11Resource* image)
    {
        if (!image) return nullptr;
        Microsoft::WRL::ComPtr<IUnknown> value;
        UINT size = sizeof(IUnknown*);
        if (FAILED(image->GetPrivateData(tag, &size, value.GetAddressOf())) || !value || size != sizeof(IUnknown*))
            return nullptr;
        return static_cast<Record*>(value.Get());
    }

public:
    enum class Load { Eager, OnRead, BeforeSnapshot, WorkerSnapshot, OnReadAtBoot };
    using Notify = std::function<void(ID3D11Texture2D*, Load)>;
    static bool IsCold(Load load) { return load == Load::OnRead || load == Load::OnReadAtBoot; }

    TiledTextureAdmission(std::shared_ptr<TiledTextureReadGuard> registry, std::shared_ptr<PackedMipArchive> store,
        ID3D11Device2* adapter, ID3D11DeviceContext2* renderer, ID3D11Multithread* protection = nullptr,
        std::shared_ptr<ColdAdmissionPhase> cold = {}, std::shared_ptr<ColdAdmissionPhase> boot = {})
        : guard(std::move(registry)), archive(std::move(store)), device(adapter), context(renderer),
          serialized(protection), phase(std::move(cold)), bootPhase(std::move(boot))
    {
        if (!guard || !archive || !device || !context) throw std::invalid_argument("Invalid native texture admission");
    }

    // No immediate-context work occurs here. The resource is registered before
    // publication and must use the guarded context until its first upload.
    HRESULT TryCreate(const D3D11_TEXTURE2D_DESC& desc, const D3D11_SUBRESOURCE_DATA* initial,
        ID3D11Texture2D** out, Load load, const Notify& notify = {}) noexcept
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        const auto usePhase = load == Load::OnReadAtBoot ? bootPhase : load == Load::OnRead ? phase : nullptr;
        const auto permit = usePhase ? usePhase->Enter() : ColdAdmissionPhase::Permit();
        if (usePhase && !permit) return E_ABORT;
        const bool snapshot = load == Load::BeforeSnapshot || load == Load::WorkerSnapshot;
        if (load == Load::WorkerSnapshot && (!serialized || !serialized->GetMultithreadProtected()))
            return E_ACCESSDENIED;
        if (!TiledTextureUpload::Eligible(desc) ||
            FAILED(TiledTextureUpload::Validate(desc, initial, desc.MipLevels))) return E_INVALIDARG;
        try
        {
            Microsoft::WRL::ComPtr<ID3D11Texture2D> image;
            const auto created = TiledTextureUpload::CreateUnbacked(device.Get(), desc, &image);
            if (FAILED(created)) return created;
            PackedMipArchive::Image bytes;
            if (!snapshot) bytes = archive->Record(desc, initial);
            Microsoft::WRL::ComPtr<Record> state;
            state.Attach(new Record(guard, archive, std::move(bytes), device.Get(), context.Get(), image.Get(), usePhase));
            if (!IsCold(load))
            {
                const ContextSection locked(load == Load::WorkerSnapshot ? serialized.Get() : nullptr);
                const auto ready = state->Initialize(initial, desc.MipLevels);
                if (FAILED(ready)) return ready;
            }
            if (snapshot) state->Residency().MarkWritten();
            const auto attached = state->Attach(image.Get(), *guard);
            if (FAILED(attached)) return attached;
            // A render-side seal must also wait for the owner's reference registration.
            if (notify)
            {
                try { notify(image.Get(), load); }
                catch (...) { if (IsCold(load)) throw; }
            }
            *out = image.Detach();
            return S_OK;
        }
        catch (const std::bad_alloc&) { return E_OUTOFMEMORY; }
        catch (...) { return E_FAIL; }
    }

    static TiledTextureResidency* Find(ID3D11Resource* image)
    {
        const auto record = Lookup(image);
        return record ? &record->Residency() : nullptr;
    }

    static bool AdoptSnapshot(ID3D11Resource* image, PackedMipArchive::Image bytes)
    {
        const auto record = Lookup(image);
        if (!record) return false;
        record->Adopt(std::move(bytes));
        return true;
    }

    static bool AppendPrefetch(ID3D11Resource* image, std::vector<PackedMipArchive::Span>& ranges, size_t& remaining)
    {
        const auto record = Lookup(image);
        return record && record->AppendPrefetch(ranges, remaining);
    }
};
