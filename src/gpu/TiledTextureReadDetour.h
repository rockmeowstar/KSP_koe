#pragma once
#include <MinHook.h>
#include <atomic>
#include "TiledTextureReadGuard.h"

class TiledTextureReadDetour
{
    using Context = ID3D11DeviceContext;
    using Context1 = ID3D11DeviceContext1;
    enum Operation : size_t {
        VS, HS, DS, GS, PS, CS, CopyResource, CopyRegion, CopyRegion1, Update, Update1, Resolve,
        Execute, Operations
    };
    inline static constexpr unsigned slots[]{25, 59, 63, 31, 8, 67, 47, 46, 115, 48, 116, 57, 58};

public:
    using Routes = std::array<void*, Operations>;
    using RouteTables = std::array<Routes, 4>;

    static Routes Inspect(Context* context)
    {
        Routes entries{};
        if (!context) return entries;
        const auto table = *reinterpret_cast<void***>(context);
        for (size_t i = 0; i < entries.size(); ++i) entries[i] = table[slots[i]];
        return entries;
    }

    static HRESULT InspectAfterUpload(ID3D11Device2* device, ID3D11DeviceContext2* context, Routes& routes)
    {
        D3D11_TEXTURE2D_DESC shape{};
        shape.Width = shape.Height = 4;
        shape.ArraySize = shape.MipLevels = shape.SampleDesc.Count = 1;
        shape.Format = DXGI_FORMAT_BC1_UNORM;
        shape.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        UINT tiles = 0;
        Microsoft::WRL::ComPtr<ID3D11Texture2D> image;
        auto status = TiledTextureUpload::Prepare(device, shape, &image, &tiles);
        if (FAILED(status)) return status;
        if (tiles != 1) return E_UNEXPECTED;
        D3D11_BUFFER_DESC poolShape{};
        poolShape.ByteWidth = 65536;
        poolShape.MiscFlags = D3D11_RESOURCE_MISC_TILE_POOL;
        Microsoft::WRL::ComPtr<ID3D11Buffer> pool;
        status = device->CreateBuffer(&poolShape, nullptr, &pool);
        if (FAILED(status)) return status;
        const UINT64 zero = 0;
        const D3D11_SUBRESOURCE_DATA initial{&zero, sizeof(zero), 0};
        status = TiledTextureUpload::Fill(context, image.Get(), pool.Get(), 0, tiles, 1, &initial, 1);
        if (SUCCEEDED(status)) routes = Inspect(context);
        return status;
    }

private:
    inline static TiledTextureReadDetour* installed = nullptr;
    inline static thread_local bool inMutation = false;
    Context* context;
    TiledTextureReadGuard& guard;
    std::function<HRESULT()> beforeExecute;
    std::atomic<DWORD> renderThread{GetCurrentThreadId()};
    RouteTables targets{}, originals{};
    std::atomic<HRESULT> status{S_OK}, mutationStatus{S_OK};
    std::atomic<unsigned> mutations{0};
    std::atomic<unsigned> blockedThreadUses{0};

    template<size_t Route, size_t Stage>
    static void STDMETHODCALLTYPE OnSet(Context* renderer, UINT start, UINT count,
        ID3D11ShaderResourceView* const* views)
    {
        using Set = void (STDMETHODCALLTYPE*)(Context*, UINT, UINT, ID3D11ShaderResourceView* const*);
        auto& self = *installed;
        if (renderer == self.context && self.guard.Count())
        {
            if (GetCurrentThreadId() == self.renderThread)
            {
                HRESULT prepared = E_FAIL;
                try { prepared = self.guard.PrepareBinding(start, count, views); }
                catch (...) {}
                if (self.status.load(std::memory_order_relaxed) != prepared)
                    self.status.store(prepared, std::memory_order_relaxed);
                if (FAILED(prepared)) return;
            }
            else if (self.guard.TracksAny(count, views))
            {
                ++self.blockedThreadUses;
                self.status = E_ACCESSDENIED;
                return;
            }
        }
        reinterpret_cast<Set>(self.originals[Route][Stage])(renderer, start, count, views);
    }

