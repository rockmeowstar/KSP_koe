// SPDX-License-Identifier: MIT
#include "../src/rendering/vulkan/PushConstants.h"
#include <cstdlib>
#include <iostream>
#include <random>

int main()
{
    koe::PushConstants cache;
    auto layout = VkPipelineLayout{};
    const auto vs = VK_SHADER_STAGE_VERTEX_BIT;
    const auto fs = VK_SHADER_STAGE_FRAGMENT_BIT;
    std::array<std::uint32_t, 33> values{};
    auto require = [](bool result) { if (!result) std::abort(); };
    require(!cache.unchanged(layout, 0, vs, 0, 128, values.data()));
    require(cache.unchanged(layout, 0, vs, 124, 4, values.data()));
    require(!cache.unchanged(layout, 0, fs, 124, 4, values.data()));
    require(!cache.unchanged(layout, 0, vs, 124, 4, values.data()));
    require(!cache.unchanged(layout, 1, vs, 124, 4, values.data()));
    require(!cache.unchanged(layout, 1, vs, 124, 8, values.data()));
    require(!cache.unchanged(layout, 1, vs, 124, 4, values.data()));
    require(!cache.unchanged(layout, 1, vs, 0, 132, values.data()));
    require(!cache.unchanged(layout, 1, vs, UINT32_MAX - 3, 8, values.data()));

    // Compare all decisions to a per-word reference independent of the mask.
    std::mt19937 rng(12345);
    std::array<std::uint32_t, 32> reference{};
    std::array<bool, 32> valid{};
    std::uint64_t epoch = 2;
    unsigned hits = 0;
    for (unsigned i = 0; i < 1000000; ++i)
    {
        if (rng() % 100 == 0) { ++epoch; valid.fill(false); }
        auto first = rng() % 32;
        auto words = 1 + rng() % (32 - first);
        bool same = true;
        for (unsigned k = first; k < first + words; ++k)
        {
            if ((rng() & 7) == 0) values[k] = rng();
            if (!valid[k] || values[k] != reference[k]) same = false;
            valid[k] = true;
            reference[k] = values[k];
        }
        require(cache.unchanged(layout, epoch, vs, 4 * first, 4 * words, values.data() + first) == same);
        hits += same;
    }
    std::cout << "1000000 updates, " << hits << " redundant, " << sizeof(cache) << " bytes per active cache\n";
}
