#pragma once

#include <array>
#include <cstdint>

namespace koe
{
// Owner supplies the command buffer or encoder lifetime and all state invalidations.
template<class Handle, std::uint32_t Slots = 32>
class VertexBindingCache
{
public:
    static_assert(Slots > 0 && Slots <= 32, "Binding mask capacity");
    static constexpr std::uint32_t capacity = Slots;

    bool unchangedFirst(Handle buffer, std::uint64_t offset) noexcept
    {
        auto& previous = bindings[0];
        if ((known & 1u) && previous.buffer == buffer && previous.offset == offset) return true;
        previous = {buffer, offset};
        known |= 1u;
        return false;
    }

    template<class Offset>
    bool unchanged(std::uint32_t first, std::uint32_t count,
                   const Handle* buffers, const Offset* offsets) noexcept
    {
        if (!buffers || !offsets || count == 0 || first >= capacity || count > capacity - first)
        {
            clear();
            return false;
        }

        bool duplicate = true;
        for (std::uint32_t i = 0; i < count; ++i)
        {
            const auto slot = first + i;
            const auto bit = std::uint32_t{1} << slot;
            const auto buffer = buffers[i];
            const auto offset = static_cast<std::uint64_t>(offsets[i]);
            auto& previous = bindings[slot];
            if (!(known & bit) || previous.buffer != buffer || previous.offset != offset)
            {
                previous = {buffer, offset};
                duplicate = false;
            }
            known |= bit;
        }
        return duplicate;
    }

    void forget(std::uint32_t slot) noexcept
    {
        if (slot < capacity) known &= ~(std::uint32_t{1} << slot);
    }

    void clear() noexcept { known = 0; }

private:
    struct Binding
    {
        Handle buffer{};
        std::uint64_t offset{};
    };

    std::array<Binding, capacity> bindings{};
    std::uint32_t known{};
};
}
