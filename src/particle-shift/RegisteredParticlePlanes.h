#pragma once
#include <limits>
#include <immintrin.h>
#include "ParticleReadKernel.h"
#include "ParticleWriteKernel.h"

namespace RegisteredParticlePlanes
{
__declspec(noinline) inline void WriteShiftOnly(unsigned char* layout, const ParticleRead::Particle* buffer,
    int count, int offset)
{
    const auto plane = [&](size_t at) { return ParticleRead::Read<float*>(layout, at) + offset; };
    float* const coordinates[]{plane(0x000), plane(0x020), plane(0x040)};
    int i = 0;
    for (; count - i >= 4; i += 4)
        ParticleWrite::Store4<3>(buffer, i, 0, coordinates);
    for (; i < count; ++i)
        for (int axis = 0; axis < 3; ++axis)
            coordinates[axis][i] = buffer[i][axis];
    ParticleWrite::WriteLifetime<true>(buffer, plane(ParticleRead::agePlane),
        plane(ParticleRead::ratePlane), 0, count);
}

inline void ShiftPlane(float* plane, int count, double offset)
{
    const auto correction = _mm_set1_pd(offset);
    int i = 0;
    for (; count - i >= 4; i += 4)
    {
        const auto positions = _mm_loadu_ps(plane + i);
        const auto low = _mm_sub_pd(_mm_cvtps_pd(positions), correction);
        const auto high = _mm_sub_pd(_mm_cvtps_pd(_mm_movehl_ps(positions, positions)), correction);
        _mm_storeu_ps(plane + i, _mm_movelh_ps(_mm_cvtpd_ps(low), _mm_cvtpd_ps(high)));
    }
    for (; i < count; ++i)
        plane[i] = static_cast<float>(static_cast<double>(plane[i]) - offset);
}

inline void RoundTripLifetime(float& age, float& rate)
{
    const float duration = 1.0f / rate;
    const float remaining = (1.0f - age * 0.01f) * duration;
    if (duration == 0.0f || duration == std::numeric_limits<float>::infinity()) age = 0.0f;
    else if (remaining <= 0.0f)
    {
        constexpr uint32_t expired = 0x42c80001;
        std::memcpy(&age, &expired, sizeof(expired));
    }
    else age = ((duration - remaining) / duration) * 100.0f;
    rate = 1.0f / duration;
}

__declspec(noinline) inline void ShiftMask3(unsigned char* layout, int count, int offset, double x, double y, double z)
{
    const auto plane = [&](size_t at) { return ParticleRead::Read<float*>(layout, at) + offset; };
    ShiftPlane(plane(0x000), count, x);
    ShiftPlane(plane(0x020), count, y);
    ShiftPlane(plane(0x040), count, z);
    auto* age = plane(ParticleRead::agePlane);
    auto* rate = plane(ParticleRead::ratePlane);
    for (int i = 0; i < count; ++i) RoundTripLifetime(age[i], rate[i]);
}
}
