// SPDX-License-Identifier: MIT
#pragma once

#include <cstdint>
#include <cstring>

namespace koe
{
// One linked program per context. All location aliases must be covered by
// the owner. A relink, an external writer or a context change ends the scope.
class UniformVectorReplay
{
  public:
    static constexpr unsigned locations = 256;
    static constexpr unsigned lanes = 4;

    void clear() noexcept
    {
        for (auto &word : valid)
            word = 0;
    }

    bool unchanged(int location, int count, const float *data) noexcept
    {
        if (location == -1 || count == 0)
            return false;
        if (!data || static_cast<unsigned>(location) >= locations || count < 1 || count > 4 ||
            static_cast<unsigned>(location) + count > locations)
        {
            clear();
            return false;
        }
        const unsigned start = static_cast<unsigned>(location);
        auto &word = valid[start / 64];
        const unsigned shift = start % 64;
        const auto size = sizeof(float) * lanes * count;
        if (shift + count > 64)
        {
            // Rare split packets still populate both halves. Never shift by 64.
            word |= ~std::uint64_t{0} << shift;
            valid[start / 64 + 1] |= (std::uint64_t{1} << (shift + count - 64)) - 1;
        }
        else
        {
            const auto mask = ((std::uint64_t{1} << count) - 1) << shift;
            if ((word & mask) == mask && !std::memcmp(values + start * lanes, data, size))
                return true;
            word |= mask;
        }
        // Signed zero and NaN payloads are significant shader inputs.
        std::memcpy(values + start * lanes, data, size);
        return false;
    }

  private:
    std::uint64_t valid[locations / 64]{};
    float values[locations * lanes];
};
} // namespace koe
