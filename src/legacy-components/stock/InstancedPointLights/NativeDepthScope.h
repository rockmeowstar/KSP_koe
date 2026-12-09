#pragma once

#include "DepthNoOutputGate.h"

namespace FireflyDepth
{
struct Camera
{
    ComPtr<Context> context;
    ComPtr<ID3D11Resource> target;
    UINT uavSlots = 0;
};
static std::mutex cameraMutex;
static std::unordered_map<std::uintptr_t, Camera> cameras;
static std::uintptr_t nextId = 0;
static std::atomic<bool> registered{false}, enabled{true};
static std::atomic<unsigned long long> omitted{0}, started{0};
static thread_local Camera activeCamera;
static thread_local soefirefly::DepthNoOutputGate gate;
static thread_local std::uintptr_t activeId = 0;
static thread_local ID3D11DepthStencilState* lastState = nullptr;
static std::atomic<Context*> scopedContext{nullptr};
static std::atomic<bool> foreignContextCall{false};
static thread_local std::array<ID3D11Asynchronous*, 16> queries{};
static thread_local bool queryTrackingLost = false;

template<class T, unsigned Size>
static bool ReleaseAndRequireEmpty(T* (&items)[Size])
{
    bool result = true;
    for (auto* item : items)
        if (item)
        {
            item->Release();
            result = false;
        }
    return result;
}

static std::uintptr_t Identity(Context* context) { return reinterpret_cast<std::uintptr_t>(context); }
static bool Active(Context* context) { return activeId && activeCamera.context.Get() == context; }

static void RenderThreadOnly(Context* context)
{
    if (!Active(context) && scopedContext.load(std::memory_order_acquire) == context)
        foreignContextCall.store(true, std::memory_order_release);
}

static bool CanOmit(Context* context)
{
    if (!registered.load(std::memory_order_relaxed)) return false;
    RenderThreadOnly(context);
    return Active(context) && enabled.load(std::memory_order_relaxed) &&
        !foreignContextCall.load(std::memory_order_acquire) && gate.CanOmit(Identity(context));
}

static bool MatchesTarget(ID3D11DepthStencilView* view)
{
    if (!view) return false;
    ComPtr<ID3D11Resource> resource;
    view->GetResource(&resource);
    return resource.Get() == activeCamera.target.Get();
}

static void Targets(Context* context, UINT count, ID3D11DepthStencilView* view)
{
    if (!Active(context)) return;
    // A bind with zero RTVs leaves only the depth-stencil view at the output.
    gate.Targets(Identity(context), count == 0 && MatchesTarget(view), count == 0);
}

static void DepthStencil(Context* context, ID3D11DepthStencilState* state)
{
    if (!Active(context) || state == lastState) return;
    D3D11_DEPTH_STENCIL_DESC desc{};
    // Null denotes the default D3D11 state, which writes depth.
    if (state) state->GetDesc(&desc);
    gate.DepthStencil(Identity(context), state != nullptr,
        desc.DepthEnable && desc.DepthWriteMask != D3D11_DEPTH_WRITE_MASK_ZERO, desc.StencilEnable != FALSE);
    lastState = state;
}

static void Unknown(Context* context)
{
    if (!Active(context)) return;
    gate.UntrackedEffects(Identity(context));
    lastState = nullptr;
}

static void BeginQuery(Context* context, ID3D11Asynchronous* async)
{
    if (!async) { Unknown(context); return; }
    ComPtr<ID3D11Query> query;
    if (SUCCEEDED(async->QueryInterface(IID_PPV_ARGS(&query))))
    {
        D3D11_QUERY_DESC desc{};
        query->GetDesc(&desc);
        if (desc.Query == D3D11_QUERY_TIMESTAMP_DISJOINT)
            return; // GPU clock disjoint queries cannot observe omissions.
    }
    for (auto& entry : queries)
        if (!entry)
        {
            entry = async;
            Unknown(context);
            return;
        }
    queryTrackingLost = true;
    Unknown(context);
}

static void EndQuery(ID3D11Asynchronous* async)
{
    if (!async) return;
    for (auto& entry : queries)
        if (entry == async)
        {
            entry = nullptr;
            return;
        }
}

static bool StateHasNoSideEffects(Context* context, UINT uavSlots, ID3D11DepthStencilView** depth,
                                  bool& colorFree)
{
    ID3D11RenderTargetView* colors[D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT]{};
    ID3D11UnorderedAccessView* uavs[D3D11_1_UAV_SLOT_COUNT]{};
    ID3D11Buffer* stream[D3D11_SO_BUFFER_SLOT_COUNT]{};
    ComPtr<ID3D11Predicate> predicate;
    BOOL predicateValue = FALSE;
    context->OMGetRenderTargets(D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT, colors, depth);
    context->OMGetRenderTargetsAndUnorderedAccessViews(0, nullptr, nullptr, 0, uavSlots, uavs);
    context->SOGetTargets(D3D11_SO_BUFFER_SLOT_COUNT, stream);
    context->GetPredication(&predicate, &predicateValue);
    colorFree = ReleaseAndRequireEmpty(colors);
    const bool noUav = ReleaseAndRequireEmpty(uavs);
    const bool noStream = ReleaseAndRequireEmpty(stream);
    return noUav && noStream && !predicate && !queryTrackingLost &&
        std::none_of(queries.begin(), queries.end(), [](const auto* entry) { return entry != nullptr; });
}

static void Close()
{
    scopedContext.store(nullptr, std::memory_order_release);
    gate.End(Identity(activeCamera.context.Get()));
    activeId = 0;
    activeCamera = Camera{};
    lastState = nullptr;
}

static void __stdcall RenderEvent(int event, void* token)
{
    auto id = reinterpret_cast<std::uintptr_t>(token);
    if (event == 1)
    {
        if (id == activeId) Close();
        return;
    }
    if (event != 0 || !enabled.load(std::memory_order_relaxed))
        return;
    if (activeId)
    {
        Unknown(activeCamera.context.Get());
        return;
    }
    {
        std::lock_guard<std::mutex> lock(cameraMutex);
        auto match = cameras.find(id);
        if (match == cameras.end() || scopedContext.load(std::memory_order_acquire)) return;
        activeCamera = match->second;
        foreignContextCall.store(false, std::memory_order_relaxed);
        scopedContext.store(activeCamera.context.Get(), std::memory_order_release);
    }
    auto* context = activeCamera.context.Get();
    Barrier(context);
    ComPtr<ID3D11DepthStencilView> depth;
    bool colorFree = false;
    const bool noEffects = StateHasNoSideEffects(context, activeCamera.uavSlots, depth.GetAddressOf(), colorFree);
    ComPtr<ID3D11DepthStencilState> state;
    UINT stencilRef = 0;
    context->OMGetDepthStencilState(&state, &stencilRef);
    gate.Begin(Identity(context), noEffects);
    activeId = id;
    gate.Targets(Identity(context), colorFree && MatchesTarget(depth.Get()), colorFree);
    DepthStencil(context, state.Get());
    ++started;
}
}

