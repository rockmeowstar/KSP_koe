#pragma once
#include "TiledTextureAdmission.h"
#include <MinHook.h>
#include <optional>

class TiledAssetCreationDetour
{
    using Create = HRESULT (STDMETHODCALLTYPE*)(ID3D11Device*, const D3D11_TEXTURE2D_DESC*,
        const D3D11_SUBRESOURCE_DATA*, ID3D11Texture2D**);
    using Select = std::function<bool(const D3D11_TEXTURE2D_DESC&, const D3D11_SUBRESOURCE_DATA*)>;
    using Load = TiledTextureAdmission::Load;
    using Choose = std::function<std::optional<Load>(
        const D3D11_TEXTURE2D_DESC&, const D3D11_SUBRESOURCE_DATA*, bool)>;
    using Notify = TiledTextureAdmission::Notify;
    inline static TiledAssetCreationDetour* installed = nullptr;
    ID3D11Device* const owner;
    TiledTextureAdmission& admission;
    std::atomic<DWORD> thread{GetCurrentThreadId()};
    Choose choose;
    Notify registered;
    Create original = nullptr;
    void* target = nullptr;
    std::atomic<size_t> admitted{0};
    std::atomic<UINT> received{0}, supported{0}, owningThread{0}, selected{0};
    std::atomic<HRESULT> failedCreation{S_OK};

    static HRESULT STDMETHODCALLTYPE Intercept(ID3D11Device* device, const D3D11_TEXTURE2D_DESC* shape,
        const D3D11_SUBRESOURCE_DATA* initial, ID3D11Texture2D** output)
    {
        auto& self = *installed;
        if (device == self.owner && shape && initial && output)
        {
            ++self.received;
            if (!TiledTextureUpload::Eligible(*shape)) return self.original(device, shape, initial, output);
            ++self.supported;
            const bool renderer = GetCurrentThreadId() == self.thread;
            if (renderer) ++self.owningThread;
            try
            {
                const auto mode = self.choose(*shape, initial, renderer);
                if (mode)
                {
                    ++self.selected;
                    const auto accepted = self.admission.TryCreate(*shape, initial, output, *mode, self.registered);
                    if (FAILED(accepted))
                    {
                        self.failedCreation = accepted;
                        return self.original(device, shape, initial, output);
                    }
                    ++self.admitted;
                    return S_OK;
                }
            }
            catch (...) {}
        }
        return self.original(device, shape, initial, output);
    }

public:
    TiledAssetCreationDetour(ID3D11Device* device, TiledTextureAdmission& factory, Select eligible,
        Load activation = Load::OnRead)
        : TiledAssetCreationDetour(device, factory, [test = std::move(eligible), activation](
                const D3D11_TEXTURE2D_DESC& shape, const D3D11_SUBRESOURCE_DATA* initial, bool renderer)
                -> std::optional<Load> {
                    if ((renderer || activation == Load::OnRead || activation == Load::WorkerSnapshot) &&
                        test(shape, initial)) return activation;
                    return std::nullopt;
                }) {}

    TiledAssetCreationDetour(ID3D11Device* device, TiledTextureAdmission& factory, Choose selector, Notify observer = {})
        : owner(device), admission(factory), choose(std::move(selector)), registered(std::move(observer))
    {
        if (!owner || !choose || installed || (owner->GetCreationFlags() & D3D11_CREATE_DEVICE_SINGLETHREADED))
            throw std::invalid_argument("Expected a multithread-capable asset device");
        const auto init = MH_Initialize();
        if (init != MH_OK && init != MH_ERROR_ALREADY_INITIALIZED)
            throw std::runtime_error("Initialize asset creation detour");
        target = (*reinterpret_cast<void***>(owner))[5];
        void* entry = nullptr;
        if (MH_CreateHook(target, reinterpret_cast<void*>(Intercept), &entry) != MH_OK)
            throw std::runtime_error("Create asset creation detour");
        original = reinterpret_cast<Create>(entry);
        installed = this;
        if (MH_EnableHook(target) != MH_OK)
        {
            MH_RemoveHook(target);
            installed = nullptr;
            throw std::runtime_error("Enable asset creation detour");
        }
    }

    TiledAssetCreationDetour(const TiledAssetCreationDetour&) = delete;
    TiledAssetCreationDetour& operator=(const TiledAssetCreationDetour&) = delete;
    // Finish asset producers before detaching their entry point.
    ~TiledAssetCreationDetour()
    {
        MH_DisableHook(target);
        MH_RemoveHook(target);
        installed = nullptr;
    }

    size_t Admitted() const { return admitted.load(); }
    void SetRendererThread(DWORD id) { thread = id; }
    UINT Received() const { return received.load(); }
    UINT Supported() const { return supported.load(); }
    UINT OwningThread() const { return owningThread.load(); }
    UINT Selected() const { return selected.load(); }
    HRESULT LastCreationFailure() const { return failedCreation.load(); }
};
