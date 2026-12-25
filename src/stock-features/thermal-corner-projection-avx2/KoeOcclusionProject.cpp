#if defined(_WIN32)
#include <immintrin.h>
#include <cstring>
#include <limits>
#define KOE_OCCLUSION_EXPORT __declspec(dllexport)
#else
#define KOE_OCCLUSION_EXPORT __attribute__((visibility("default")))
#endif

namespace {
struct Point { float x, y, z; };
struct Plane { double xx, xy, xz, zx, zy, zz; };
struct Extents {
    double minimumDot, maximumDot;
    float minX, minZ, maxX, maxZ;
};
static_assert(sizeof(Point) == 12 && sizeof(Plane) == 48 && sizeof(Extents) == 32, "Managed layout");

#if defined(_WIN32)
using Batch = __m256d;

Batch Scale(Batch data, double amount) { return _mm256_mul_pd(data, _mm256_set1_pd(amount)); }
Batch Sum3(Batch x, Batch y, Batch z) { return _mm256_add_pd(_mm256_add_pd(x, y), z); }
Batch RoundToFloat(Batch values) { return _mm256_cvtps_pd(_mm256_cvtpd_ps(values)); }

Batch MatrixRow(Batch x, Batch y, Batch z, const float* m, unsigned row) {
    Batch transformed = Sum3(Scale(x, m[row]), Scale(y, m[row + 4]), Scale(z, m[row + 8]));
    return RoundToFloat(_mm256_add_pd(transformed, _mm256_set1_pd(m[row + 12])));
}

void ToFloats(Batch value, float* output) { _mm_storeu_ps(output, _mm256_cvtpd_ps(value)); }

bool Finite(Batch value) {
    const Batch high = _mm256_set1_pd(std::numeric_limits<double>::max());
    const Batch low = _mm256_set1_pd(-std::numeric_limits<double>::max());
    return _mm256_movemask_pd(_mm256_and_pd(_mm256_cmp_pd(value, high, _CMP_LE_OQ),
                                          _mm256_cmp_pd(value, low, _CMP_GE_OQ))) == 15;
}
constexpr unsigned Width = 4;
Batch Gather(const Point* p, float Point::*field) {
    return _mm256_cvtps_pd(_mm_set_ps(p[3].*field, p[2].*field, p[1].*field, p[0].*field));
}
Batch Difference(Batch a, Batch b) { return _mm256_sub_pd(a, b); }
void ToDoubles(Batch q, double* dst) { _mm256_storeu_pd(dst, q); }
constexpr auto MaxDouble = std::numeric_limits<double>::max();
constexpr auto MaxFloat = std::numeric_limits<float>::max();
#else
// Baseline SSE2 on x86-64 and NEON on arm64. Do not require AVX2 or use
// contraction: the stock path rounds the three world components to float.
using Batch = double __attribute__((vector_size(16)));
using PairF = float __attribute__((vector_size(8)));
constexpr unsigned Width = 2;
constexpr double MaxDouble = __DBL_MAX__;
constexpr float MaxFloat = __FLT_MAX__;
Batch Gather(const Point* p, float Point::*field) { return Batch{p[0].*field, p[1].*field}; }
Batch Scale(Batch v, double scale) { return v * scale; }
Batch Sum3(Batch x, Batch y, Batch z) { return (x + y) + z; }
Batch Difference(Batch a, Batch b) { return a - b; }
Batch MatrixRow(Batch x, Batch y, Batch z, const float* m, unsigned i) {
    const Batch world = Sum3(Scale(x, m[i]), Scale(y, m[i + 4]), Scale(z, m[i + 8])) + double(m[i + 12]);
    return __builtin_convertvector(__builtin_convertvector(world, PairF), Batch);
}
bool Finite(Batch v) { return __builtin_isfinite(v[0]) && __builtin_isfinite(v[1]); }
void ToFloats(Batch v, float* dst) {
    const PairF f = __builtin_convertvector(v, PairF);
    __builtin_memcpy(dst, &f, sizeof(f));
}
void ToDoubles(Batch v, double* dst) { __builtin_memcpy(dst, &v, sizeof(v)); }
#endif
}

extern "C" KOE_OCCLUSION_EXPORT int koe_project_occlusion_cube(const float* matrix, const Point* axis,
    const Plane* plane, const Point* corners, Point* projected, float* projectedDots, Extents* result) {
    Point points[8];
    float dots[8];
    const auto biggest = MaxDouble;
    const auto floatBiggest = MaxFloat;
    Extents extent{biggest, -biggest, floatBiggest, floatBiggest, -floatBiggest, -floatBiggest};

    for (unsigned group = 0; group < 8; group += Width) {
        const Point* in = corners + group;
        const Batch localX = Gather(in, &Point::x);
        const Batch localY = Gather(in, &Point::y);
        const Batch localZ = Gather(in, &Point::z);
        const Batch worldX = MatrixRow(localX, localY, localZ, matrix, 0);
        const Batch worldY = MatrixRow(localX, localY, localZ, matrix, 1);
        const Batch worldZ = MatrixRow(localX, localY, localZ, matrix, 2);
        const Batch dot = Sum3(Scale(worldX, axis->x), Scale(worldY, axis->y), Scale(worldZ, axis->z));
        const Batch rectX = Sum3(Scale(worldX, plane->xx), Scale(worldY, plane->xy), Scale(worldZ, plane->xz));
        const Batch rectZ = Sum3(Scale(worldX, plane->zx), Scale(worldY, plane->zy), Scale(worldZ, plane->zz));
        if (!Finite(dot) || !Finite(rectX) || !Finite(rectZ)) return 0;

        float x[Width], y[Width], z[Width], rx[Width], rz[Width];
        double dotValues[Width];
        ToFloats(Difference(worldX, Scale(dot, axis->x)), x);
        ToFloats(Difference(worldY, Scale(dot, axis->y)), y);
        ToFloats(Difference(worldZ, Scale(dot, axis->z)), z);
        ToFloats(rectX, rx);
        ToFloats(rectZ, rz);
        ToFloats(dot, dots + group);
        ToDoubles(dot, dotValues);
        for (unsigned lane = 0; lane < Width; ++lane) {
            if (dotValues[lane] < extent.minimumDot) extent.minimumDot = dotValues[lane];
            if (dotValues[lane] > extent.maximumDot) extent.maximumDot = dotValues[lane];
            extent.minX = extent.minX < rx[lane] ? extent.minX : rx[lane];
            extent.minZ = extent.minZ < rz[lane] ? extent.minZ : rz[lane];
            extent.maxX = extent.maxX > rx[lane] ? extent.maxX : rx[lane];
            extent.maxZ = extent.maxZ > rz[lane] ? extent.maxZ : rz[lane];
            points[group + lane] = {x[lane], y[lane], z[lane]};
        }
    }
    for (unsigned i = 0; i < 8; ++i) projected[i] = points[i];
    for (unsigned i = 0; i < 8; ++i) projectedDots[i] = dots[i];
    *result = extent;
    return 1;
}
