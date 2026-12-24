// SPDX-License-Identifier: MIT
#pragma once

#include "../VertexBindingCache.h"
#include <array>
#include <cstddef>
#include <cstring>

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
        if (table.byteSlot == slot && table.byteCount == count &&
            std::memcmp(table.bytes.data(), data, count) == 0) return false;
        std::memcpy(table.bytes.data(), data, count);
        table.byteSlot = slot;
        table.byteCount = count;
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
        std::size_t byteSlot = slotCount;
        std::size_t byteCount{};

        void forgetBytes(std::size_t slot) noexcept
        {
            if (byteSlot == slot) byteSlot = slotCount;
        }

        void clear() noexcept
        {
            buffers.clear();
            byteSlot = slotCount;
        }
    };

    Arguments stages[2];
};
}
