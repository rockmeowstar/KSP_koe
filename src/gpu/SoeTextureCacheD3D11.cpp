#define NOMINMAX
#include "NativeTextureCatalog.h"
#include "TiledAssetCreationDetour.h"
#include "TiledTextureEviction.h"
#include "OrbitTextureRetirement.h"
#include "TiledTextureReadDetour.h"
#include "TextureSnapshotJobs.h"
#include <dxgi1_4.h>

namespace
{
using Microsoft::WRL::ComPtr;

struct Readback
{
    ComPtr<ID3D11Resource> texture;
    ComPtr<ID3D11Texture2D> staging;
    D3D11_TEXTURE2D_DESC original;
};

struct Runtime
{
    NativeTextureCatalog catalog;
    std::unique_ptr<NativeTextureCatalog> workerCatalog, bootCatalog;
    std::shared_ptr<PackedMipArchive> archive;
    std::shared_ptr<ColdAdmissionPhase> coldPhase, bootPhase;
    ComPtr<ID3D11Device> base;
    ComPtr<ID3D11Device2> device;
    ComPtr<ID3D11DeviceContext2> context;
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
    ComPtr<ID3D11Multithread> contextProtection;
    bool protectionWasEnabled = false;
#endif
    std::shared_ptr<TiledTextureReadGuard> registry;
    std::unique_ptr<TiledTextureEviction> eviction;
    OrbitTextureRetirement orbitRetirement;
    std::unique_ptr<TiledTextureReadDetour> reads;
    std::unique_ptr<TiledTextureAdmission> admission;
    std::unique_ptr<TiledAssetCreationDetour> creation;
    std::vector<ComPtr<ID3D11Resource>> collected;
    std::mutex workerLock;
    std::vector<ComPtr<ID3D11Resource>> coldWorkers;
    std::atomic<HRESULT> status{E_PENDING}, trimStatus{E_PENDING};
    std::atomic<UINT> admitted{0}, released{0}, commandFallbacks{0};
    std::atomic<UINT> shapes{0}, digests{0}, missingRoutes{0};
    std::atomic<UINT> observedTables{0}, snapshotMillis{0};
    std::atomic<UINT> workerDigests{0}, workerAccepted{0};
    std::atomic<UINT> bootDigests{0}, bootAccepted{0};
    std::atomic<UINT> alphaReleased{0};
    std::atomic<HRESULT> driverTrimStatus{E_PENDING};
    std::atomic<LONG> driverTrimBeforeMiB{-1}, driverTrimAfterMiB{-1};
    std::atomic<HRESULT> flightTrimStatus{E_PENDING};
    std::atomic<LONG> flightTrimBeforeMiB{-1}, flightTrimAfterMiB{-1};
    std::atomic<UINT> flightReevicted{0};
    TiledTextureReadDetour::RouteTables routes{};
    size_t routeCount = 0;
    bool routeOverflow = false;
    std::atomic<bool> closed{false};
    std::atomic<bool> bootStage{false};
    const bool exactRenderer;

    Runtime(ID3D11Device* source, const wchar_t* exact, const wchar_t* scratch,
        const wchar_t* worker, const wchar_t* startup, bool exactRenderer)
        : catalog(exact), archive(std::make_shared<PackedMipArchive>(scratch)), base(source),
          exactRenderer(exactRenderer)
    {
        if (worker && *worker)
        {
            workerCatalog = std::make_unique<NativeTextureCatalog>(worker);
            coldPhase = std::make_shared<ColdAdmissionPhase>();
        }
        if (startup && *startup)
        {
            bootCatalog = std::make_unique<NativeTextureCatalog>(startup);
            bootPhase = std::make_shared<ColdAdmissionPhase>();
            bootStage = true;
        }
        if (!base || FAILED(base.As(&device))) throw std::invalid_argument("D3D11.2 device unavailable");
        D3D11_FEATURE_DATA_D3D11_OPTIONS1 options{};
        if (FAILED(device->CheckFeatureSupport(D3D11_FEATURE_D3D11_OPTIONS1, &options, sizeof(options))) ||
            options.TiledResourcesTier < D3D11_TILED_RESOURCES_TIER_2)
            throw std::invalid_argument("Tier 2 texture mappings unavailable");
        device->GetImmediateContext2(&context);
        if (!context) throw std::invalid_argument("Missing immediate context");
    }