    template<class Call>
    void Mutate(Context* renderer, ID3D11Resource* destination, ID3D11Resource* source, Call original)
    {
        if (renderer != context || inMutation || destination == TiledTextureUpload::restoring || !guard.Count())
        {
            original();
            return;
        }
        if (GetCurrentThreadId() != renderThread)
        {
            if (guard.Tracks(destination) || guard.Tracks(source))
            {
                ++blockedThreadUses;
                mutationStatus = E_ACCESSDENIED;
            }
            else
                original();
            return;
        }
        TiledTextureResidency* written = nullptr;
        HRESULT prepared = E_FAIL;
        try
        {
            prepared = guard.PrepareMutation(destination, source, written);
        }
        catch (...) {}
        if (prepared == S_FALSE)
        {
            original();
            return;
        }
        ++mutations;
        mutationStatus = prepared;
        if (FAILED(prepared)) return;
        inMutation = true;
        original();
        inMutation = false;
        if (written) written->MarkWritten();
    }

    template<size_t Route>
    static void STDMETHODCALLTYPE OnCopy(Context* renderer, ID3D11Resource* destination, ID3D11Resource* source)
    {
        using Copy = void (STDMETHODCALLTYPE*)(Context*, ID3D11Resource*, ID3D11Resource*);
        auto& self = *installed;
        self.Mutate(renderer, destination, source, [&] {
            reinterpret_cast<Copy>(self.originals[Route][CopyResource])(renderer, destination, source);
        });
    }

    template<size_t Route, size_t Method, class Receiver, class... Flags>
    static void STDMETHODCALLTYPE OnCopyRegion(Receiver* renderer, ID3D11Resource* destination, UINT dstMip,
        UINT x, UINT y, UINT z, ID3D11Resource* source, UINT srcMip, const D3D11_BOX* box, Flags... flags)
    {
        using Copy = void (STDMETHODCALLTYPE*)(Receiver*, ID3D11Resource*, UINT, UINT, UINT, UINT,
            ID3D11Resource*, UINT, const D3D11_BOX*, Flags...);
        auto& self = *installed;
        self.Mutate(renderer, destination, source, [&] {
            reinterpret_cast<Copy>(self.originals[Route][Method])(
                renderer, destination, dstMip, x, y, z, source, srcMip, box, flags...);
        });
    }

    template<size_t Route, size_t Method, class Receiver, class... Flags>
    static void STDMETHODCALLTYPE OnUpdate(Receiver* renderer, ID3D11Resource* destination, UINT mip,
        const D3D11_BOX* box, const void* bytes, UINT rowPitch, UINT depthPitch, Flags... flags)
    {
        using Write = void (STDMETHODCALLTYPE*)(Receiver*, ID3D11Resource*, UINT, const D3D11_BOX*,
            const void*, UINT, UINT, Flags...);
        auto& self = *installed;
        self.Mutate(renderer, destination, nullptr, [&] {
            reinterpret_cast<Write>(self.originals[Route][Method])(
                renderer, destination, mip, box, bytes, rowPitch, depthPitch, flags...);
        });
    }

    template<size_t Route>
    static void STDMETHODCALLTYPE OnResolve(Context* renderer, ID3D11Resource* destination, UINT dstMip,
        ID3D11Resource* source, UINT srcMip, DXGI_FORMAT format)
    {
        using ResolveResource = void (STDMETHODCALLTYPE*)(Context*, ID3D11Resource*, UINT,
            ID3D11Resource*, UINT, DXGI_FORMAT);
        auto& self = *installed;
        self.Mutate(renderer, destination, source, [&] {
            reinterpret_cast<ResolveResource>(self.originals[Route][Resolve])(
                renderer, destination, dstMip, source, srcMip, format);
        });
    }

    template<size_t Route>
    static void STDMETHODCALLTYPE OnExecute(Context* renderer, ID3D11CommandList* list, BOOL restore)
    {
        using Submit = void (STDMETHODCALLTYPE*)(Context*, ID3D11CommandList*, BOOL);
        auto& self = *installed;
        if (renderer == self.context && self.beforeExecute)
        {
            self.mutationStatus = E_ACCESSDENIED;
            if (GetCurrentThreadId() == self.renderThread)
            {
                try { self.mutationStatus = self.beforeExecute(); }
                catch (...) { self.mutationStatus = E_FAIL; }
            }
            if (FAILED(self.mutationStatus)) return;
        }
        reinterpret_cast<Submit>(self.originals[Route][Execute])(renderer, list, restore);
    }

