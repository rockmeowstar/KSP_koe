#include "SharedTextureTiles.h"
#include <atomic>
#include <filesystem>
#include <fstream>
#include <memory>
#include <thread>
#include "SharedTextureParityBytecode.h"

using namespace shared_tiles;

namespace
{
struct Parity
{
    ComPtr<ID3D11ComputeShader> shader;
    ComPtr<ID3D11ShaderResourceView> source, tiled;
    ComPtr<ID3D11UnorderedAccessView> output;
    ComPtr<ID3D11Buffer> verdict, selection;
    UINT level = 0, startRow = 0;
};

struct Request
{
    std::atomic<unsigned> references{1};
    std::atomic<int> status{0};
    HRESULT failure = S_OK;
    std::filesystem::path plan, cache;
    TextureLayout layout;
    Mapping mapping;
    ComPtr<ID3D11Texture2D> original, replacement;
    ComPtr<ID3D11Texture2D> pendingSource;
    ComPtr<ID3D11Query> snapshotReady;
    ComPtr<ID3D11DeviceContext2> renderer;
    ComPtr<ID3D11Buffer> pool, readback;
    Parity parity;
    UINT originalTiles = 0, physicalTiles = 0;

    void release() { if (--references == 0) delete this; }
};

struct CapturedMip
{
    std::vector<char> bytes;
    UINT pitch;
};

void beginCompare(ID3D11Device2* device, Request& request, D3D11_TEXTURE2D_DESC desc)
{
    auto& parity = request.parity;
    check(device->CreateComputeShader(KoeCompareTiles, sizeof(KoeCompareTiles), nullptr, &parity.shader));
    D3D11_SHADER_RESOURCE_VIEW_DESC viewSpec{};
    viewSpec.Format = desc.Format == DXGI_FORMAT_R8G8B8A8_TYPELESS ? DXGI_FORMAT_R8G8B8A8_UNORM : desc.Format;
    viewSpec.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
    viewSpec.Texture2D.MipLevels = desc.MipLevels;
    check(device->CreateShaderResourceView(request.original.Get(), &viewSpec, &parity.source));
    check(device->CreateShaderResourceView(request.replacement.Get(), &viewSpec, &parity.tiled));

    D3D11_BUFFER_DESC bufferSpec{};
    bufferSpec.ByteWidth = sizeof(UINT);
    bufferSpec.Usage = D3D11_USAGE_DEFAULT;
    bufferSpec.BindFlags = D3D11_BIND_UNORDERED_ACCESS;
    const UINT initialResult = 0;
    const D3D11_SUBRESOURCE_DATA initial{&initialResult, 0, 0};
    check(device->CreateBuffer(&bufferSpec, &initial, &parity.verdict));
    D3D11_UNORDERED_ACCESS_VIEW_DESC outputSpec{};
    outputSpec.Format = DXGI_FORMAT_R32_UINT;
    outputSpec.ViewDimension = D3D11_UAV_DIMENSION_BUFFER;
    outputSpec.Buffer.NumElements = 1;
    check(device->CreateUnorderedAccessView(parity.verdict.Get(), &outputSpec, &parity.output));
    bufferSpec.Usage = D3D11_USAGE_STAGING;
    bufferSpec.BindFlags = 0;
    bufferSpec.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    check(device->CreateBuffer(&bufferSpec, nullptr, &request.readback));
    bufferSpec.ByteWidth = 16;
    bufferSpec.Usage = D3D11_USAGE_DEFAULT;
    bufferSpec.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
    bufferSpec.CPUAccessFlags = 0;
    check(device->CreateBuffer(&bufferSpec, nullptr, &parity.selection));
}

void compareSlice(Request& request)
{
    auto& parity = request.parity;
    const auto& desc = request.layout.description;
    const bool sliced = blocks(desc.Format).width > 1;
    constexpr UINT pixelsPerEvent = 4u * 1024u * 1024u;
    ComPtr<ID3D11Device> device;
    request.renderer->GetDevice(&device);
    ComPtr<ID3D11DeviceContext> deferred;
    check(device->CreateDeferredContext(0, &deferred));
    ID3D11ShaderResourceView* views[] = { parity.source.Get(), parity.tiled.Get() };
    deferred->CSSetShader(parity.shader.Get(), nullptr, 0);
    deferred->CSSetShaderResources(0, 2, views);
    deferred->CSSetConstantBuffers(0, 1, parity.selection.GetAddressOf());
    deferred->CSSetUnorderedAccessViews(0, 1, parity.output.GetAddressOf(), nullptr);
    UINT remaining = pixelsPerEvent;
    while (parity.level < desc.MipLevels)
    {
        const auto width = std::max(1u, desc.Width >> parity.level);
        const auto height = std::max(1u, desc.Height >> parity.level);
        const auto rows = sliced ? std::min(height - parity.startRow, remaining / width) : height;
        if (!rows) break;
        const UINT chosen[] = { width, parity.startRow + rows, parity.level, parity.startRow };
        deferred->UpdateSubresource(parity.selection.Get(), 0, nullptr, chosen, 0, 0);
        deferred->Dispatch((width + 15) / 16, (rows + 15) / 16, 1);
        if (sliced) remaining -= width * rows;
        parity.startRow += rows;
        if (parity.startRow == height)
        {
            parity.startRow = 0;
            parity.level++;
        }
    }
    ID3D11UnorderedAccessView* detach = nullptr;
    deferred->CSSetUnorderedAccessViews(0, 1, &detach, nullptr);
    const bool finished = parity.level == desc.MipLevels;
    if (finished) deferred->CopyResource(request.readback.Get(), parity.verdict.Get());
    ComPtr<ID3D11CommandList> commands;
    check(deferred->FinishCommandList(FALSE, &commands));
    request.renderer->ExecuteCommandList(commands.Get(), TRUE);
    request.status = finished ? 1 : 6;
}

void uploadAndCompare(Request& request)
{
    ComPtr<ID3D11Device> base;
    request.original->GetDevice(&base);
    ComPtr<ID3D11Device2> device;
    check(base.As(&device));
    request.pool = upload(device.Get(), request.renderer.Get(), request.original.Get(), request.replacement.Get(),
        request.layout, request.mapping);
    request.originalTiles = request.layout.tiles;
    request.physicalTiles = request.mapping.poolTiles();
    beginCompare(device.Get(), request, request.layout.description);
    compareSlice(request);
}

void begin(Request& request)
{
    ComPtr<ID3D11Device> base;
    request.original->GetDevice(&base);
    ComPtr<ID3D11Device2> device;
    check(base.As(&device));
    device->GetImmediateContext2(&request.renderer);
    D3D11_TEXTURE2D_DESC desc{};
    request.original->GetDesc(&desc);
    if (request.replacement)
    {
        D3D11_TEXTURE2D_DESC other{};
        request.replacement->GetDesc(&other);
        if (desc.Width != other.Width || desc.Height != other.Height || desc.MipLevels != other.MipLevels ||
            desc.Format != other.Format || desc.ArraySize != 1 || other.ArraySize != 1 ||
            desc.SampleDesc.Count != 1 || other.SampleDesc.Count != 1 ||
            desc.BindFlags != D3D11_BIND_SHADER_RESOURCE || other.BindFlags != D3D11_BIND_SHADER_RESOURCE)
            throw E_INVALIDARG;
        ComPtr<ID3D11Device> canonicalDevice;
        request.replacement->GetDevice(&canonicalDevice);
        if (base.Get() != canonicalDevice.Get()) throw E_INVALIDARG;
        request.layout.description = desc;
        beginCompare(device.Get(), request, desc);
        compareSlice(request);
        return;
    }
    desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
    desc.MiscFlags = 0;
    request.replacement = createTiled(device.Get(), desc, request.layout);
    {
        std::ifstream planFile(request.plan, std::ios::binary);
        if (planFile)
        {
            try { request.mapping = readPlan(planFile, request.layout); }
            catch (HRESULT) { }
            if (!request.mapping.physical.empty())
            {
                uploadAndCompare(request);
                return;
            }
        }
    }

    if (!request.layout.tail.NumStandardMips) throw E_NOTIMPL;
    desc.MipLevels = request.layout.tail.NumStandardMips;
    desc.Usage = D3D11_USAGE_STAGING;
    desc.BindFlags = 0;
    desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    check(device->CreateTexture2D(&desc, nullptr, &request.pendingSource));
    for (UINT mip = 0; mip < desc.MipLevels; ++mip)
        request.renderer->CopySubresourceRegion(request.pendingSource.Get(), mip, 0, 0, 0, request.original.Get(), mip, nullptr);
    const D3D11_QUERY_DESC fence{D3D11_QUERY_EVENT, 0};
    check(device->CreateQuery(&fence, &request.snapshotReady));
    request.renderer->End(request.snapshotReady.Get());
    request.status = 3;
}

void poll(Request& request)
{
    D3D11_MAPPED_SUBRESOURCE data{};
    const auto result = request.renderer->Map(request.readback.Get(), 0, D3D11_MAP_READ, D3D11_MAP_FLAG_DO_NOT_WAIT, &data);
    if (result == DXGI_ERROR_WAS_STILL_DRAWING) return;
    check(result);
    const auto differences = *static_cast<const UINT*>(data.pData);
    request.renderer->Unmap(request.readback.Get(), 0);
    if (differences) throw E_FAIL;
    request.readback.Reset();
    request.parity = {};
    request.original.Reset();
    request.status = 2;
}

void pollPlanSource(Request& request)
{
    const auto snapshot = request.renderer->GetData(request.snapshotReady.Get(), nullptr, 0, D3D11_ASYNC_GETDATA_DONOTFLUSH);
    if (snapshot == S_FALSE) return;
    check(snapshot);
    const auto& desc = request.layout.description;
    const auto encoding = blocks(desc.Format);
    std::vector<CapturedMip> mips;
    mips.reserve(request.layout.tail.NumStandardMips);
    for (UINT level = 0; level < request.layout.tail.NumStandardMips; ++level)
    {
        const auto width = std::max(1u, desc.Width >> level), height = std::max(1u, desc.Height >> level);
        const auto rows = encoding.count(height);
        const auto pitch = encoding.pitch(width);
        CapturedMip mip{std::vector<char>(static_cast<size_t>(pitch) * rows), pitch};
        D3D11_MAPPED_SUBRESOURCE read{};
        const auto ready = request.renderer->Map(request.pendingSource.Get(), level, D3D11_MAP_READ, D3D11_MAP_FLAG_DO_NOT_WAIT, &read);
        if (ready == DXGI_ERROR_WAS_STILL_DRAWING) return;
        check(ready);
        const auto* base = static_cast<const char*>(read.pData);
        for (UINT y = 0; y < rows; ++y)
            std::memcpy(mip.bytes.data() + static_cast<size_t>(y) * mip.pitch, base + static_cast<size_t>(y) * read.RowPitch, mip.pitch);
        request.renderer->Unmap(request.pendingSource.Get(), level);
        mips.push_back(std::move(mip));
    }
    request.pendingSource.Reset();
    request.snapshotReady.Reset();
    request.status = 4;
    ++request.references;
    try
    {
        std::thread([&request, pixels = std::move(mips)] {
            try
            {
                std::vector<Mip> read;
                read.reserve(pixels.size());
                for (const auto& mip : pixels) read.push_back({mip.bytes.data(), mip.pitch});
                request.mapping = plan(request.layout, read);
                try
                {
                    std::error_code error;
                    std::filesystem::create_directories(request.cache.parent_path(), error);
                    if (!error)
                    {
                        auto temporary = request.cache;
                        temporary += L".tmp";
                        {
                            std::ofstream output(temporary, std::ios::binary | std::ios::trunc);
                            writePlan(output, request.layout, request.mapping);
                        }
                        if (!MoveFileExW(temporary.c_str(), request.cache.c_str(), MOVEFILE_REPLACE_EXISTING))
                            DeleteFileW(temporary.c_str());
                    }
                }
                catch (...) { }
                request.status = 5;
            }
            catch (HRESULT error) { request.failure = error; request.status = -1; }
            catch (...) { request.failure = E_UNEXPECTED; request.status = -1; }
            request.release();
        }).detach();
    }
    catch (...) { request.release(); throw; }
}

void __stdcall render(int action, void* payload)
{
    auto& request = *static_cast<Request*>(payload);
    try
    {
        if (action == 0 && request.status == 0) begin(request);
        if (action == 1)
        {
            switch (request.status.load())
            {
            case 1: poll(request); break;
            case 3: pollPlanSource(request); break;
            case 5: uploadAndCompare(request); break;
            case 6: compareSlice(request); break;
            }
        }
    }
    catch (HRESULT error)
    {
        request.failure = error;
        request.status = -1;
    }
    catch (...)
    {
        request.failure = E_UNEXPECTED;
        request.status = -1;
    }
    request.release();
}
}