    void ObserveRoutes(const TiledTextureReadDetour::Routes& table)
    {
        if (std::find(routes.begin(), routes.begin() + routeCount, table) != routes.begin() + routeCount) return;
        if (routeCount == routes.size())
        {
            routeOverflow = true;
            return;
        }
        routes[routeCount++] = table;
        observedTables = static_cast<UINT>(routeCount);
    }

    HRESULT RestoreColdWorkers()
    {
        if (bootPhase && !bootPhase->Seal()) return E_PENDING;
        if (!bootStage && coldPhase && !coldPhase->Seal()) return E_PENDING;
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
        std::vector<ComPtr<ID3D11Resource>> workers;
        {
            std::lock_guard lock(workerLock);
            workers.swap(coldWorkers);
        }
        for (const auto& resource : workers)
        {
            const auto result = registry->PrepareResource(resource.Get());
            if (FAILED(result))
            {
                std::lock_guard lock(workerLock);
                coldWorkers.swap(workers);
                return result;
            }
        }
#else
        std::lock_guard lock(workerLock);
        for (const auto& resource : coldWorkers)
        {
            const auto status = registry->PrepareResource(resource.Get());
            if (FAILED(status)) return status;
        }
        coldWorkers.clear();
#endif
        return S_OK;
    }

    void GuardReads()
    {
        reads = std::make_unique<TiledTextureReadDetour>(context.Get(), *registry, routes, [this] {
            ++commandFallbacks;
            const auto ready = RestoreColdWorkers();
            return FAILED(ready) ? ready : eviction->PrepareCommandList();
        });
    }

    HRESULT Install()
    {
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
        const auto query = context.As(&contextProtection);
        if (FAILED(query)) return query;
        protectionWasEnabled = contextProtection->SetMultithreadProtected(TRUE) != FALSE;
        if (!contextProtection->GetMultithreadProtected()) return E_ACCESSDENIED;
#endif
        registry = std::make_shared<TiledTextureReadGuard>(context.Get());
        eviction = std::make_unique<TiledTextureEviction>(*registry, device.Get());
        context->Flush();
        ObserveRoutes(TiledTextureReadDetour::Inspect(context.Get()));
        TiledTextureReadDetour::Routes active{};
        const auto probed = TiledTextureReadDetour::InspectAfterUpload(device.Get(), context.Get(), active);
        if (FAILED(probed)) return probed;
        ObserveRoutes(active);
        if (workerCatalog || bootCatalog)
        {
            GuardReads();
            if (!reads->RoutesAreGuarded()) return E_UNEXPECTED;
        }
        admission = std::make_unique<TiledTextureAdmission>(registry, archive, device.Get(), context.Get(),
            nullptr, coldPhase, bootPhase);
        using Load = TiledTextureAdmission::Load;
        creation = std::make_unique<TiledAssetCreationDetour>(base.Get(), *admission,
            [this](const auto& desc, const auto* initial, bool renderer) -> std::optional<Load> {
                if (closed) return std::nullopt;
                if (bootStage)
                {
                    if (!bootCatalog->Matches(desc, initial)) return std::nullopt;
                    ++bootDigests;
                    return Load::OnReadAtBoot;
                }
                if (!renderer)
                {
                    if (!workerCatalog || !workerCatalog->Matches(desc, initial)) return std::nullopt;
                    ++workerDigests;
                    return Load::OnRead;
                }
                if (routeOverflow || !catalog.HasShape(desc)) return std::nullopt;
                if (exactRenderer && !catalog.Matches(desc, initial)) return std::nullopt;
                ++shapes;
                ObserveRoutes(TiledTextureReadDetour::Inspect(context.Get()));
                return routeOverflow ? std::nullopt : std::optional<Load>(Load::BeforeSnapshot);
            }, [this](ID3D11Texture2D* texture, Load mode) {
                if (TiledTextureAdmission::IsCold(mode))
                {
                    std::lock_guard lock(workerLock);
                    coldWorkers.emplace_back(static_cast<ID3D11Resource*>(texture));
                    if (mode == Load::OnReadAtBoot) ++bootAccepted;
                    else ++workerAccepted;
                    return;
                }
                collected.emplace_back(static_cast<ID3D11Resource*>(texture));
                ++admitted;
            });
        if (bootStage) creation->SetRendererThread(0);
        return S_OK;
    }

