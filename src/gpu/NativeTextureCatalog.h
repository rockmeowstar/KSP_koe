#pragma once
#include "TiledTextureUpload.h"
#include <bcrypt.h>
#include <array>
#include <filesystem>
#include <fstream>
#include <map>
#include <set>
#include <stdexcept>
#include <string>
#include <vector>

class NativeTextureCatalog
{
    using Shape = std::array<UINT, 4>;
    using Digest = std::array<UCHAR, 32>;
    std::map<Shape, std::set<Digest>> entries;
    BCRYPT_ALG_HANDLE sha = nullptr;
    DWORD objectBytes = 0;

    static unsigned Nibble(char value)
    {
        if (value >= '0' && value <= '9') return value - '0';
        if (value >= 'a' && value <= 'f') return value - 'a' + 10;
        throw std::invalid_argument("Expected lowercase hexadecimal SHA-256");
    }

    static Shape Key(const D3D11_TEXTURE2D_DESC& desc)
    {
        return {desc.Width, desc.Height, desc.MipLevels, static_cast<UINT>(desc.Format)};
    }

    struct Hash
    {
        BCRYPT_HASH_HANDLE value = nullptr;
        ~Hash() { if (value) BCryptDestroyHash(value); }
    };

public:
    explicit NativeTextureCatalog(const std::filesystem::path& source)
    {
        std::ifstream stream(source);
        if (!stream) throw std::runtime_error("Open exact texture catalog");
        Shape shape{};
        std::string hex;
        while (stream >> shape[0] >> shape[1] >> shape[2] >> shape[3] >> hex)
        {
            if (hex.size() != Digest{}.size() * 2 || !shape[0] || !shape[1] || !shape[2] ||
                !TiledTextureUpload::StorageLayout(static_cast<DXGI_FORMAT>(shape[3])).bytes)
                throw std::invalid_argument("Invalid texture catalog row");
            Digest hash{};
            for (size_t index = 0; index < hash.size(); ++index)
                hash[index] = static_cast<UCHAR>((Nibble(hex[2 * index]) << 4) | Nibble(hex[2 * index + 1]));
            entries[shape].insert(hash);
        }
        if (entries.empty() || !stream.eof()) throw std::invalid_argument("Invalid exact texture catalog");
        if (BCryptOpenAlgorithmProvider(&sha, BCRYPT_SHA256_ALGORITHM, nullptr, 0) < 0)
            throw std::runtime_error("Open SHA-256 provider");
        DWORD received = 0;
        if (BCryptGetProperty(sha, BCRYPT_OBJECT_LENGTH, reinterpret_cast<PUCHAR>(&objectBytes),
                sizeof(objectBytes), &received, 0) < 0 || received != sizeof(objectBytes) || !objectBytes)
        {
            BCryptCloseAlgorithmProvider(sha, 0);
            throw std::runtime_error("Read SHA-256 object size");
        }
    }

    NativeTextureCatalog(const NativeTextureCatalog&) = delete;
    NativeTextureCatalog& operator=(const NativeTextureCatalog&) = delete;
    ~NativeTextureCatalog() { BCryptCloseAlgorithmProvider(sha, 0); }

    bool HasShape(const D3D11_TEXTURE2D_DESC& desc) const { return entries.find(Key(desc)) != entries.end(); }

    bool Matches(const D3D11_TEXTURE2D_DESC& desc, const D3D11_SUBRESOURCE_DATA* initial) const
    {
        const auto found = entries.find(Key(desc));
        if (found == entries.end() || FAILED(TiledTextureUpload::Validate(desc, initial, desc.MipLevels)))
            return false;
        std::vector<UCHAR> memory(objectBytes);
        Hash hash;
        if (BCryptCreateHash(sha, &hash.value, memory.data(), objectBytes, nullptr, 0, 0) < 0) return false;
        const auto layout = TiledTextureUpload::StorageLayout(desc.Format);
        for (UINT mip = 0; mip < desc.MipLevels; ++mip)
        {
            const auto upload = initial[mip];
            const auto pitch = layout.Units(desc.Width >> mip) * layout.bytes;
            const auto rows = layout.Units(desc.Height >> mip);
            auto* bytes = static_cast<const UCHAR*>(upload.pSysMem);
            if (pitch == upload.SysMemPitch)
            {
                const UINT64 span = UINT64(pitch) * rows;
                if (span > MAXDWORD || BCryptHashData(hash.value, const_cast<PUCHAR>(bytes), ULONG(span), 0) < 0)
                    return false;
            }
            else
                for (UINT row = 0; row < rows; ++row)
                {
                    const auto* data = bytes + size_t(row) * upload.SysMemPitch;
                    if (BCryptHashData(hash.value, const_cast<PUCHAR>(data), pitch, 0) < 0) return false;
                }
        }
        Digest actual{};
        return BCryptFinishHash(hash.value, actual.data(), static_cast<ULONG>(actual.size()), 0) >= 0 &&
            found->second.find(actual) != found->second.end();
    }
};
