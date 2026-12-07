#pragma once
#include <array>
#include <cstdint>
#include <cstring>
#include <immintrin.h>

namespace ParticleRead
{
using Particle = std::array<float, 33>;
constexpr size_t agePlane = 0x3c0, ratePlane = 0x3e0;

template<class T> T Read(const unsigned char* layout, size_t offset)
{
    T value;
    std::memcpy(&value, layout + offset, sizeof(value));
    return value;
}

inline bool Supports(const unsigned char* layout, int count, int offset)
{
    return count >= 16 && count <= 512 && offset >= 0 &&
        (Read<uint64_t>(layout, 0x7b0) & 0x0000ffffff00ffffULL) == 0x0101 &&
        Read<uint16_t>(layout, 0x7be) == 0 && layout[0x7c0] == 0 &&
        Read<int>(layout, 0x7c4) == 2;
}

struct Mask3Columns
{
    const float *x, *y, *z, *vx, *vy, *vz, *ax, *ay, *az;
    const float *a, *b, *c, *r, *spin, *size, *color, *seed, *age, *rate, *u, *v;
};

template<bool ShiftPosition>
__forceinline void EmitMask3(const Mask3Columns& source, Particle& particle, int i,
    float duration, float remaining, double dx, double dy, double dz)
{
    if constexpr (ShiftPosition)
    {
        particle[0] = float(double(source.x[i]) - dx);
        particle[1] = float(double(source.y[i]) - dy);
        particle[2] = float(double(source.z[i]) - dz);
    }
    else
    {
        particle[0] = source.x[i]; particle[1] = source.y[i]; particle[2] = source.z[i];
    }
    particle[3] = source.vx[i]; particle[4] = source.vy[i]; particle[5] = source.vz[i];
    particle[6] = source.ax[i]; particle[7] = source.ay[i]; particle[8] = source.az[i];
    particle[9] = particle[10] = particle[11] = 0.0f;
    particle[12] = source.a[i]; particle[13] = source.b[i]; particle[14] = source.c[i];
    particle[15] = particle[16] = 0.0f; particle[17] = source.r[i];
    particle[18] = particle[19] = 0.0f; particle[20] = source.spin[i];
    particle[21] = particle[22] = particle[23] = source.size[i];
    particle[24] = source.color[i]; particle[25] = source.seed[i];
    particle[27] = remaining;
    particle[28] = duration;
    constexpr uint32_t noMesh = UINT32_MAX;
    std::memcpy(particle.data() + 29, &noMesh, sizeof(noMesh));
    particle[30] = source.u[i]; particle[31] = source.v[i]; particle[32] = 0.0f;
}

template<bool ShiftPosition>
__forceinline void EmitMask3Scalar(const Mask3Columns& source, Particle& particle, int i,
    double dx, double dy, double dz)
{
    const float duration = 1.0f / source.rate[i];
    EmitMask3<ShiftPosition>(source, particle, i, duration, (1.0f - source.age[i] * 0.01f) * duration, dx, dy, dz);
}

template<bool ShiftPosition, bool TileLifetime = false>
__declspec(noinline) inline void ReadMask3Impl(const unsigned char* layout, Particle* output, int count, int offset,
    double dx = 0, double dy = 0, double dz = 0)
{
    if (count <= 0) return;
    const auto plane = [&](size_t index) { return Read<const float*>(layout, index) + offset; };
    const Mask3Columns source{
        plane(0x000), plane(0x020), plane(0x040), plane(0x060), plane(0x080), plane(0x0a0),
        plane(0x0c0), plane(0x0e0), plane(0x100), plane(0x180), plane(0x1a0), plane(0x1c0),
        plane(0x220), plane(0x280), plane(0x2a0), plane(0x360), plane(0x380),
        plane(agePlane), plane(ratePlane), plane(0x4e0), plane(0x500)
    };
    int i = 0;
    if constexpr (TileLifetime)
        if ((_mm_getcsr() & _MM_MASK_MASK) == _MM_MASK_MASK)
        {
            const auto one = _mm_set1_ps(1.0f), fraction = _mm_set1_ps(0.01f);
            const auto exponent = _mm_set1_epi32(0x7f800000);
            for (; count - i >= 4; i += 4)
            {
                const auto rates = _mm_loadu_ps(source.rate + i), ages = _mm_loadu_ps(source.age + i);
                const auto special = [&](auto value) {
                    return _mm_cmpeq_epi32(_mm_and_si128(_mm_castps_si128(value), exponent), exponent);
                };
                if (_mm_movemask_ps(_mm_castsi128_ps(_mm_or_si128(special(rates), special(ages)))))
                {
                    for (int lane = 0; lane < 4; ++lane)
                        EmitMask3Scalar<ShiftPosition>(source, output[i + lane], i + lane, dx, dy, dz);
                    continue;
                }
                const auto durations = _mm_div_ps(one, rates);
                const auto remaining = _mm_mul_ps(_mm_sub_ps(one, _mm_mul_ps(ages, fraction)), durations);
                float durationRows[4], remainingRows[4];
                _mm_storeu_ps(durationRows, durations);
                _mm_storeu_ps(remainingRows, remaining);
                for (int lane = 0; lane < 4; ++lane)
                    EmitMask3<ShiftPosition>(source, output[i + lane], i + lane, durationRows[lane],
                        remainingRows[lane], dx, dy, dz);
            }
        }
    for (; i < count; ++i) EmitMask3Scalar<ShiftPosition>(source, output[i], i, dx, dy, dz);
}

inline void ReadMask3(const unsigned char* layout, Particle* output, int count, int offset)
{
    ReadMask3Impl<false>(layout, output, count, offset);
}
}