    void EnterRenderer()
    {
        if (!bootStage || !bootPhase->Seal()) return;
        const auto renderer = GetCurrentThreadId();
        reads->SetRendererThread(renderer);
        creation->SetRendererThread(renderer);
        bootStage = false;
    }

    void SnapshotBatch(const std::vector<Readback>& pending, TextureSnapshotJobs& jobs)
    {
        for (const auto& read : pending)
        {
            const auto layout = TiledTextureUpload::StorageLayout(read.original.Format);
            size_t bytes = 0;
            for (UINT mip = 0; mip < read.original.MipLevels; ++mip)
                bytes += size_t(layout.Units(read.original.Width >> mip)) * layout.bytes *
                    layout.Units(read.original.Height >> mip);
            TextureSnapshotJobs::Snapshot snapshot{read.texture.Get(), read.original, std::vector<char>(bytes)};
            size_t filled = 0;
            for (UINT mip = 0; mip < read.original.MipLevels; ++mip)
            {
                D3D11_MAPPED_SUBRESOURCE data{};
                if (FAILED(context->Map(read.staging.Get(), mip, D3D11_MAP_READ, 0, &data))) break;
                const auto pitch = layout.Units(read.original.Width >> mip) * layout.bytes;
                const auto rows = layout.Units(read.original.Height >> mip);
                const auto* source = static_cast<const char*>(data.pData);
                const bool valid = source && data.RowPitch >= pitch;
                if (valid)
                {
                    auto* destination = snapshot.bytes.data() + filled;
                    if (data.RowPitch == pitch)
                        std::memcpy(destination, source, size_t(rows) * pitch);
                    else
                        for (UINT row = 0; row < rows; ++row)
                            std::memcpy(destination + size_t(row) * pitch, source + size_t(row) * data.RowPitch, pitch);
                    filled += size_t(rows) * pitch;
                }
                context->Unmap(read.staging.Get(), mip);
                if (!valid) break;
            }
            if (filled == bytes && bytes) jobs.Submit(std::move(snapshot));
            ObserveRoutes(TiledTextureReadDetour::Inspect(context.Get()));
        }
    }

    HRESULT Trim()
    {
        if (status != S_OK || trimStatus != E_PENDING || bootStage) return E_UNEXPECTED;
        closed = true;
        if (coldPhase && !coldPhase->TrySeal()) return E_PENDING;
        if (routeOverflow || collected.empty())
        {
            collected.clear();
            RestoreColdWorkers();
            return S_FALSE;
        }
        std::vector<ID3D11Resource*> selected;
        selected.reserve(collected.size());
        std::vector<ID3D11Resource*> alpha;
        TextureSnapshotJobs jobs(catalog, *archive, collected.size());
        std::vector<Readback> queue;
        size_t queueTiles = 0;
        for (const auto& resource : collected)
        {
            ComPtr<ID3D11Texture2D> texture;
            if (FAILED(resource.As(&texture))) continue;
            UINT tiles = 0;
            device->GetResourceTiling(resource.Get(), &tiles, nullptr, nullptr, nullptr, 0, nullptr);
            if (!tiles) continue;
            if (queueTiles + tiles > 512 && !queue.empty())
            {
                SnapshotBatch(queue, jobs);
                queue.clear();
                queueTiles = 0;
            }
            Readback snapshot{};
            snapshot.texture = resource;
            texture->GetDesc(&snapshot.original);
            snapshot.original.MiscFlags = 0;
            auto staging = snapshot.original;
            staging.Usage = D3D11_USAGE_STAGING;
            staging.BindFlags = 0;
            staging.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
            if (FAILED(device->CreateTexture2D(&staging, nullptr, &snapshot.staging))) continue;
            context->CopyResource(snapshot.staging.Get(), texture.Get());
            ObserveRoutes(TiledTextureReadDetour::Inspect(context.Get()));
            queue.push_back(std::move(snapshot));
            queueTiles += tiles;
        }
        SnapshotBatch(queue, jobs);
        queue.clear();
        for (auto& record : jobs.Finish())
        {
            if (TiledTextureAdmission::AdoptSnapshot(record.texture, std::move(record.image)))
            {
                selected.push_back(record.texture);
                if (record.format == DXGI_FORMAT_A8_UNORM) alpha.push_back(record.texture);
                ++digests;
            }
        }
        archive->Finish();
        if (routeOverflow || selected.empty())
        {
            collected.clear();
            RestoreColdWorkers();
            return S_FALSE;
        }
        ObserveRoutes(TiledTextureReadDetour::Inspect(context.Get()));
        if (!reads) GuardReads();
        missingRoutes = reads->UnguardedRoutes();
        if (missingRoutes)
        {
            RestoreColdWorkers();
            collected.clear();
            return E_UNEXPECTED;
        }
        released = static_cast<UINT>(eviction->Trim(selected.data(), selected.size()));
        alphaReleased = static_cast<UINT>(std::count_if(alpha.begin(), alpha.end(), [](ID3D11Resource* texture) {
            const auto state = TiledTextureAdmission::Find(texture);
            return state && !state->Ready();
        }));
        collected.clear();
        return S_OK;
    }

