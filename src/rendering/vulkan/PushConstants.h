// SPDX-License-Identifier: MIT
#pragma once

#include <vulkan/vulkan.h>
#include <array>
#include <cstdint>
#include <cstring>

namespace koe
{
struct PushConstants
{
    VkPipelineLayout layout{};
    std::uint64_t generation{};
    VkShaderStageFlags stages{};
    // One bit for every initialized four-byte word of the tracked range.
    std::uint32_t valid{};
    std::array<unsigned char, 128> bytes{};

    bool unchanged(VkPipelineLayout newLayout, std::uint64_t epoch, VkShaderStageFlags newStages,
                   std::uint32_t newOffset, std::uint32_t count, const void* data)
    {
        if (!data || count == 0 || (newOffset | count) % 4 != 0 ||
            newOffset >= bytes.size() || count > bytes.size() - newOffset)
        {
            valid = 0;
            return false;
        }
        if (layout != newLayout || generation != epoch || stages != newStages)
        {
            valid = 0;
            layout = newLayout;
            generation = epoch;
            stages = newStages;
        }
        // Shift a 64-bit value so the full 128-byte update is well-defined.
        const auto mask = static_cast<std::uint32_t>(((std::uint64_t{1} << (count / 4)) - 1) << (newOffset / 4));
        auto* destination = bytes.data() + newOffset;
        // Scalar material properties are the common case. Both pointers may
        // be unaligned, so use fixed-size copies instead of pointer casts.
        if (count == 4)
        {
            std::uint32_t incoming, previous;
            std::memcpy(&incoming, data, 4);
            std::memcpy(&previous, destination, 4);
            if ((valid & mask) && previous == incoming) return true;
            std::memcpy(destination, &incoming, 4);
            valid |= mask;
            return false;
        }
        if ((valid & mask) == mask && std::memcmp(destination, data, count) == 0) return true;
        std::memcpy(destination, data, count);
        valid |= mask;
        return false;
    }
};
}
