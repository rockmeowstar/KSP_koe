#pragma once
#include "BufferedTextureArchive.h"
#include "TiledTextureResidency.h"
#include <array>
#include <cstring>
#include <memory>

class PackedMipArchive
{
    static constexpr size_t queueBudget = 64 * 1024 * 1024;
    static constexpr size_t chunkBudget = 4 * 1024 * 1024;
    static constexpr size_t maximumTexture = 128 * 1024 * 1024;
    using File = std::unique_ptr<void, decltype(&CloseHandle)>;
    static constexpr DWORD share = FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;
    File output, reader;
    BufferedTextureArchive writer;
    struct Unmap { void operator()(const char* value) const { UnmapViewOfFile(value); } };
    using View = std::unique_ptr<const char, Unmap>;
    File section{nullptr, CloseHandle};
    size_t mappedSize = 0;
public:
    struct Span { UINT64 offset; DWORD bytes; };
private:
    using Clock = std::chrono::steady_clock;
    struct WarmMapping
    {
        View view;
        std::vector<Span> ranges;
        Clock::time_point expires;
    };
    std::shared_ptr<const WarmMapping> warm;
    std::mutex prefetchMutex;
    std::condition_variable prefetchReady;
    std::vector<Span> pendingRanges;
    bool stopPrefetch = false;
    std::thread prefetchWorker;
    std::atomic<UINT> directRestores{0};

    void PrefetchLoop()
    {
        SYSTEM_INFO system{};
        GetSystemInfo(&system);
        const auto page = size_t(system.dwPageSize);
        auto expiry = Clock::time_point::max();
        for (;;)
        {
            std::vector<Span> batch;
            {
                std::unique_lock lock(prefetchMutex);
                if (!prefetchReady.wait_until(lock, expiry, [&] { return stopPrefetch || !pendingRanges.empty(); }))
                {
                    std::atomic_store(&warm, std::shared_ptr<const WarmMapping>{});
                    expiry = Clock::time_point::max();
                    continue;
                }
                if (stopPrefetch) return;
                batch.swap(pendingRanges);
                std::atomic_store(&warm, std::shared_ptr<const WarmMapping>{});
                expiry = Clock::time_point::max();
            }
            try
            {
                auto view = OpenView();
                if (!view || !page) continue;
                std::sort(batch.begin(), batch.end(), [](const Span& a, const Span& b) { return a.offset < b.offset; });
                std::vector<WIN32_MEMORY_RANGE_ENTRY> entries;
                entries.reserve(batch.size());
                for (const auto span : batch)
                    entries.push_back({const_cast<char*>(view.get() + span.offset), span.bytes});
                if (!PrefetchVirtualMemory(GetCurrentProcess(), entries.size(), entries.data(), 0)) continue;
                // Materialize the translations on this worker so a later
                // renderer upload does not take the soft page faults itself.
                const volatile char* pages = view.get();
                for (const auto span : batch)
                {
                    const auto limit = span.offset + span.bytes;
                    (void)pages[span.offset];
                    for (auto offset = (span.offset / page + 1) * page; offset < limit; offset += page)
                        (void)pages[offset];
                }
                const auto until = Clock::now() + std::chrono::seconds(12);
                std::lock_guard lock(prefetchMutex);
                if (pendingRanges.empty() && !stopPrefetch)
                {
                    std::shared_ptr<const WarmMapping> ready =
                        std::make_shared<WarmMapping>(WarmMapping{std::move(view), std::move(batch), until});
                    std::atomic_store(&warm, std::move(ready));
                    expiry = until;
                }
            }
            catch (const std::bad_alloc&) { /* Prefetch is optional. */ }
        }
    }

    static File Open(const wchar_t* path)
    {
        const auto handle = CreateFileW(path, GENERIC_WRITE, share, nullptr, CREATE_NEW,
            FILE_FLAG_SEQUENTIAL_SCAN | FILE_FLAG_DELETE_ON_CLOSE, nullptr);
        if (handle == INVALID_HANDLE_VALUE) throw std::runtime_error("Create temporary mip archive");
        return {handle, CloseHandle};
    }

    static File Reader(HANDLE output)
    {
        const auto handle = ReOpenFile(output, GENERIC_READ, share, FILE_FLAG_RANDOM_ACCESS);
        if (handle == INVALID_HANDLE_VALUE) throw std::runtime_error("Reopen mip archive for restore");
        return {handle, CloseHandle};
    }

public:
    struct Image
    {
        std::array<UINT, D3D11_REQ_MIP_LEVELS> rowPitch{}, rowCount{};
        std::vector<Span> slices;
        UINT mips = 0;
        size_t bytes = 0;
    };