extern "C" __declspec(dllexport) void* RegisterFireflyDepthCamera(ID3D11Resource* target)
{
    if (!target || !initialized.load()) return nullptr;
    ComPtr<ID3D11Texture2D> depth;
    if (FAILED(target->QueryInterface(IID_PPV_ARGS(&depth)))) return nullptr;
    D3D11_TEXTURE2D_DESC info{};
    depth->GetDesc(&info);
    if ((info.Format != DXGI_FORMAT_R16_TYPELESS && info.Format != DXGI_FORMAT_D16_UNORM) ||
        !(info.BindFlags & D3D11_BIND_DEPTH_STENCIL) || info.SampleDesc.Count != 1 || info.ArraySize != 1)
        return nullptr;
    ComPtr<ID3D11Device> device;
    target->GetDevice(&device);
    ComPtr<ID3D11DeviceContext> context;
    device->GetImmediateContext(&context);
    FireflyDepth::Camera camera;
    if (!context || FAILED(context.As(&camera.context)) || !UsesDepthHooks(camera.context.Get()))
        return nullptr;
    camera.target = target;
    camera.uavSlots = device->GetFeatureLevel() >= D3D_FEATURE_LEVEL_11_1 ?
        D3D11_1_UAV_SLOT_COUNT : D3D11_PS_CS_UAV_REGISTER_COUNT;
    try
    {
        std::lock_guard<std::mutex> lock(FireflyDepth::cameraMutex);
        const auto id = ++FireflyDepth::nextId;
        FireflyDepth::cameras.emplace(id, std::move(camera));
        FireflyDepth::registered.store(true, std::memory_order_release);
        return reinterpret_cast<void*>(id);
    }
    catch (...) { return nullptr; }
}

extern "C" __declspec(dllexport) void UnregisterFireflyDepthCamera(void* token)
{
    std::lock_guard<std::mutex> lock(FireflyDepth::cameraMutex);
    FireflyDepth::cameras.erase(reinterpret_cast<std::uintptr_t>(token));
    FireflyDepth::registered.store(!FireflyDepth::cameras.empty(), std::memory_order_release);
}

extern "C" __declspec(dllexport) void* GetFireflyDepthRenderEvent()
{
    return reinterpret_cast<void*>(FireflyDepth::RenderEvent);
}

extern "C" __declspec(dllexport) unsigned long long CountFireflyDepthOmissions()
{
    return FireflyDepth::omitted.load(std::memory_order_relaxed);
}

extern "C" __declspec(dllexport) unsigned long long CountFireflyDepthScopes()
{
    return FireflyDepth::started.load(std::memory_order_relaxed);
}

#ifndef SOE_FIREFLY_NO_AUDIT
extern "C" __declspec(dllexport) void SetFireflyDepthFilterEnabled(int enabled)
{
    FireflyDepth::enabled.store(enabled != 0, std::memory_order_release);
}

static void __stdcall ToggleFireflyDepthFilter(int enabled)
{
    SetFireflyDepthFilterEnabled(enabled);
}

extern "C" __declspec(dllexport) void* GetFireflyDepthToggleEvent()
{
    return reinterpret_cast<void*>(ToggleFireflyDepthFilter);
}
#endif
