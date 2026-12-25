// SPDX-License-Identifier: MIT
// Build with -ffp-contract=off, without -ffast-math.
#include "../../src/stock-features/thermal-corner-projection-avx2/KoeOcclusionProject.cpp"
#include <cassert>
#include <cstdlib>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <limits>

#if defined(NDEBUG)
#error "The occlusion test requires assertions"
#endif

static unsigned state = 8128;
static float sample() {
    state = 1664525u * state + 1013904223u;
    return (int(state >> 8) - 8388608) / 8192.f;
}

// OCV1 captures from OcclusionProjectFeature.StartCapture. Replay without
// Unity or game assemblies, including on a second architecture.
static unsigned replay(const char* path) {
    std::ifstream file(path, std::ios::binary);
    unsigned magic, records = 0;
    auto read = [&](auto& item) {
        if (!file.read(reinterpret_cast<char*>(&item), sizeof(item))) std::abort();
    };
    read(magic);
    assert(magic == 0x3156434f);
    while (file.peek() != EOF) {
        float m[16], q[4], dots[8], actualDots[8];
        Point axis, corners[8], expected[8], actual[8];
        Extents reference{}, result{};
        read(m); read(axis); read(q); read(corners);
        read(reference); read(expected); read(dots);
        const float x = q[0], y = q[1], z = q[2], w = q[3];
        const float tx = x+x, ty = y+y, tz = z+z;
        const Plane plane{1.0 - (double(y*ty) + z*tz), double(x*ty) - w*tz, double(x*tz) + w*ty,
                          double(x*tz) - w*ty, double(y*tz) + w*tx, 1.0 - (double(x*tx) + y*ty)};
        assert(koe_project_occlusion_cube(m, &axis, &plane, corners, actual, actualDots, &result) == 1);
        assert(!std::memcmp(expected, actual, sizeof(actual)));
        assert(!std::memcmp(dots, actualDots, sizeof(dots)));
        assert(!std::memcmp(&reference, &result, sizeof(result)));
        ++records;
    }
    assert(records != 0);
    return records;
}

int main(int argc, char** argv) {
    if (argc == 2) std::printf("PASS: %u player projections\n", replay(argv[1]));
    for (int test = 0; test < 8192; ++test) {
        Point corners[8], expected[8], actual[8];
        float m[16], dots[8], projected[8];
        for (float& v : m) v = sample();
        for (auto& p : corners) p = {sample(), sample(), sample()};
        if (test == 0) for (auto& p : corners) p = {0, -0.f, 1};
        const Point axis{sample()/1024, sample()/1024, sample()/1024};
        const Plane plane{sample()/1024., sample()/1024., sample()/1024.,
                          sample()/1024., sample()/1024., sample()/1024.};
        Extents ref{MaxDouble, -MaxDouble, MaxFloat, MaxFloat, -MaxFloat, -MaxFloat}, result{};
        for (int i = 0; i < 8; ++i) {
            auto row = [&](int r) {
                return float(double(corners[i].x) * m[r] + double(corners[i].y) * m[r + 4] +
                             double(corners[i].z) * m[r + 8] + m[r + 12]);
            };
            const double x = row(0), y = row(1), z = row(2);
            const double dot = x * axis.x + y * axis.y + z * axis.z;
            const float rx = float(x * plane.xx + y * plane.xy + z * plane.xz);
            const float rz = float(x * plane.zx + y * plane.zy + z * plane.zz);
            expected[i] = {float(x - dot * axis.x), float(y - dot * axis.y), float(z - dot * axis.z)};
            dots[i] = float(dot);
            if (dot < ref.minimumDot) ref.minimumDot = dot;
            if (dot > ref.maximumDot) ref.maximumDot = dot;
            if (rx <= ref.minX) ref.minX = rx;
            if (rz <= ref.minZ) ref.minZ = rz;
            if (rx >= ref.maxX) ref.maxX = rx;
            if (rz >= ref.maxZ) ref.maxZ = rz;
        }
        assert(koe_project_occlusion_cube(m, &axis, &plane, corners, actual, projected, &result) == 1);
        assert(!std::memcmp(expected, actual, sizeof(actual)));
        assert(!std::memcmp(dots, projected, sizeof(dots)));
        assert(!std::memcmp(&ref, &result, sizeof(result)));
        // An invalid final lane must leave the entire caller's output untouched.
        corners[7].x = std::numeric_limits<float>::quiet_NaN();
        assert(koe_project_occlusion_cube(m, &axis, &plane, corners, actual, projected, &result) == 0);
        assert(!std::memcmp(expected, actual, sizeof(actual)));
        assert(!std::memcmp(dots, projected, sizeof(dots)));
        assert(!std::memcmp(&ref, &result, sizeof(result)));
    }
    std::puts("PASS: 8192 eight-corner projections and 8192 atomic fallbacks");
}
