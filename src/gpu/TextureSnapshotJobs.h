#pragma once
#include "NativeTextureCatalog.h"
#include "PackedMipArchive.h"

// Workers only hash CPU bytes and write archive slices. The renderer owns all
// device-context operations and retains source textures until Finish returns.
class TextureSnapshotJobs
{
    static constexpr size_t queueBudget = 64 * 1024 * 1024;

public:
    struct Snapshot
    {
        ID3D11Resource* texture;
        D3D11_TEXTURE2D_DESC desc;
        std::vector<char> bytes;
    };
    struct Accepted
    {
        ID3D11Resource* texture;
        DXGI_FORMAT format;
        PackedMipArchive::Image image;
    };

private:
    NativeTextureCatalog& catalog;
    PackedMipArchive& archive;
    std::deque<Snapshot> queue;
    std::vector<Accepted> accepted;
    std::vector<std::thread> workers;
    std::mutex lock;
    std::condition_variable changed;
    size_t pending = 0;
    bool closed = false, failed = false;

    void Check(Snapshot& snapshot)
    {
        const auto& desc = snapshot.desc;
        const auto layout = TiledTextureUpload::StorageLayout(desc.Format);
        std::array<D3D11_SUBRESOURCE_DATA, D3D11_REQ_MIP_LEVELS> mips{};
        size_t cursor = 0;
        for (UINT mip = 0; mip < desc.MipLevels; ++mip)
        {
            const auto pitch = layout.Units(desc.Width >> mip) * layout.bytes;
            const auto bytes = size_t(pitch) * layout.Units(desc.Height >> mip);
            if (bytes > snapshot.bytes.size() - cursor) throw std::runtime_error("Incomplete snapshot");
            mips[mip] = {snapshot.bytes.data() + cursor, pitch, 0};
            cursor += bytes;
        }
        if (cursor != snapshot.bytes.size()) throw std::runtime_error("Unexpected trailing snapshot data");
        if (catalog.Matches(desc, mips.data()))
        {
            auto stored = archive.RecordPacked(desc, snapshot.bytes, mips.data());
            std::lock_guard guard(lock);
            accepted.push_back({snapshot.texture, desc.Format, std::move(stored)});
        }
    }

    void Run()
    {
        for (;;)
        {
            Snapshot next{};
            {
                std::unique_lock guard(lock);
                changed.wait(guard, [&] { return closed || failed || !queue.empty(); });
                if (failed || queue.empty()) return;
                next = std::move(queue.front());
                queue.pop_front();
            }
            const auto size = next.bytes.size();
            bool didFail = false;
            try { Check(next); }
            catch (...) { didFail = true; }
            std::vector<char>().swap(next.bytes);
            {
                std::lock_guard guard(lock);
                pending -= size;
                failed |= didFail;
            }
            changed.notify_all();
        }
    }

    void Join()
    {
        {
            std::lock_guard guard(lock);
            closed = true;
        }
        changed.notify_all();
        for (auto& worker : workers)
            if (worker.joinable()) worker.join();
    }

public:
    TextureSnapshotJobs(NativeTextureCatalog& source, PackedMipArchive& destination, size_t candidates)
        : catalog(source), archive(destination)
    {
        auto count = (std::min)(candidates, size_t((std::max)(1u, std::thread::hardware_concurrency())));
        workers.reserve(count);
        accepted.reserve(candidates);
        try
        {
            for (size_t index = 0; index < count; ++index) workers.emplace_back([this] { Run(); });
        }
        catch (...)
        {
            Join();
            throw;
        }
    }

    ~TextureSnapshotJobs() { Join(); }

    void Submit(Snapshot snapshot)
    {
        const auto bytes = snapshot.bytes.size();
        {
            std::unique_lock guard(lock);
            changed.wait(guard, [&] {
                return failed || closed || (bytes > queueBudget ? !pending : pending <= queueBudget - bytes);
            });
            if (failed || closed) throw std::runtime_error("Snapshot worker unavailable");
            queue.push_back(std::move(snapshot));
            pending += bytes;
        }
        changed.notify_all();
    }

    std::vector<Accepted> Finish()
    {
        Join();
        if (failed || pending) throw std::runtime_error("Snapshot preparation failed");
        return std::move(accepted);
    }
};
