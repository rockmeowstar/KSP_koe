// SPDX-License-Identifier: MIT
#pragma once

#include "../VertexBindingCache.h"
#include <array>
#include <cstddef>
#include <cstring>
#include <cstdint>

namespace koe
{
// A pass owner must route all mutations of the tracked argument tables here.
// Use a fresh instance for each encoder, including parallel sub-encoders.
class MetalRenderBindings
{
public:
    enum class Stage { Vertex, Fragment };
    static constexpr std::size_t slotCount = 31;
    static constexpr std::size_t byteCapacity = 128;

    bool bindBuffer(Stage stage, void* buffer, std::size_t offset, std::size_t slot) noexcept
    {
        auto& table = stages[static_cast<unsigned>(stage)];
        if (slot >= slotCount) { table.clear(); return true; }
        table.forgetBytes(slot);
        if (slot == 0) return !table.buffers.unchangedFirst(buffer, offset);
        return !table.buffers.unchanged(static_cast<std::uint32_t>(slot), 1, &buffer, &offset);
    }

    bool bindBytes(Stage stage, const void* data, std::size_t count, std::size_t slot) noexcept
    {
        auto& table = stages[static_cast<unsigned>(stage)];
        if (slot >= slotCount) { table.clear(); return true; }
        table.buffers.forget(static_cast<std::uint32_t>(slot));
        if (!data || count == 0 || count > byteCapacity) { table.forgetBytes(slot); return true; }
        // Two short arguments can alternate without evicting each other.
        // A larger argument owns the entire arena until the next short write.
        const auto half = byteCapacity / 2;
        if (count > half)
        {
            if (table.entries[0].matches(slot, count, table.bytes.data(), data)) return false;
            table.entries[1].slot = slotCount;
            table.store(0, slot, data, count);
            return true;
        }
        if (table.entries[0].count > half) table.entries[0] = {};
        unsigned index = table.next;
        for (unsigned i = 0; i < 2; ++i)
        {
            const auto& entry = table.entries[i];
            if (entry.slot == slot)
            {
                if (entry.matches(slot, count, table.bytes.data() + i * half, data)) return false;
                index = i;
                break;
            }
            if (entry.slot == slotCount) index = i;
        }
        table.store(index, slot, data, count);
        table.next = 1 - index;
        return true;
    }

    void invalidateSlot(Stage stage, std::size_t slot) noexcept
    {
        auto& table = stages[static_cast<unsigned>(stage)];
        if (slot >= slotCount) { table.clear(); return; }
        table.buffers.forget(static_cast<std::uint32_t>(slot));
        table.forgetBytes(slot);
    }

    void invalidateTables() noexcept
    {
        for (auto& table : stages) table.clear();
    }

private:
    struct Arguments
    {
        VertexBindingCache<void*> buffers;
        std::array<unsigned char, byteCapacity> bytes{};
        struct Entry
        {
            std::uint8_t slot = slotCount;
            std::uint8_t count{};

            bool matches(std::size_t key, std::size_t length, const void* saved, const void* data) const noexcept
            {
                return slot == key && count == length && std::memcmp(saved, data, length) == 0;
            }
        };
        static_assert(byteCapacity <= UINT8_MAX && slotCount <= UINT8_MAX, "Metal argument metadata overflow");
        Entry entries[2];
        unsigned next{};

        void store(unsigned index, std::size_t slot, const void* data, std::size_t count) noexcept
        {
            std::memcpy(bytes.data() + index * (byteCapacity / 2), data, count);
            entries[index] = {static_cast<std::uint8_t>(slot), static_cast<std::uint8_t>(count)};
        }

        void forgetBytes(std::size_t slot) noexcept
        {
            for (auto& entry : entries)
                if (entry.slot == slot) entry = {};
        }

        void clear() noexcept
        {
            buffers.clear();
            for (auto& entry : entries) entry = {};
        }
    };

    Arguments stages[2];
};
}
