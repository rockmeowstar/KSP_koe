#pragma once
#include <windows.h>
#include <algorithm>
#include <chrono>
#include <condition_variable>
#include <deque>
#include <mutex>
#include <stdexcept>
#include <thread>
#include <vector>

class BufferedTextureArchive
{
    HANDLE file;
    const size_t limit;
    size_t pending = 0, peak = 0;
    UINT64 admitted = 0, writtenBytes = 0;
    bool closing = false, failed = false;
    std::mutex mutex;
    std::condition_variable changed;
    std::deque<std::vector<char>> queue;
    std::thread worker;

    void Run()
    {
        for (;;)
        {
            std::vector<char> data;
            {
                std::unique_lock<std::mutex> lock(mutex);
                changed.wait(lock, [&] { return closing || !queue.empty(); });
                if (queue.empty()) break;
                data.swap(queue.front());
                queue.pop_front();
            }
            const auto size = data.size();
            DWORD written = 0;
            const bool ok = WriteFile(file, data.data(), static_cast<DWORD>(size), &written, nullptr) &&
                written == size;
            std::vector<char>().swap(data);
            {
                std::lock_guard<std::mutex> lock(mutex);
                pending -= size;
                if (ok) writtenBytes += size;
                else failed = true;
            }
            changed.notify_all();
            if (!ok) return;
        }
        // Synchronous writes are visible through the archive's read handle.
        // This delete-on-close cache has no durability requirement.
    }

    void Close()
    {
        {
            std::lock_guard<std::mutex> lock(mutex);
            closing = true;
        }
        changed.notify_all();
        if (worker.joinable()) worker.join();
    }

public:
    BufferedTextureArchive(HANDLE archive, size_t maxBytes)
        : file(archive), limit(maxBytes), worker([this] { Run(); }) {}

    ~BufferedTextureArchive() { Close(); }

    template<class Pack>
    UINT64 Append(size_t size, Pack pack)
    {
        if (!size || size > limit || size > MAXDWORD) throw std::runtime_error("Invalid archive chunk size");
        {
            std::unique_lock<std::mutex> lock(mutex);
            changed.wait(lock, [&] { return failed || closing || size <= limit - pending; });
            if (failed || closing) throw std::runtime_error("Texture archive writer is unavailable");
            pending += size;
            peak = std::max(peak, pending);
        }
        UINT64 offset = 0;
        try
        {
            auto data = pack();
            if (data.size() != size) throw std::runtime_error("Packed texture size changed");
            std::lock_guard<std::mutex> lock(mutex);
            if (failed || closing || size > UINT64_MAX - admitted)
                throw std::runtime_error("Texture archive cannot admit a chunk");
            queue.push_back(std::move(data));
            offset = admitted;
            admitted += size;
        }
        catch (...)
        {
            {
                std::lock_guard<std::mutex> lock(mutex);
                pending -= size;
            }
            changed.notify_all();
            throw;
        }
        changed.notify_all();
        return offset;
    }

    bool WaitFor(UINT64 end)
    {
        std::unique_lock<std::mutex> lock(mutex);
        if (end > admitted) return false;
        return changed.wait_for(lock, std::chrono::seconds(8),
            [&] { return failed || writtenBytes >= end; }) && !failed;
    }

    size_t Finish()
    {
        Close();
        if (failed || pending) throw std::runtime_error("Texture archive was not completed");
        return peak;
    }
};