    void OnFailure(bool trim)
    {
        if (trim)
        {
            collected.clear();
            trimStatus = E_FAIL;
        }
        else
        {
            creation.reset();
            reads.reset();
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
            if (contextProtection) contextProtection->SetMultithreadProtected(protectionWasEnabled);
#endif
            status = E_FAIL;
        }
    }

    HRESULT TrimDriver(std::atomic<LONG>& beforeMiB, std::atomic<LONG>& afterMiB)
    {
        ComPtr<IDXGIDevice3> dxgi;
        auto result = device.As(&dxgi);
        if (FAILED(result)) return result;
        ComPtr<IDXGIAdapter> baseAdapter;
        ComPtr<IDXGIAdapter3> adapter;
        if (SUCCEEDED(dxgi->GetAdapter(&baseAdapter))) baseAdapter.As(&adapter);
        const auto localMiB = [&] {
            DXGI_QUERY_VIDEO_MEMORY_INFO info{};
            return adapter && SUCCEEDED(adapter->QueryVideoMemoryInfo(0, DXGI_MEMORY_SEGMENT_GROUP_LOCAL, &info))
                ? static_cast<LONG>(info.CurrentUsage >> 20) : -1L;
        };
        // The transition owns the cache staging objects and has released them.
        // Keep Unity's immediate context bindings and state intact.
        context->Flush();
        beforeMiB = localMiB();
        dxgi->Trim();
        afterMiB = localMiB();
        return device->GetDeviceRemovedReason();
    }

    size_t RetrimFlightTextures()
    {
        std::vector<ComPtr<ID3D11Resource>> workers;
        {
            std::lock_guard lock(workerLock);
            workers = coldWorkers;
        }
        return eviction->RetrimRestored(workers);
    }

    void ReleaseRestoredTextureReferences()
    {
        eviction->ReleaseReadyReferences();
        std::lock_guard lock(workerLock);
        coldWorkers.erase(std::remove_if(coldWorkers.begin(), coldWorkers.end(),
            [](const ComPtr<ID3D11Resource>& item) {
                const auto* state = TiledTextureAdmission::Find(item.Get());
                return !state || state->Ready();
            }), coldWorkers.end());
    }
};

// The experimental runtime belongs to the process and remains installed across
// scene reloads. The archive handle is delete-on-close, including process exit.
std::atomic<Runtime*> runtime{nullptr};

void __stdcall RenderEvent(int operation)
{
    auto* value = runtime.load(std::memory_order_acquire);
    if (!value) return;
    try
    {
        if (operation == 0 && value->status == E_PENDING)
        {
            const auto installed = value->Install();
            if (FAILED(installed)) value->OnFailure(false);
            value->status = installed;
        }
        else if (operation == 0 && value->status == S_OK) value->EnterRenderer();
        else if ((operation == 1 || operation == 2) && value->trimStatus == E_PENDING)
        {
            const auto start = GetTickCount64();
            const auto trimmed = value->Trim();
            if (operation == 2 && trimmed == S_OK)
                value->driverTrimStatus = value->TrimDriver(value->driverTrimBeforeMiB, value->driverTrimAfterMiB);
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
            if (SUCCEEDED(trimmed)) value->registry->EnableViewCache();
#endif
            value->snapshotMillis = static_cast<UINT>(GetTickCount64() - start);
            value->trimStatus = trimmed;
        }
        else if ((operation == 3 || operation == 4) && value->trimStatus == S_OK && value->flightTrimStatus == E_PENDING)
        {
            if (operation == 4)
                value->flightReevicted = static_cast<UINT>(value->RetrimFlightTextures());
            value->flightTrimStatus = value->TrimDriver(value->flightTrimBeforeMiB, value->flightTrimAfterMiB);
        }
        else if (operation == 5 && value->trimStatus == S_OK && value->eviction)
            value->orbitRetirement.Render(value->device.Get(), value->context.Get(), *value->eviction);
        else if (operation == 6 && value->trimStatus == S_OK && value->flightTrimStatus != E_PENDING && value->eviction)
            value->ReleaseRestoredTextureReferences();
    }
    catch (...)
    {
        if (operation == 3 || operation == 4) value->flightTrimStatus = E_FAIL;
        else if (operation != 5 && operation != 6 && (operation != 0 || value->status != S_OK))
            value->OnFailure(operation == 1 || operation == 2);
    }
}
}

