#include <immintrin.h>
#include <cmath>
#include <cstring>
#include <limits>

namespace {
struct Point { float x, y, z; };
struct Plane { double xx, xy, xz, zx, zy, zz; };
struct Extents {
    double minimumDot, maximumDot;
    float minX, minZ, maxX, maxZ;
};
static_assert(sizeof(Point) == 12 && sizeof(Plane) == 48 && sizeof(Extents) == 32, "Managed layout");

using Quad = __m256d;

Quad Scale(Quad data, double amount) { return _mm256_mul_pd(data, _mm256_set1_pd(amount)); }
Quad Sum3(Quad x, Quad y, Quad z) { return _mm256_add_pd(_mm256_add_pd(x, y), z); }
Quad RoundToFloat(Quad values) { return _mm256_cvtps_pd(_mm256_cvtpd_ps(values)); }

Quad MatrixRow(Quad x, Quad y, Quad z, const float* m, unsigned row) {
    Quad transformed = Sum3(Scale(x, m[row]), Scale(y, m[row + 4]), Scale(z, m[row + 8]));
    return RoundToFloat(_mm256_add_pd(transformed, _mm256_set1_pd(m[row + 12])));
}

void ToFloats(Quad value, float* output) { _mm_storeu_ps(output, _mm256_cvtpd_ps(value)); }

bool Finite(Quad value) {
    const Quad high = _mm256_set1_pd(std::numeric_limits<double>::max());
    const Quad low = _mm256_set1_pd(-std::numeric_limits<double>::max());
    return _mm256_movemask_pd(_mm256_and_pd(_mm256_cmp_pd(value, high, _CMP_LE_OQ),
                                          _mm256_cmp_pd(value, low, _CMP_GE_OQ))) == 15;
}
}

extern "C" __declspec(dllexport) int koe_project_occlusion_cube(const float* matrix, const Point* axis,
    const Plane* plane, const Point* corners, Point* projected, float* projectedDots, Extents* result) {
    Point points[8];
    float dots[8];
    const auto biggest = std::numeric_limits<double>::max();
    const auto floatBiggest = std::numeric_limits<float>::max();
    Extents extent{biggest, -biggest, floatBiggest, floatBiggest, -floatBiggest, -floatBiggest};

    for (unsigned group = 0; group < 8; group += 4) {
        const Point* in = corners + group;
        const Quad localX = _mm256_cvtps_pd(_mm_set_ps(in[3].x, in[2].x, in[1].x, in[0].x));
        const Quad localY = _mm256_cvtps_pd(_mm_set_ps(in[3].y, in[2].y, in[1].y, in[0].y));
        const Quad localZ = _mm256_cvtps_pd(_mm_set_ps(in[3].z, in[2].z, in[1].z, in[0].z));
        const Quad worldX = MatrixRow(localX, localY, localZ, matrix, 0);
        const Quad worldY = MatrixRow(localX, localY, localZ, matrix, 1);
        const Quad worldZ = MatrixRow(localX, localY, localZ, matrix, 2);
        const Quad dot = Sum3(Scale(worldX, axis->x), Scale(worldY, axis->y), Scale(worldZ, axis->z));
        const Quad rectX = Sum3(Scale(worldX, plane->xx), Scale(worldY, plane->xy), Scale(worldZ, plane->xz));
        const Quad rectZ = Sum3(Scale(worldX, plane->zx), Scale(worldY, plane->zy), Scale(worldZ, plane->zz));
        if (!Finite(dot) || !Finite(rectX) || !Finite(rectZ)) return 0;

        float x[4], y[4], z[4], rx[4], rz[4];
        double dotValues[4];
        ToFloats(_mm256_sub_pd(worldX, Scale(dot, axis->x)), x);
        ToFloats(_mm256_sub_pd(worldY, Scale(dot, axis->y)), y);
        ToFloats(_mm256_sub_pd(worldZ, Scale(dot, axis->z)), z);
        ToFloats(rectX, rx);
        ToFloats(rectZ, rz);
        ToFloats(dot, dots + group);
        _mm256_storeu_pd(dotValues, dot);
        for (unsigned lane = 0; lane < 4; ++lane) {
            if (dotValues[lane] < extent.minimumDot) extent.minimumDot = dotValues[lane];
            if (dotValues[lane] > extent.maximumDot) extent.maximumDot = dotValues[lane];
            extent.minX = extent.minX < rx[lane] ? extent.minX : rx[lane];
            extent.minZ = extent.minZ < rz[lane] ? extent.minZ : rz[lane];
            extent.maxX = extent.maxX > rx[lane] ? extent.maxX : rx[lane];
            extent.maxZ = extent.maxZ > rz[lane] ? extent.maxZ : rz[lane];
            points[group + lane] = {x[lane], y[lane], z[lane]};
        }
    }
    std::memcpy(projected, points, sizeof(points));
    std::memcpy(projectedDots, dots, sizeof(dots));
    *result = extent;
    return 1;
}