    // Restoration runs on one renderer thread, appends may run concurrently.
    explicit PackedMipArchive(const wchar_t* path)
        : output(Open(path)), reader(Reader(output.get())), writer(output.get(), queueBudget) {}

    ~PackedMipArchive()
    {
        {
            std::lock_guard lock(prefetchMutex);
            stopPrefetch = true;
        }
        prefetchReady.notify_one();
        if (prefetchWorker.joinable()) prefetchWorker.join();
    }

private:
    static Image Describe(const D3D11_TEXTURE2D_DESC& desc)
    {
        if (!TiledTextureUpload::Eligible(desc))
            throw std::invalid_argument("Expected an eligible native image");
        const auto layout = TiledTextureUpload::StorageLayout(desc.Format);
        Image image;
        image.mips = desc.MipLevels;
        for (UINT mip = 0; mip < image.mips; ++mip)
        {
            image.rowPitch[mip] = layout.Units(desc.Width >> mip) * layout.bytes;
            image.rowCount[mip] = layout.Units(desc.Height >> mip);
            const auto size = size_t(image.rowPitch[mip]) * image.rowCount[mip];
            if (image.rowPitch[mip] > chunkBudget || size > maximumTexture - image.bytes)
                throw std::invalid_argument("Native image exceeds the archive budget");
            image.bytes += size;
        }
        return image;
    }

public:
    bool AppendPrefetchRanges(const Image& image, std::vector<Span>& ranges,
        size_t& remaining) const
    {
        if (!section || !image.bytes || image.bytes > remaining) return false;
        for (const auto span : image.slices)
            if (span.offset > mappedSize || span.bytes > mappedSize - span.offset) return false;
        for (const auto span : image.slices)
        {
            if (!ranges.empty() && ranges.back().offset + ranges.back().bytes == span.offset &&
                span.bytes <= MAXDWORD - ranges.back().bytes)
                ranges.back().bytes += span.bytes;
            else
                ranges.push_back(span);
        }
        remaining -= image.bytes;
        return true;
    }

    void QueuePrefetch(std::vector<Span> ranges)
    {
        if (ranges.empty()) return;
        {
            std::lock_guard lock(prefetchMutex);
            if (!prefetchWorker.joinable()) prefetchWorker = std::thread([this] { PrefetchLoop(); });
            pendingRanges.swap(ranges);
        }
        prefetchReady.notify_one();
    }

    Image RecordPacked(const D3D11_TEXTURE2D_DESC& desc, std::vector<char>& bytes,
        const D3D11_SUBRESOURCE_DATA* initial)
    {
        auto image = Describe(desc);
        if (bytes.size() != image.bytes) throw std::invalid_argument("Packed native image length changed");
        if (image.bytes > queueBudget) return Record(desc, initial);
        image.slices.reserve(1);
        const auto offset = writer.Append(image.bytes, [&] { return std::move(bytes); });
        image.slices.push_back({offset, static_cast<DWORD>(image.bytes)});
        return image;
    }

    Image Record(const D3D11_TEXTURE2D_DESC& desc, const D3D11_SUBRESOURCE_DATA* initial)
    {
        if (FAILED(TiledTextureUpload::Validate(desc, initial, desc.MipLevels)))
            throw std::invalid_argument("Expected an exact, complete native image");
        auto image = Describe(desc);
        image.slices.reserve(image.mips + image.bytes / chunkBudget);
        for (UINT mip = 0; mip < image.mips; ++mip)
        {
            const auto pitch = image.rowPitch[mip];
            const auto sourcePitch = initial[mip].SysMemPitch;
            const auto* start = static_cast<const char*>(initial[mip].pSysMem);
            const auto fit = static_cast<UINT>(chunkBudget / pitch);
            for (UINT row = 0; row < image.rowCount[mip];)
            {
                const auto rows = (std::min)(fit, image.rowCount[mip] - row);
                const auto size = rows * pitch;
                const auto* source = start + size_t(row) * sourcePitch;
                const auto offset = writer.Append(size, [=] {
                    std::vector<char> bytes(size);
                    if (sourcePitch == pitch) std::memcpy(bytes.data(), source, size);
                    else
                        for (UINT y = 0; y < rows; ++y)
                            std::memcpy(bytes.data() + size_t(y) * pitch, source + size_t(y) * sourcePitch, pitch);
                    return bytes;
                });
                image.slices.push_back({offset, size});
                row += rows;
            }
        }
        return image;
    }

