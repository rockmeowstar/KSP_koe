#pragma once

#include <d3d11_2.h>
#include <wrl/client.h>
#include <algorithm>
#include <cstring>
#include <istream>
#include <limits>
#include <ostream>
#include <stdexcept>
#include <string_view>
#include <unordered_map>
#include <vector>

namespace shared_tiles
{
using Microsoft::WRL::ComPtr;

constexpr UINT tileBytes = 64 * 1024;
constexpr UINT noTile = std::numeric_limits<UINT>::max();

struct Tile
{
    UINT mip, x, y, width, height;
};

struct Mip
{
    const char* pixels;
    UINT pitch;
};

struct Blocks
{
    UINT width;
    UINT bytes;
    UINT count(UINT texels) const { return (texels + width - 1) / width; }
    UINT pitch(UINT texels) const { return count(texels) * bytes; }
};

inline Blocks blocks(DXGI_FORMAT format)
{
    switch (format)
    {
        case DXGI_FORMAT_R8G8B8A8_UNORM:
        case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
        case DXGI_FORMAT_R8G8B8A8_TYPELESS:
            return {1, 4};
        case DXGI_FORMAT_BC4_UNORM:
            return {4, 8};
        case DXGI_FORMAT_BC3_UNORM:
        case DXGI_FORMAT_BC3_UNORM_SRGB:
        case DXGI_FORMAT_BC5_UNORM:
            return {4, 16};
        default:
            return {1, 0};
    }
}

struct TextureLayout
{
    D3D11_TEXTURE2D_DESC description{};
    D3D11_TILE_SHAPE shape{};
    D3D11_PACKED_MIP_DESC tail{};
    std::vector<D3D11_SUBRESOURCE_TILING> mips;
    UINT tiles = 0;
};

struct Mapping
{
    std::vector<UINT> physical;
    std::vector<Tile> sources;
    UINT tailTiles = 0;
    UINT poolTiles() const { return static_cast<UINT>(sources.size()) + tailTiles; }
};

inline void writePlan(std::ostream& output, const TextureLayout& layout, const Mapping& mapping)
{
    const UINT header[] = { 0x31544C53, layout.description.Width, layout.description.Height,
        layout.description.MipLevels, layout.shape.WidthInTexels, layout.shape.HeightInTexels,
        layout.tail.NumStandardMips, layout.tail.StartTileIndexInOverallResource, layout.tiles,
        mapping.tailTiles, static_cast<UINT>(mapping.sources.size()) };
    output.write(reinterpret_cast<const char*>(header), sizeof(header));
    output.write(reinterpret_cast<const char*>(mapping.physical.data()), mapping.physical.size() * sizeof(UINT));
    output.write(reinterpret_cast<const char*>(mapping.sources.data()), mapping.sources.size() * sizeof(Tile));
    if (!output) throw E_FAIL;
}

inline Mapping readPlan(std::istream& input, const TextureLayout& layout)
{
    UINT header[11]{};
    input.read(reinterpret_cast<char*>(header), sizeof(header));
    if (!input || header[0] != 0x31544C53 || header[1] != layout.description.Width ||
        header[2] != layout.description.Height || header[3] != layout.description.MipLevels ||
        header[4] != layout.shape.WidthInTexels || header[5] != layout.shape.HeightInTexels ||
        header[6] != layout.tail.NumStandardMips || header[7] != layout.tail.StartTileIndexInOverallResource ||
        header[8] != layout.tiles || header[9] != layout.tail.NumTilesForPackedMips || header[10] > layout.tiles)
        throw E_INVALIDARG;
    Mapping result;
    result.physical.resize(header[8]);
    result.tailTiles = header[9];
    result.sources.resize(header[10]);
    input.read(reinterpret_cast<char*>(result.physical.data()), result.physical.size() * sizeof(UINT));
    input.read(reinterpret_cast<char*>(result.sources.data()), result.sources.size() * sizeof(Tile));
    if (!input || input.peek() != std::char_traits<char>::eof() || result.poolTiles() > layout.tiles ||
        std::any_of(result.physical.begin(), result.physical.end(), [&](UINT index) { return index >= result.poolTiles(); }))
        throw E_INVALIDARG;
    for (UINT id = 0; id < result.sources.size(); ++id)
    {
        const auto& tile = result.sources[id];
        if (tile.mip >= layout.tail.NumStandardMips || tile.x % layout.shape.WidthInTexels ||
            tile.y % layout.shape.HeightInTexels) throw E_INVALIDARG;
        const auto width = std::max(1u, layout.description.Width >> tile.mip);
        const auto height = std::max(1u, layout.description.Height >> tile.mip);
        const auto& mip = layout.mips[tile.mip];
        if (tile.x >= width || tile.y >= height || tile.width != std::min(width - tile.x, layout.shape.WidthInTexels) ||
            tile.height != std::min(height - tile.y, layout.shape.HeightInTexels) ||
            result.physical[mip.StartTileIndexInOverallResource + tile.y / layout.shape.HeightInTexels * mip.WidthInTiles +
                tile.x / layout.shape.WidthInTexels] != id) throw E_INVALIDARG;
    }
    for (UINT id = 0; id < result.tailTiles; ++id)
        if (result.physical[layout.tail.StartTileIndexInOverallResource + id] != result.sources.size() + id)
            throw E_INVALIDARG;
    return result;
}

inline void check(HRESULT result)
{
    if (FAILED(result)) throw result;
}

inline bool supported(const D3D11_TEXTURE2D_DESC& d)
{
    return d.Width && d.Height && d.MipLevels && d.MipLevels <= D3D11_REQ_MIP_LEVELS && d.ArraySize == 1 &&
        d.SampleDesc.Count == 1 && !d.SampleDesc.Quality && d.BindFlags == D3D11_BIND_SHADER_RESOURCE &&
        d.Usage == D3D11_USAGE_DEFAULT && !d.CPUAccessFlags && !d.MiscFlags &&
        blocks(d.Format).bytes != 0;
}

inline ComPtr<ID3D11Texture2D> createTiled(ID3D11Device2* device, const D3D11_TEXTURE2D_DESC& source,
    TextureLayout& layout)
{
    if (!supported(source)) throw E_INVALIDARG;
    D3D11_FEATURE_DATA_D3D11_OPTIONS1 features{};
    check(device->CheckFeatureSupport(D3D11_FEATURE_D3D11_OPTIONS1, &features, sizeof(features)));
    if (features.TiledResourcesTier < D3D11_TILED_RESOURCES_TIER_2) throw E_NOTIMPL;

    layout.description = source;
    layout.mips.resize(source.MipLevels);
    UINT mipCount = source.MipLevels;
    auto tiled = source;
    tiled.MiscFlags = D3D11_RESOURCE_MISC_TILED;
    ComPtr<ID3D11Texture2D> result;
    check(device->CreateTexture2D(&tiled, nullptr, &result));
    device->GetResourceTiling(result.Get(), &layout.tiles, &layout.tail, &layout.shape, &mipCount, 0, layout.mips.data());
    const auto encoding = blocks(source.Format);
    if (!layout.tiles || !layout.shape.WidthInTexels || !layout.shape.HeightInTexels ||
        layout.shape.DepthInTexels != 1 || layout.shape.WidthInTexels % encoding.width ||
        layout.shape.HeightInTexels % encoding.width ||
        encoding.pitch(layout.shape.WidthInTexels) * encoding.count(layout.shape.HeightInTexels) != tileBytes ||
        mipCount < layout.tail.NumStandardMips || layout.tail.NumStandardMips > source.MipLevels ||
        (layout.tail.NumTilesForPackedMips && layout.tail.StartTileIndexInOverallResource + layout.tail.NumTilesForPackedMips > layout.tiles))
        throw E_UNEXPECTED;
    return result;
}

inline const char* row(const std::vector<Mip>& data, Tile area, UINT y, Blocks encoding)
{
    const auto& mip = data[area.mip];
    return mip.pixels + (area.y / encoding.width + y) * mip.pitch + area.x / encoding.width * encoding.bytes;
}

inline size_t hashTile(const std::vector<Mip>& data, Tile area, Blocks encoding)
{
    size_t hash = area.width * 257u + area.height;
    const std::hash<std::string_view> hashRow;
    for (UINT y = 0; y < encoding.count(area.height); ++y)
        hash ^= hashRow(std::string_view(row(data, area, y, encoding), encoding.pitch(area.width))) +
                0x9e3779b97f4a7c15ull + (hash << 6) + (hash >> 2);
    return hash;
}

inline bool equals(const std::vector<Mip>& data, Tile a, Tile b, Blocks encoding)
{
    if (a.width != b.width || a.height != b.height) return false;
    for (UINT y = 0; y < encoding.count(a.height); ++y)
        if (std::memcmp(row(data, a, y, encoding), row(data, b, y, encoding), encoding.pitch(a.width)) != 0)
            return false;
    return true;
}

inline Mapping plan(const TextureLayout& layout, const std::vector<Mip>& data)
{
    Mapping result;
    result.physical.assign(layout.tiles, noTile);
    std::unordered_multimap<size_t, UINT> content;
    const auto encoding = blocks(layout.description.Format);
    for (UINT level = 0; level < layout.tail.NumStandardMips; ++level)
    {
        const auto& mip = layout.mips[level];
        const auto width = std::max(1u, layout.description.Width >> level);
        const auto height = std::max(1u, layout.description.Height >> level);
        if (mip.WidthInTiles != (width + layout.shape.WidthInTexels - 1) / layout.shape.WidthInTexels ||
            mip.HeightInTiles != (height + layout.shape.HeightInTexels - 1) / layout.shape.HeightInTexels ||
            mip.DepthInTiles != 1 || !data[level].pixels || data[level].pitch < encoding.pitch(width)) throw E_UNEXPECTED;
        for (UINT y = 0; y < mip.HeightInTiles; ++y)
        for (UINT x = 0; x < mip.WidthInTiles; ++x)
        {
            Tile area{level, x * layout.shape.WidthInTexels, y * layout.shape.HeightInTexels, 0, 0};
            area.width = std::min(layout.shape.WidthInTexels, width - area.x);
            area.height = std::min(layout.shape.HeightInTexels, height - area.y);
            auto key = hashTile(data, area, encoding);
            auto candidates = content.equal_range(key);
            UINT id = noTile;
            for (auto it = candidates.first; it != candidates.second; ++it)
            {
                if (!equals(data, area, result.sources[it->second], encoding)) continue;
                id = it->second;
                break;
            }
            if (id == noTile)
            {
                id = static_cast<UINT>(result.sources.size());
                result.sources.push_back(area);
                content.emplace(key, id);
            }
            auto index = mip.StartTileIndexInOverallResource + y * mip.WidthInTiles + x;
            if (index >= layout.tiles || result.physical[index] != noTile) throw E_UNEXPECTED;
            result.physical[index] = id;
        }
    }
    result.tailTiles = layout.tail.NumTilesForPackedMips;
    for (UINT entry = 0; entry < result.tailTiles; ++entry)
        result.physical[layout.tail.StartTileIndexInOverallResource + entry] = static_cast<UINT>(result.sources.size()) + entry;
    if (std::find(result.physical.begin(), result.physical.end(), noTile) != result.physical.end()) throw E_UNEXPECTED;
    return result;
}

inline ComPtr<ID3D11Buffer> upload(ID3D11Device2* device, ID3D11DeviceContext2* context,
    ID3D11Texture2D* source, ID3D11Texture2D* target, const TextureLayout& layout, const Mapping& mapping)
{
    if (!mapping.poolTiles() || mapping.poolTiles() >= layout.tiles || mapping.poolTiles() > UINT_MAX / tileBytes)
        throw E_NOTIMPL;
    D3D11_BUFFER_DESC poolSpec{};
    poolSpec.ByteWidth = mapping.poolTiles() * tileBytes;
    poolSpec.Usage = D3D11_USAGE_DEFAULT;
    poolSpec.MiscFlags = D3D11_RESOURCE_MISC_TILE_POOL;
    ComPtr<ID3D11Buffer> pool;
    check(device->CreateBuffer(&poolSpec, nullptr, &pool));
    std::vector<UINT> flags(layout.tiles, 0);
    std::vector<UINT> lengths(layout.tiles, 1);
    check(context->UpdateTileMappings(target, 1, nullptr, nullptr, pool.Get(), layout.tiles,
        flags.data(), mapping.physical.data(), lengths.data(), 0));

    // Write one representative rectangle per shared physical tile. Every shader view remains read-only.
    for (const auto& tile : mapping.sources)
    {
        const D3D11_BOX area{tile.x, tile.y, 0, tile.x + tile.width, tile.y + tile.height, 1};
        context->CopySubresourceRegion1(target, tile.mip, tile.x, tile.y, 0, source, tile.mip, &area, 0);
    }
    for (UINT level = layout.tail.NumStandardMips; level < layout.description.MipLevels; ++level)
        context->CopySubresourceRegion1(target, level, 0, 0, 0, source, level, nullptr, 0);
    context->TiledResourceBarrier(target, target);
    return pool;
}
}