extern "C" __declspec(dllexport) void* RequestTextureTiles(IUnknown* texture, const wchar_t* plan, const wchar_t* cache)
{
    if (!texture || !plan || !cache) return nullptr;
    try
    {
        auto request = std::make_unique<Request>();
        check(texture->QueryInterface(IID_PPV_ARGS(&request->original)));
        request->plan = plan;
        request->cache = cache;
        return request.release();
    }
    catch (...) { return nullptr; }
}

extern "C" __declspec(dllexport) void* RequestTextureAlias(IUnknown* duplicate, IUnknown* canonical)
{
    if (!duplicate || !canonical || duplicate == canonical) return nullptr;
    try
    {
        auto request = std::make_unique<Request>();
        check(duplicate->QueryInterface(IID_PPV_ARGS(&request->original)));
        check(canonical->QueryInterface(IID_PPV_ARGS(&request->replacement)));
        if (request->original.Get() == request->replacement.Get()) return nullptr;
        return request.release();
    }
    catch (...) { return nullptr; }
}

extern "C" __declspec(dllexport) void* TextureTileRenderEvent(Request* request)
{
    if (!request) return nullptr;
    ++request->references;
    return reinterpret_cast<void*>(&render);
}

extern "C" __declspec(dllexport) int TextureTileStatus(Request* request, HRESULT* failure,
    UINT* originalTiles, UINT* physicalTiles, ID3D11Texture2D** texture)
{
    if (!request) return -1;
    const int status = request->status;
    if (failure) *failure = status == -1 ? request->failure : S_OK;
    if (status == 2)
    {
        if (originalTiles) *originalTiles = request->originalTiles;
        if (physicalTiles) *physicalTiles = request->physicalTiles;
        if (texture) *texture = request->replacement.Get();
    }
    return status;
}

extern "C" __declspec(dllexport) void ReleaseTextureTiles(Request* request)
{
    if (request) request->release();
}
