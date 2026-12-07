#pragma once
#include "ParticleReadKernel.h"

namespace RegisteredParticleReadTiles
{
using ParticleRead::Particle;
using ParticleRead::Mask3Columns;

__forceinline __m128 Translate(__m128 positions, __m128d offset)
{
    const auto lo = _mm_cvtpd_ps(_mm_sub_pd(_mm_cvtps_pd(positions), offset));
    const auto hi = _mm_cvtpd_ps(_mm_sub_pd(_mm_cvtps_pd(_mm_movehl_ps(positions, positions)), offset));
    return _mm_movelh_ps(lo, hi);
}

__forceinline void Scatter(Particle* rows, int field, __m128 a, __m128 b, __m128 c, __m128 d)
{
    _MM_TRANSPOSE4_PS(a, b, c, d);
    _mm_storeu_ps(rows[0].data() + field, a);
    _mm_storeu_ps(rows[1].data() + field, b);
    _mm_storeu_ps(rows[2].data() + field, c);
    _mm_storeu_ps(rows[3].data() + field, d);
}

__forceinline void ScatterColorSeed(Particle* rows, __m128 color, __m128 seed, __m128 remaining)
{
    const auto first = _mm_unpacklo_ps(color, seed);
    const auto second = _mm_unpackhi_ps(color, seed);
    const auto store = [&](int lane, __m128 pair, __m128 life) {
        _mm_storel_epi64(reinterpret_cast<__m128i*>(rows[lane].data() + 24), _mm_castps_si128(pair));
        _mm_store_ss(rows[lane].data() + 27, life);
    };
    store(0, first, remaining);
    store(1, _mm_movehl_ps(first, first), _mm_shuffle_ps(remaining, remaining, 0x55));
    store(2, second, _mm_movehl_ps(remaining, remaining));
    store(3, _mm_movehl_ps(second, second), _mm_shuffle_ps(remaining, remaining, 0xff));
}

__declspec(noinline) inline void ReadShifted(const unsigned char* layout, Particle* output, int count, int offset,
    double dx, double dy, double dz)
{
    if (count <= 0) return;
    const auto plane = [&](size_t at) { return ParticleRead::Read<const float*>(layout, at) + offset; };
    const Mask3Columns source{
        plane(0x000), plane(0x020), plane(0x040), plane(0x060), plane(0x080), plane(0x0a0),
        plane(0x0c0), plane(0x0e0), plane(0x100), plane(0x180), plane(0x1a0), plane(0x1c0),
        plane(0x220), plane(0x280), plane(0x2a0), plane(0x360), plane(0x380),
        plane(ParticleRead::agePlane), plane(ParticleRead::ratePlane), plane(0x4e0), plane(0x500)
    };
    int i = 0;
    if ((_mm_getcsr() & _MM_MASK_MASK) == _MM_MASK_MASK)
    {
        const auto x = _mm_set1_pd(dx), y = _mm_set1_pd(dy), z = _mm_set1_pd(dz);
        const auto zero = _mm_setzero_ps(), one = _mm_set1_ps(1), fraction = _mm_set1_ps(.01f);
        const auto noMesh = _mm_castsi128_ps(_mm_set1_epi32(-1));
        const auto exponent = _mm_set1_epi32(0x7f800000);
        const auto special = [&](auto value) {
            return _mm_cmpeq_epi32(_mm_and_si128(_mm_castps_si128(value), exponent), exponent);
        };
        for (; count - i >= 4; i += 4)
        {
            const auto column = [i](const float* input) { return _mm_loadu_ps(input + i); };
            const auto rate = column(source.rate), age = column(source.age);
            if (_mm_movemask_ps(_mm_castsi128_ps(_mm_or_si128(special(rate), special(age)))))
            {
                for (int lane = 0; lane < 4; ++lane)
                    ParticleRead::EmitMask3Scalar<true>(source, output[i + lane], i + lane, dx, dy, dz);
                continue;
            }
            Particle* const row = output + i;
            const auto duration = _mm_div_ps(one, rate);
            const auto remaining = _mm_mul_ps(_mm_sub_ps(one, _mm_mul_ps(age, fraction)), duration);
            Scatter(row, 0, Translate(column(source.x), x), Translate(column(source.y), y),
                    Translate(column(source.z), z), column(source.vx));
            Scatter(row, 4, column(source.vy), column(source.vz), column(source.ax), column(source.ay));
            Scatter(row, 8, column(source.az), zero, zero, zero);
            Scatter(row, 12, column(source.a), column(source.b), column(source.c), zero);
            Scatter(row, 16, zero, column(source.r), zero, zero);
            const auto size = column(source.size);
            Scatter(row, 20, column(source.spin), size, size, size);
            // Slot 26 is not part of the Unity layout's writes.
            ScatterColorSeed(row, column(source.color), column(source.seed), remaining);
            Scatter(row, 28, duration, noMesh, column(source.u), column(source.v));
            for (int lane = 0; lane < 4; ++lane) row[lane][32] = 0;
        }
    }
    for (; i < count; ++i)
        ParticleRead::EmitMask3Scalar<true>(source, output[i], i, dx, dy, dz);
}
}
