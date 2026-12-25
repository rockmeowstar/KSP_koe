// SPDX-License-Identifier: MIT
#include "../src/rendering/opengl/UniformVectorReplay.h"
#include <array>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>

static void Check(bool value, const char *message)
{
    if (!value)
    {
        std::fprintf(stderr, "%s\n", message);
        std::exit(1);
    }
}

int main()
{
    koe::UniformVectorReplay bank;
    std::array<float, 16> color{};
    Check(!bank.unchanged(3, 1, color.data()), "first zero");
    Check(bank.unchanged(3, 1, color.data()), "repeat zero");
    color[0] = -0.0f;
    Check(!bank.unchanged(3, 1, color.data()), "changed sign bit");
    std::uint32_t data = 0x7fc00077U;
    std::memcpy(color.data(), &data, sizeof(data));
    Check(!bank.unchanged(3, 1, color.data()), "new NaN");
    Check(bank.unchanged(3, 1, color.data()), "same NaN");
    ++data;
    std::memcpy(color.data(), &data, sizeof(data));
    Check(!bank.unchanged(3, 1, color.data()), "NaN payload changed");
    bank.clear();
    Check(!bank.unchanged(63, 2, color.data()), "split two-word upload");
    Check(bank.unchanged(64, 1, color.data() + 4), "second split location");
    Check(!bank.unchanged(63, 1, color.data() + 4), "overlap mutation");
    Check(!bank.unchanged(253, 4, color.data()), "past end");
    Check(!bank.unchanged(64, 1, color.data() + 4), "wide upload invalidation");
    Check(!bank.unchanged(7, 1, nullptr), "missing input");
    Check(!bank.unchanged(7, 1, color.data()), "post reset");
    Check(!bank.unchanged(-1, 1, nullptr), "ignored location");
    Check(bank.unchanged(7, 1, color.data()), "ignored no-op");

    std::array<std::array<float, 4>, 256> reference{};
    std::array<bool, 256> seen{};
    std::uint32_t random = 1;
    auto next = [&]()
    {
        random = 1664525 * random + 1013904223;
        return random >> 8;
    };
    unsigned hits = 0;
    bank.clear();
    for (unsigned i = 0; i < 1000000; ++i)
    {
        if (next() % 127 == 0)
        {
            seen.fill(false);
            bank.clear();
        }
        unsigned count = next() % 4 + 1;
        unsigned start = next() % (257 - count);
        bool same = true;
        for (unsigned j = 0; j < count; ++j)
        {
            auto &slot = reference[start + j];
            if (!seen[start + j] || !(next() % 3))
            {
                slot[0] = static_cast<float>(next());
                same = false;
            }
            std::memcpy(color.data() + 4 * j, slot.data(), sizeof(slot));
            seen[start + j] = true;
        }
        if (bank.unchanged(start, count, color.data()))
        {
            Check(same, "suppressed changed content");
            ++hits;
        }
    }
    Check(hits > 60000, "unexpectedly low replay rate");
    std::printf("Uniform reference PASS 1000000 hits=%u bytes=%zu\n", hits, sizeof(bank));
}
