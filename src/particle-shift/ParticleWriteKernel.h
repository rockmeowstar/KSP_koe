#pragma once
#include <immintrin.h>
#include <limits>
#include "ParticleReadKernel.h"

namespace ParticleWrite
{
using ParticleRead::Particle;
using ParticleRead::Read;

template<bool vectorLifetime>
inline void WriteLifetime(const Particle* input, float* age, float* rate, int start, int stop)
{
    const auto scalar = [&](int i)
    {
        const float duration = input[i][28], remaining = input[i][27];
        if (duration == 0.0f || duration == std::numeric_limits<float>::infinity()) age[i] = 0.0f;
        else if (remaining <= 0.0f)
        {
            constexpr uint32_t expired = 0x42c80001;
            std::memcpy(age + i, &expired, sizeof(expired));
        }
        else age[i] = ((duration - remaining) / duration) * 100.0f;
        rate[i] = 1.0f / duration;
    };
    int i = start;
    if constexpr (vectorLifetime)
    {
        const auto zero = _mm_setzero_ps(), one = _mm_set1_ps(1.0f);
        const auto expired = _mm_castsi128_ps(_mm_set1_epi32(0x42c80001));
        const auto select = [](__m128 mask, __m128 yes, __m128 no)
        {
            return _mm_or_ps(_mm_and_ps(mask, yes), _mm_andnot_ps(mask, no));
        };
        // Keep the stock scalar evaluation if the caller enabled FP traps.
        if ((_mm_getcsr() & _MM_MASK_MASK) == _MM_MASK_MASK)
            for (; stop - i >= 4; i += 4)
            {
                const auto duration = _mm_set_ps(input[i+3][28], input[i+2][28], input[i+1][28], input[i][28]);
                const auto remaining = _mm_set_ps(input[i+3][27], input[i+2][27], input[i+1][27], input[i][27]);
                const auto exponent = _mm_set1_epi32(0x7f800000);
                const auto durationBits = _mm_and_si128(_mm_castps_si128(duration), exponent);
                const auto remainingBits = _mm_and_si128(_mm_castps_si128(remaining), exponent);
                const auto special = _mm_or_si128(_mm_cmpeq_epi32(durationBits, exponent),
                    _mm_cmpeq_epi32(remainingBits, exponent));
                if (_mm_movemask_ps(_mm_castsi128_ps(special)))
                {
                    for (int lane = 0; lane < 4; ++lane) scalar(i + lane);
                    continue;
                }
                const auto unbounded = _mm_cmpeq_ps(duration, zero);
                const auto ended = _mm_andnot_ps(unbounded, _mm_cmple_ps(_mm_andnot_ps(unbounded, remaining), zero));
                const auto skip = _mm_or_ps(unbounded, ended);
                const auto safeDuration = select(skip, one, duration);
                const auto safeRemaining = select(skip, one, remaining);
                const auto normalized = _mm_mul_ps(_mm_div_ps(_mm_sub_ps(safeDuration, safeRemaining), safeDuration),
                    _mm_set1_ps(100.0f));
                _mm_storeu_ps(age + i, _mm_andnot_ps(unbounded, select(ended, expired, normalized)));
                _mm_storeu_ps(rate + i, _mm_div_ps(one, duration));
            }
    }
    for (; i < stop; ++i) scalar(i);
}

// Layout mask 3 and two custom channels. Copy just the columns this layout
// owns, in groups large enough for aligned four-lane destination writes.
constexpr std::array<size_t, 19> planeOffsets{
    0x000,0x020,0x040,0x060,0x080,0x0a0,0x0c0,0x0e0,0x100,
    0x180,0x1a0,0x1c0,0x220,0x280,0x2a0,0x360,0x380,0x4e0,0x500
};
constexpr std::array<size_t, 19> sourceFields{0,1,2,3,4,5,6,7,8,12,13,14,17,20,21,24,25,30,31};

template<unsigned lanes>
inline void Store4(const Particle* input, int row, int field, float* const* planes)
{
    auto a = _mm_loadu_ps(input[row].data() + field);
    auto b = _mm_loadu_ps(input[row + 1].data() + field);
    auto c = _mm_loadu_ps(input[row + 2].data() + field);
    auto d = _mm_loadu_ps(input[row + 3].data() + field);
    _MM_TRANSPOSE4_PS(a, b, c, d);
    if constexpr (lanes >= 1) _mm_storeu_ps(planes[0] + row, a);
    if constexpr (lanes >= 2) _mm_storeu_ps(planes[1] + row, b);
    if constexpr (lanes >= 3) _mm_storeu_ps(planes[2] + row, c);
    if constexpr (lanes >= 4) _mm_storeu_ps(planes[3] + row, d);
}

inline void StoreColumn(const Particle* input, int row, int field, float* plane)
{
    _mm_storeu_ps(plane + row, _mm_set_ps(input[row + 3][field], input[row + 2][field],
        input[row + 1][field], input[row][field]));
}

__declspec(noinline) inline void CopyMask3(unsigned char* layout, const Particle* input, int count, int offset)
{
    if (count <= 0) return;
    std::array<float*, planeOffsets.size()> planes;
    for (size_t column = 0; column < planes.size(); ++column)
        planes[column] = Read<float*>(layout, planeOffsets[column]) + offset;
    const auto* output = planes.data();
    int row = 0;
    for (; count - row >= 4; row += 4)
    {
        Store4<4>(input, row, 0, output);
        Store4<4>(input, row, 4, output + 4);
        StoreColumn(input, row, 8, output[8]);
        Store4<3>(input, row, 12, output + 9);
        StoreColumn(input, row, 17, output[12]);
        Store4<2>(input, row, 20, output + 13);
        Store4<2>(input, row, 24, output + 15);
        StoreColumn(input, row, 30, output[17]);
        StoreColumn(input, row, 31, output[18]);
    }
    for (; row < count; ++row)
        for (size_t column = 0; column < planes.size(); ++column)
            output[column][row] = input[row][sourceFields[column]];
    WriteLifetime<true>(input, Read<float*>(layout, 0x3c0) + offset,
        Read<float*>(layout, 0x3e0) + offset, 0, count);
}
}
