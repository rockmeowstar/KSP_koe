// SPDX-License-Identifier: MIT
#pragma once
#include "MetalRenderBindings.h"

namespace koe
{
// Inline matrix arrays are distinct from Metal buffer bindings. A pass retaining
// a bank must submit ALL writes through this object, including resource changes.
class MetalTransformBank
{
public:
    static constexpr std::size_t matrixBytes = 16 * sizeof(float);
    static constexpr std::size_t capacity = 24 * matrixBytes;

    static bool eligible(const void* data, std::size_t size, std::size_t slot) noexcept
    {
        return data && slot < MetalRenderBindings::slotCount && size > MetalRenderBindings::byteCapacity &&
            size <= capacity && size % matrixBytes == 0;
    }

    // The owner invalidates ordinary buffer/short-argument state for this slot first.
    bool changed(const void* data, std::size_t size, std::size_t slot) noexcept
    {
        if (!eligible(data, size, slot))
        {
            forget(slot);
            return true;
        }
        if (slot == bound && size == used && std::memcmp(bytes, data, size) == 0) return false;
        std::memcpy(bytes, data, size);
        bound = slot;
        used = size;
        return true;
    }

    void forget(std::size_t slot) noexcept
    {
        if (slot == bound || slot >= MetalRenderBindings::slotCount) clear();
    }

    void clear() noexcept { used = 0; }

private:
    // Do not clear the matrix payload or compare beyond used, even after a shorter write.
    unsigned char bytes[capacity];
    std::size_t bound = MetalRenderBindings::slotCount, used = 0;
};
}
