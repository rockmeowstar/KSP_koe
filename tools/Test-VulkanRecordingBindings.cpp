// SPDX-License-Identifier: MIT
#include "../src/rendering/vulkan/RecordingBindings.h"
#include <algorithm>
#include <array>
#include <cstdio>
#include <cstdlib>
#include <random>
#include <vector>

using Full = koe::VertexBindingCache<std::uint64_t>;
using Compact = koe::RecordingBindings<std::uint64_t>;

int main()
{
    static_assert(sizeof(Compact) < sizeof(Full), "The common path must save memory");
    std::mt19937 rng(20261225);
    Full reference;
    Compact candidate;
    std::array<std::uint64_t, 32> ids{}, offsets{};
    for (unsigned iteration = 0; iteration < 1000000; ++iteration)
    {
        const auto first = rng() % 32;
        const auto count = 1 + rng() % (32 - first);
        if ((rng() & 63) == 0) { reference.clear(); candidate.clear(); }
        if ((rng() & 3) == 0) ++offsets[first + rng() % count];
        if ((rng() & 7) == 0) ++ids[first + rng() % count];
        auto* values = ids.data() + first;
        auto* positions = offsets.data() + first;
        if (reference.unchanged(first,count,values,positions) != candidate.unchanged(first,count,values,positions))
            return 1;
        if (reference.unchangedFirst(ids[0], offsets[0]) != candidate.unchangedFirst(ids[0], offsets[0]))
            return 2;
        if (iteration % 97 == 0)
        {
            if (candidate.unchanged(31,2,values,positions)) return 3;
            reference.clear();
        }
    }
    std::printf("1000000 ranges + first-slot checks matched, full=%zu compact=%zu bytes\n",
                sizeof(Full), sizeof(Compact));
}