static HRESULT PrepareCache(ID3D11Device* source, const wchar_t* catalog, const wchar_t* archive,
    const wchar_t* worker, const wchar_t* startup = nullptr, bool exactRenderer = false)
{
    if (!source || !catalog || !archive || runtime.load()) return E_INVALIDARG;
    try
    {
        auto prepared = std::make_unique<Runtime>(source, catalog, archive, worker, startup, exactRenderer);
        if (startup)
        {
            const auto installed = prepared->Install();
            if (FAILED(installed)) return installed;
            prepared->status = installed;
        }
        Runtime* empty = nullptr;
        if (!runtime.compare_exchange_strong(empty, prepared.get())) return E_UNEXPECTED;
        prepared.release();
        return S_OK;
    }
    catch (const std::bad_alloc&) { return E_OUTOFMEMORY; }
    catch (...) { return E_FAIL; }
}

static HRESULT PrepareFromTexture(ID3D11Resource* source, const wchar_t* catalog, const wchar_t* archive,
    const wchar_t* worker, bool exactRenderer = false)
{
    if (!source) return E_POINTER;
    ComPtr<ID3D11Device> device;
    source->GetDevice(&device);
    return PrepareCache(device.Get(), catalog, archive, worker, nullptr, exactRenderer);
}

extern "C" __declspec(dllexport) HRESULT __cdecl SoePrepareStockTextureCache(
    ID3D11Resource* source, const wchar_t* catalog, const wchar_t* archive)
{
    return PrepareFromTexture(source, catalog, archive, nullptr);
}

extern "C" __declspec(dllexport) HRESULT __cdecl SoePrepareStockTextureCacheWithWorkerCatalog(
    ID3D11Resource* source, const wchar_t* catalog, const wchar_t* archive, const wchar_t* worker)
{
    return PrepareFromTexture(source, catalog, archive, worker);
}

#ifndef KOE_TEXTURE_CACHE_RELEASE_ABI
extern "C" __declspec(dllexport) HRESULT __cdecl SoePrepareExactStockTextureCache(
    ID3D11Resource* source, const wchar_t* catalog, const wchar_t* archive, const wchar_t* worker)
{
    return PrepareFromTexture(source, catalog, archive, worker, true);
}
#endif

extern "C" __declspec(dllexport) HRESULT __cdecl SoePrepareBootTextureCache(
    ID3D11Device* device, const wchar_t* catalog, const wchar_t* archive, const wchar_t* worker,
    const wchar_t* startup)
{
    return startup && *startup ? PrepareCache(device, catalog, archive, worker, startup) : E_INVALIDARG;
}

extern "C" __declspec(dllexport) HRESULT __cdecl SoeVerifyBootTextureCache(ID3D11Resource* texture)
{
    const auto* value = runtime.load(std::memory_order_acquire);
    if (!value || !value->bootCatalog || !texture) return E_INVALIDARG;
    ComPtr<ID3D11Device> device;
    texture->GetDevice(&device);
    return device.Get() == value->base.Get() ? S_OK : E_UNEXPECTED;
}

extern "C" __declspec(dllexport) void* __cdecl SoeStockTextureCacheEvent()
{
    return reinterpret_cast<void*>(RenderEvent);
}