    HRESULT Restore(const Image& image, TiledTextureResidency& residency, ID3D11Device2* device,
        ID3D11DeviceContext2* context)
    {
        std::array<D3D11_SUBRESOURCE_DATA, D3D11_REQ_MIP_LEVELS> mips{};
        // The archive may interleave writes from different loading threads.
        // Use the mapped bytes directly only when every row of a mip is contiguous.
        const auto prepared = std::atomic_load(&warm);
        const bool usable = prepared && Clock::now() < prepared->expires && Covers(*prepared, image);
        const auto scoped = usable ? View{} : OpenView();
        const auto* mapping = usable ? prepared->view.get() : scoped.get();
        if (mapping && MappedMips(image, mips, mapping))
        {
            const auto status = residency.Restore(device, context, mips.data(), image.mips);
            if (status == S_OK) ++directRestores;
            return status;
        }
        auto bytes = std::unique_ptr<char[]>(new char[image.bytes]);
        size_t cursor = 0;
        for (const auto span : image.slices)
        {
            if (span.bytes > image.bytes - cursor || !writer.WaitFor(span.offset + span.bytes)) return E_FAIL;
            LARGE_INTEGER position{};
            position.QuadPart = span.offset;
            if (!SetFilePointerEx(reader.get(), position, nullptr, FILE_BEGIN)) return HRESULT_FROM_WIN32(GetLastError());
            DWORD read = 0;
            if (!ReadFile(reader.get(), bytes.get() + cursor, span.bytes, &read, nullptr))
                return HRESULT_FROM_WIN32(GetLastError());
            if (read != span.bytes) return E_FAIL;
            cursor += read;
        }
        if (cursor != image.bytes || !image.mips || image.mips > image.rowPitch.size()) return E_INVALIDARG;
        cursor = 0;
        for (UINT mip = 0; mip < image.mips; ++mip)
        {
            const auto size = size_t(image.rowPitch[mip]) * image.rowCount[mip];
            if (!size || size > image.bytes - cursor) return E_INVALIDARG;
            mips[mip] = {bytes.get() + cursor, image.rowPitch[mip], 0};
            cursor += size;
        }
        if (cursor != image.bytes) return E_INVALIDARG;
        return residency.Restore(device, context, mips.data(), image.mips);
    }

    size_t Finish(bool mapArchive = true)
    {
        const auto peak = writer.Finish();
        LARGE_INTEGER length{};
        if (mapArchive && GetFileSizeEx(reader.get(), &length) && length.QuadPart > 0)
        {
            section.reset(CreateFileMappingW(reader.get(), nullptr, PAGE_READONLY, 0, 0, nullptr));
            if (section) mappedSize = static_cast<size_t>(length.QuadPart);
        }
        return peak;
    }

    UINT DirectRestores() const { return directRestores.load(std::memory_order_relaxed); }
    bool HasWarmMapping() const
    {
        return bool(std::atomic_load(&warm));
    }

private:
    static bool Covers(const WarmMapping& view, const Image& image)
    {
        for (const auto span : image.slices)
        {
            const auto found = std::find_if(view.ranges.begin(), view.ranges.end(), [span](const Span& range) {
                return range.offset <= span.offset && span.offset + span.bytes <= range.offset + range.bytes;
            });
            if (found == view.ranges.end()) return false;
        }
        return true;
    }

    // Keeping the section handle does not keep mapped archive pages in KSP's working set.
    View OpenView() const
    {
        return View(section ? static_cast<const char*>(MapViewOfFile(section.get(), FILE_MAP_READ, 0, 0, 0)) : nullptr);
    }

    bool MappedMips(const Image& image, std::array<D3D11_SUBRESOURCE_DATA, D3D11_REQ_MIP_LEVELS>& out,
        const char* mapping) const
    {
        if (!image.mips || image.mips > out.size()) return false;
        size_t index = 0, position = 0, used = 0;
        for (UINT mip = 0; mip < image.mips; ++mip)
        {
            size_t left = size_t(image.rowPitch[mip]) * image.rowCount[mip];
            if (!left || index >= image.slices.size()) return false;
            const UINT64 start = image.slices[index].offset + position;
            if (start > mappedSize || left > mappedSize - start) return false;
            out[mip] = {mapping + start, image.rowPitch[mip], 0};
            UINT64 next = start;
            while (left)
            {
                if (index >= image.slices.size()) return false;
                const auto span = image.slices[index];
                if (position >= span.bytes || span.offset + position != next) return false;
                const auto take = (std::min)(left, span.bytes - position);
                left -= take;
                next += take;
                position += take;
                used += take;
                if (position == span.bytes) { ++index; position = 0; }
            }
        }
        return used == image.bytes && index == image.slices.size();
    }
};
