// SPDX-License-Identifier: MIT
#pragma once
#include "../VertexBindingCache.h"
#include <memory>
#include <new>

namespace koe
{
// Most Unity recordings use only the first four slots. Keep the overflow
// with the recording so subsequent frames can reuse the allocation.
template<class Handle>
class RecordingBindings
{
    static constexpr std::uint32_t local = 4;
    static constexpr std::uint32_t capacity = VertexBindingCache<Handle>::capacity;
    using Overflow = VertexBindingCache<Handle, capacity - local>;
    VertexBindingCache<Handle, local> head;
    std::unique_ptr<Overflow> tail;

public:
    bool unchangedFirst(Handle buffer, std::uint64_t offset) noexcept
    {
        return head.unchangedFirst(buffer, offset);
    }

    template<class Offset>
    bool unchanged(std::uint32_t first, std::uint32_t count, const Handle* buffers, const Offset* offsets) noexcept
    {
        if (!buffers || !offsets || !count || first >= capacity || count > capacity - first)
        {
            clear();
            return false;
        }
        if (first + count <= local) return head.unchanged(first, count, buffers, offsets);
        if (!tail)
        {
            tail.reset(new (std::nothrow) Overflow);
            if (!tail) { clear(); return false; }
        }
        if (first >= local) return tail->unchanged(first - local, count, buffers, offsets);
        const auto prefix = local - first;
        // Both halves must be updated even when the first is different.
        const bool lower = head.unchanged(first, prefix, buffers, offsets);
        const bool upper = tail->unchanged(0, count - prefix, buffers + prefix, offsets + prefix);
        return lower && upper;
    }

    void clear() noexcept
    {
        head.clear();
        if (tail) tail->clear();
    }
};
}