    template<size_t Route>
    static Routes Callbacks()
    {
        return {reinterpret_cast<void*>(OnSet<Route, VS>), reinterpret_cast<void*>(OnSet<Route, HS>),
            reinterpret_cast<void*>(OnSet<Route, DS>), reinterpret_cast<void*>(OnSet<Route, GS>),
            reinterpret_cast<void*>(OnSet<Route, PS>), reinterpret_cast<void*>(OnSet<Route, CS>),
            reinterpret_cast<void*>(OnCopy<Route>), reinterpret_cast<void*>(OnCopyRegion<Route, CopyRegion, Context>),
            reinterpret_cast<void*>(OnCopyRegion<Route, CopyRegion1, Context1, UINT>),
            reinterpret_cast<void*>(OnUpdate<Route, Update, Context>),
            reinterpret_cast<void*>(OnUpdate<Route, Update1, Context1, UINT>),
            reinterpret_cast<void*>(OnResolve<Route>), reinterpret_cast<void*>(OnExecute<Route>)};
    }

    void Remove() noexcept
    {
        for (const auto& route : targets)
            for (auto* target : route) if (target) MH_DisableHook(target);
        for (const auto& route : targets)
            for (auto* target : route) if (target) MH_RemoveHook(target);
        installed = nullptr;
    }

public:
    TiledTextureReadDetour(Context* renderer, TiledTextureReadGuard& registry, const Routes& alternate,
        std::function<HRESULT()> prepareCommandList = {})
        : TiledTextureReadDetour(renderer, registry, RouteTables{Inspect(renderer), alternate},
                                std::move(prepareCommandList)) {}

    TiledTextureReadDetour(Context* renderer, TiledTextureReadGuard& registry, const RouteTables& methods,
        std::function<HRESULT()> prepareCommandList = {})
        : context(renderer), guard(registry), beforeExecute(std::move(prepareCommandList))
    {
        if (!context || installed) throw std::invalid_argument("Invalid texture context detour");
        const auto init = MH_Initialize();
        if (init != MH_OK && init != MH_ERROR_ALREADY_INITIALIZED)
            throw std::runtime_error("Initialize context detour");
        const RouteTables callbacks{Callbacks<0>(), Callbacks<1>(), Callbacks<2>(), Callbacks<3>()};
        try
        {
            for (size_t route = 0; route < methods.size(); ++route)
            {
                for (size_t method = 0; method < Operations; ++method)
                {
                    const auto target = methods[route][method];
                    if (!target || std::any_of(targets.begin(), targets.begin() + route,
                        [=](const Routes& previous) { return previous[method] == target; })) continue;
                    if (MH_CreateHook(target, callbacks[route][method], &originals[route][method]) != MH_OK)
                        throw std::runtime_error("Create texture context detour");
                    targets[route][method] = target;
                }
            }
            installed = this;
            for (const auto& route : targets)
                for (auto* target : route)
                    if (target && MH_EnableHook(target) != MH_OK)
                        throw std::runtime_error("Enable texture context detour");
        }
        catch (...)
        {
            Remove();
            throw;
        }
    }

    TiledTextureReadDetour(const TiledTextureReadDetour&) = delete;
    TiledTextureReadDetour& operator=(const TiledTextureReadDetour&) = delete;
    ~TiledTextureReadDetour() { Remove(); }
    HRESULT LastStatus() const { return status.load(); }
    HRESULT LastMutationStatus() const { return mutationStatus.load(); }
    void SetRendererThread(DWORD id) { renderThread = id; }
    unsigned MutationCalls() const { return mutations.load(); }
    unsigned BlockedThreadUses() const { return blockedThreadUses.load(); }
    UINT UnguardedRoutes() const
    {
        const auto active = Inspect(context);
        UINT missing = 0;
        for (size_t i = 0; i < active.size(); ++i)
            if (!active[i] || std::none_of(targets.begin(), targets.end(),
                [=, &active](const Routes& known) { return known[i] == active[i]; })) missing |= 1u << i;
        return missing;
    }

    bool RoutesAreGuarded() const { return UnguardedRoutes() == 0; }
};