extern "C" __declspec(dllexport) HRESULT __cdecl SoeQueueOrbitTextureRetirement(
    ID3D11Resource* const* textures, UINT count)
{
    auto* value = runtime.load(std::memory_order_acquire);
    if (!value || value->trimStatus != S_OK) return E_UNEXPECTED;
    try { return value->orbitRetirement.Queue(textures, count); }
    catch (...) { return E_OUTOFMEMORY; }
}

extern "C" __declspec(dllexport) void __cdecl SoeCancelOrbitTextureRetirement()
{
    auto* value = runtime.load(std::memory_order_acquire);
    if (value) value->orbitRetirement.Cancel();
}

extern "C" __declspec(dllexport) UINT64 __cdecl SoePrefetchOrbitTextures(
    ID3D11Resource* const* textures, UINT count)
{
    auto* value = runtime.load(std::memory_order_acquire);
    if (!value || value->trimStatus != S_OK || !textures || count > 4096) return 0;
    try
    {
        constexpr size_t budget = 128 * 1024 * 1024;
        size_t remaining = budget;
        std::vector<PackedMipArchive::Span> ranges;
        for (UINT i = 0; i < count; ++i)
            TiledTextureAdmission::AppendPrefetch(textures[i], ranges, remaining);
        value->archive->QueuePrefetch(std::move(ranges));
        return budget - remaining;
    }
    catch (...) { return 0; }
}

extern "C" __declspec(dllexport) HRESULT __cdecl SoeReadOrbitTextureRetirement(
    UINT* eligible, UINT* evicted, UINT64* bytes)
{
    auto* value = runtime.load(std::memory_order_acquire);
    if (!value || !eligible || !evicted || !bytes) return E_POINTER;
    return value->orbitRetirement.Read(*eligible, *evicted, *bytes);
}

extern "C" __declspec(dllexport) HRESULT __cdecl SoeReadStockTextureCache(LONG* statistics, UINT count)
{
    const auto* value = runtime.load(std::memory_order_acquire);
    if (!value || !statistics) return E_POINTER;
    if (count < 12) return E_INVALIDARG;
    const auto installed = value->status.load();
    const auto* creation = installed == S_OK ? value->creation.get() : nullptr;
    statistics[0] = installed;
    statistics[1] = value->trimStatus.load();
    statistics[2] = value->admitted.load();
    statistics[3] = value->released.load();
    statistics[4] = value->commandFallbacks.load();
    statistics[5] = creation ? creation->Received() : 0;
    statistics[6] = creation ? creation->Supported() : 0;
    statistics[7] = creation ? creation->OwningThread() : 0;
    statistics[8] = value->shapes.load();
    statistics[9] = value->digests.load();
    statistics[10] = value->missingRoutes.load();
    statistics[11] = creation ? creation->LastCreationFailure() : 0;
    if (count >= 14)
    {
        statistics[12] = value->observedTables.load();
        statistics[13] = value->snapshotMillis.load();
    }
    if (count >= 16)
    {
        statistics[14] = value->workerDigests.load();
        statistics[15] = value->workerAccepted.load();
    }
    if (count >= 17) statistics[16] = value->alphaReleased.load();
    if (count >= 20)
    {
        statistics[17] = value->driverTrimStatus.load();
        statistics[18] = value->driverTrimBeforeMiB.load();
        statistics[19] = value->driverTrimAfterMiB.load();
    }
    if (count >= 23)
    {
        statistics[20] = value->flightTrimStatus.load();
        statistics[21] = value->flightTrimBeforeMiB.load();
        statistics[22] = value->flightTrimAfterMiB.load();
    }
    if (count >= 24) statistics[23] = value->flightReevicted.load();
    if (count >= 26)
    {
        statistics[24] = value->bootDigests.load();
        statistics[25] = value->bootAccepted.load();
    }
    if (count >= 27)
        statistics[26] = installed == S_OK && value->bootCatalog ? value->reads->BlockedThreadUses() : 0;
    if (count >= 28) statistics[27] = value->archive->DirectRestores();
#if defined(KOE_RETOOLED_TEXTURE_CACHE)
    if (count >= 29) statistics[28] = installed == S_OK && value->protectionWasEnabled;
#endif
    return S_OK;
}

