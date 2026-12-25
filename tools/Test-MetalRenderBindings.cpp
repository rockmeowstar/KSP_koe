// SPDX-License-Identifier: MIT
#include "../src/rendering/metal/MetalRenderBindings.h"

#include <array>
#include <cstdlib>
#include <iostream>
#include <random>

using Cache = koe::MetalRenderBindings;
using Stage = Cache::Stage;

struct Binding
{
    void* buffer{};
    std::size_t offset{};
    std::size_t bytes{};
    std::array<unsigned char, Cache::byteCapacity + 1> data{};

    bool operator==(const Binding& other) const
    {
        return buffer == other.buffer && offset == other.offset && bytes == other.bytes && data == other.data;
    }
};

void Require(bool condition, const char* detail)
{
    if (!condition) { std::cerr << detail << '\n'; std::exit(1); }
}

int main()
{
    Cache pass;
    int buffer = 0;
    Require(pass.bindBuffer(Stage::Vertex, &buffer, 0, 2), "First set forwarded");
    Require(!pass.bindBuffer(Stage::Vertex, &buffer, 0, 2), "Duplicate vertex buffer discarded");
    Require(pass.bindBuffer(Stage::Fragment, &buffer, 0, 2), "Fragment state is independent");
    Require(pass.bindBuffer(Stage::Vertex, &buffer, 32, 2), "New offset forwarded");
    pass.invalidateSlot(Stage::Vertex, 2);
    Require(pass.bindBuffer(Stage::Vertex, &buffer, 32, 2), "Offset or table mutation invalidates the slot");
    Require(pass.bindBytes(Stage::Vertex, &buffer, sizeof(buffer), 2), "Inline data replaces the buffer");
    Require(!pass.bindBytes(Stage::Vertex, &buffer, sizeof(buffer), 2), "Exact inline data can be reused");
    buffer = 1;
    Require(pass.bindBytes(Stage::Vertex, &buffer, sizeof(buffer), 2), "Bytes are compared by value");
    Require(pass.bindBuffer(Stage::Vertex, &buffer, 32, 2), "Buffer after inline bytes is forwarded");
    pass.invalidateTables();
    Require(pass.bindBuffer(Stage::Fragment, &buffer, 0, 2), "Indirect execution invalidates all tracked state");
    Cache nextPass;
    Require(nextPass.bindBuffer(Stage::Vertex, &buffer, 32, 2), "New encoder at the same address can rebind");

    std::array<unsigned char, Cache::byteCapacity + 1> block{};
    Cache alternating;
    unsigned sent = 0;
    for (unsigned i = 0; i < 10000; ++i)
        sent += alternating.bindBytes(Stage::Vertex, block.data(), 64, i % 2);
    Require(sent == 2, "Alternating 64-byte arguments need two sends");
    Require(alternating.bindBytes(Stage::Vertex, block.data(), 128, 3), "Full bank replaces both slots");
    Require(!alternating.bindBytes(Stage::Vertex, block.data(), 128, 3), "Full bank reuse");
    Require(alternating.bindBytes(Stage::Vertex, block.data(), 64, 0), "Large write evicts first slot");
    Require(alternating.bindBytes(Stage::Vertex, block.data(), 64, 1), "Large write evicts second slot");
    Require(alternating.bindBytes(Stage::Vertex, block.data(), 65, 1), "65 bytes require both banks");
    Require(alternating.bindBytes(Stage::Vertex, block.data(), 129, 1), "Oversize write passes through");
    Require(alternating.bindBytes(Stage::Vertex, block.data(), 65, 1), "Oversize write invalidates old data");
    std::cout << "Alternating blocks: " << sent << " sends for 10000 updates\n";

    using Tables = std::array<std::array<Binding, Cache::slotCount>, 2>;
    Tables reference{}, filtered{};
    Cache replay;
    std::mt19937 random(0x9f259b73);
    unsigned int candidates[7]{};
    unsigned int kept = 0, skipped = 0;
    constexpr unsigned int steps = 1000000;
    for (unsigned int i = 0; i < steps; ++i)
    {
        const auto stage = random() % 2;
        const auto slot = random() % Cache::slotCount;
        const auto operation = random() % 16;
        auto& expected = reference[stage][slot];
        auto& actual = filtered[stage][slot];
        bool forward = true;
        if (operation < 8)
        {
            if (operation < 4 || expected.bytes)
            {
                expected = {};
                expected.buffer = &candidates[random() % 7];
                expected.offset = random() % 8 * 256;
            }
            forward = replay.bindBuffer(static_cast<Stage>(stage), expected.buffer, expected.offset, slot);
        }
        else if (operation < 13)
        {
            if (operation != 12 || expected.bytes == 0)
            {
                expected = {};
                expected.bytes = 1 + random() % expected.data.size();
                expected.data[expected.bytes - 1] = static_cast<unsigned char>(random());
            }
            forward = replay.bindBytes(static_cast<Stage>(stage), expected.data.data(), expected.bytes, slot);
        }
        else if (operation < 15)
        {
            expected = {};
            expected.buffer = &candidates[random() % 7];
            replay.invalidateSlot(static_cast<Stage>(stage), slot);
        }
        else
        {
            replay.invalidateTables();
            reference = filtered = {};
        }
        if (forward) { actual = expected; ++kept; }
        else ++skipped;
        Require(actual == expected, "Cached Metal arguments diverged from serial commands");
    }
    Require(kept + skipped == steps && skipped > 0, "No useful cache coverage");
    std::cout << "Metal replay: " << steps << " matched operations, " << skipped << " omitted calls, "
        << sizeof(Cache) << " bytes of command state per encoder\n";
}
