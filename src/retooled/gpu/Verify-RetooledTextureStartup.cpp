#define NOMINMAX
#include "TiledTextureAdmission.h"
#include <iostream>

using Microsoft::WRL::ComPtr;

static void Require(bool ok, const char* operation)
{
    if (!ok) throw std::runtime_error(operation);
}

int wmain(int argc, wchar_t** argv)
{
    if (argc != 2) return 2;
    try
    {
        ComPtr<ID3D11Device> device;
        ComPtr<ID3D11DeviceContext> immediate;
        Require(SUCCEEDED(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0,
            nullptr, 0, D3D11_SDK_VERSION, &device, nullptr, &immediate)), "Create Direct3D 11 device");
        ComPtr<ID3D11Device2> tiledDevice;
        ComPtr<ID3D11DeviceContext2> context;
        Require(SUCCEEDED(device.As(&tiledDevice)) && SUCCEEDED(immediate.As(&context)), "Bind D3D11.2");
        ComPtr<ID3D11Multithread> protection;
        Require(SUCCEEDED(context.As(&protection)), "Bind D3D11 multithread protection");
        protection->SetMultithreadProtected(TRUE);
        Require(protection->GetMultithreadProtected(), "Protect the rendering context");
        auto guard = std::make_shared<TiledTextureReadGuard>(context.Get());
        auto archive = std::make_shared<PackedMipArchive>(argv[1]);
        auto phase = std::make_shared<ColdAdmissionPhase>();
        TiledTextureAdmission admission(guard, archive, tiledDevice.Get(), context.Get(), nullptr, phase);

        D3D11_TEXTURE2D_DESC desc{};
        desc.Width = desc.Height = 128;
        desc.MipLevels = 8;
        desc.ArraySize = desc.SampleDesc.Count = 1;
        desc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
        desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        auto stagingDesc = desc;
        stagingDesc.BindFlags = 0;
        stagingDesc.Usage = D3D11_USAGE_STAGING;
        stagingDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        ComPtr<ID3D11Texture2D> staging;
        Require(SUCCEEDED(device->CreateTexture2D(&stagingDesc, nullptr, &staging)), "Create readback");

        for (unsigned run = 0; run < 50; ++run)
        {
            if (run == 25) guard->EnableViewCache();
            auto otherAdmission = phase->Enter();
            Require(bool(otherAdmission), "An unrelated worker admission was sealed by a texture read");
            std::array<std::vector<uint8_t>, 8> expected;
            std::array<D3D11_SUBRESOURCE_DATA, 8> images{};
            for (UINT mip = 0; mip < desc.MipLevels; ++mip)
            {
                const UINT edge = desc.Width >> mip;
                auto& bytes = expected[mip];
                bytes.resize(edge * edge * 4);
                for (size_t i = 0; i < bytes.size(); ++i)
                    bytes[i] = static_cast<uint8_t>(i * 29 + ((i / 4) >> 5) + mip * 31 + run * 17);
                images[mip] = {bytes.data(), edge * 4, 0};
            }

            ComPtr<ID3D11Texture2D> image;
            Require(SUCCEEDED(admission.TryCreate(desc, images.data(), &image,
                TiledTextureAdmission::Load::OnRead)), "Admit a cold texture");
            Require(!TiledTextureAdmission::Find(image.Get())->Ready(), "Texture already has tile backing");
            ComPtr<ID3D11ShaderResourceView> view;
            Require(SUCCEEDED(device->CreateShaderResourceView(image.Get(), nullptr, &view)), "Create shader view");
            Require(SUCCEEDED(guard->PrepareBinding(0, 1, view.GetAddressOf())), "Restore with another worker open");

            context->CopyResource(staging.Get(), image.Get());
            for (UINT mip = 0; mip < desc.MipLevels; ++mip)
            {
                const UINT edge = desc.Width >> mip;
                D3D11_MAPPED_SUBRESOURCE mapped{};
                Require(SUCCEEDED(context->Map(staging.Get(), mip, D3D11_MAP_READ, 0, &mapped)), "Map mip");
                bool same = mapped.RowPitch >= edge * 4;
                for (UINT row = 0; same && row < edge; ++row)
                    same = std::memcmp(static_cast<const uint8_t*>(mapped.pData) + row * mapped.RowPitch,
                        expected[mip].data() + row * edge * 4, edge * 4) == 0;
                context->Unmap(staging.Get(), mip);
                Require(same, "Restored mip differs from the input");
            }
        }
        archive->Finish();
        std::cout << "50 textures, 400 mips matched while an unrelated admission remained open\n";
        return 0;
    }
    catch (const std::exception& error)
    {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
