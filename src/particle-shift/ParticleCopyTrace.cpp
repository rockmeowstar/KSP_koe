#include <array>
#include <cstdint>
#include <cstring>
#include <immintrin.h>
#include <windows.h>
#include "MinHook.h"
#include "ParticleReadKernel.h"
#include "SharedParticleNativeClock.h"
#include "ParticleWriteKernel.h"
#include "RegisteredParticlePlanes.h"

namespace
{
using Copy = void(*)(unsigned char*, const void*, int, int);
Copy stock;
Copy stockWrite;
using Read = void(*)(const unsigned char*, ParticleRead::Particle*, int, int);
Read stockRead;
ParticleClock::Scalar randomValue, deltaTime;
DWORD clockThread;
thread_local unsigned depth;
thread_local unsigned registeredDepth;
constexpr std::array<unsigned, 8> flags{0x7b0, 0x7b1, 0x7b3, 0x7b4, 0x7b5, 0x7be, 0x7bf, 0x7c0};
constexpr std::array<int, 8> limits{16, 32, 64, 128, 256, 512, 1024, 4097};
constexpr unsigned buckets = (limits.size() + 1) * 256 * 5;

struct Bucket
{
    uint64_t calls;
    uint64_t particles;
};
thread_local Bucket counters[buckets];
enum ReadCounter { ReadCalls, Eligible, Applied, Verified, Mismatches, UnityTicks, CandidateTicks, ReadCounterCount };
thread_local uint64_t readStats[ReadCounterCount];
thread_local ParticleRead::Particle scratch[512];
constexpr int maximumWriteBatch = 255;
constexpr size_t writePlanes = ParticleWrite::planeOffsets.size() + 2;
thread_local uint64_t writeStats[4];
thread_local uint64_t registeredRead[4], registeredWrite[4];
thread_local uint64_t fusedRead[4], narrowWrite[4];

struct RegisteredTransfer
{
    bool armed, shifted, eligibleWrite;
    int count;
    double x, y, z;
    const unsigned char* layout;
    const ParticleRead::Particle* buffer;
    std::array<const float*, ParticleWrite::planeOffsets.size()> originalPlanes;
};
thread_local RegisteredTransfer transfer{};

enum BatchCounter { Batches, Particles, Checks, Failures };

bool CheckBatch(const uint64_t* stats)
{
    const uint64_t seen = stats[Batches] + stats[Checks];
    return seen < 16 || (seen & 255) == 0;
}

unsigned Record(const unsigned char* layout, int count, int& custom)
{
    unsigned mask = 0, band = 0;
    for (unsigned bit = 0; bit < flags.size(); ++bit)
        mask |= unsigned(layout[flags[bit]] != 0) << bit;
    while (band < limits.size() && count >= limits[band]) ++band;
    std::memcpy(&custom, layout + 0x7c4, sizeof(custom));
    if (custom < 0 || custom > 3) custom = 4;
    Bucket& cell = counters[(band * 256 + mask) * 5 + custom];
    ++cell.calls;
    cell.particles += count;
    return mask;
}

void Observe(unsigned char* layout, const void* input, int count, int offset)
{
    int custom;
    if (depth && count > 0) Record(layout, count, custom);
    stock(layout, input, count, offset);
}

void ReadCandidate(const unsigned char* layout, ParticleRead::Particle* output, int count, int offset)
{
    if (!depth || count <= 0)
    {
        stockRead(layout, output, count, offset);
        return;
    }
    ++readStats[ReadCalls];
    int custom;
    const unsigned mask = Record(layout, count, custom);
    const unsigned control = _mm_getcsr();
    if (mask != 3 || custom != 2 || count < 16 || count > std::size(scratch) || offset < 0 ||
        readStats[Mismatches] || (control & _MM_MASK_MASK) != _MM_MASK_MASK)
    {
        stockRead(layout, output, count, offset);
        return;
    }
    const uint64_t eligible = ++readStats[Eligible];
    if (eligible > 256 && (eligible & 255) != 0)
    {
        ParticleRead::ReadMask3(layout, output, count, offset);
        ++readStats[Applied];
        return;
    }

    const size_t bytes = count * sizeof(output[0]);
    std::memcpy(scratch, output, bytes);
    LARGE_INTEGER begin, middle, end;
    unsigned observedControl, expectedControl;
    // Alternate the execution order. Stock always writes the actual output in verification calls.
    QueryPerformanceCounter(&begin);
    if (eligible & 1)
    {
        ParticleRead::ReadMask3(layout, scratch, count, offset);
        observedControl = _mm_getcsr();
        _mm_setcsr(control);
        QueryPerformanceCounter(&middle);
        stockRead(layout, output, count, offset);
        expectedControl = _mm_getcsr();
    }
    else
    {
        stockRead(layout, output, count, offset);
        expectedControl = _mm_getcsr();
        _mm_setcsr(control);
        QueryPerformanceCounter(&middle);
        ParticleRead::ReadMask3(layout, scratch, count, offset);
        observedControl = _mm_getcsr();
        _mm_setcsr(expectedControl);
    }
    QueryPerformanceCounter(&end);
    readStats[UnityTicks] += (eligible & 1) ? end.QuadPart - middle.QuadPart : middle.QuadPart - begin.QuadPart;
    readStats[CandidateTicks] += (eligible & 1) ? middle.QuadPart - begin.QuadPart : end.QuadPart - middle.QuadPart;
    ++readStats[Verified];
    if (observedControl != expectedControl || std::memcmp(output, scratch, bytes))
        ++readStats[Mismatches];
}

void ReadLean(const unsigned char* layout, ParticleRead::Particle* output, int count, int offset)
{
    const bool registered = !depth && registeredDepth;
    if ((!depth && !registered) || !ParticleRead::Supports(layout, count, offset) ||
        (registered && registeredRead[Failures]) ||
        (_mm_getcsr() & _MM_MASK_MASK) != _MM_MASK_MASK)
    {
        stockRead(layout, output, count, offset);
        return;
    }
    if (registered && transfer.armed && !transfer.shifted && !fusedRead[Failures] &&
        count == transfer.count && offset == 0 && ParticleRead::Read<size_t>(layout, 0x10) == size_t(count))
    {
        const unsigned control = _mm_getcsr();
        if (CheckBatch(fusedRead))
        {
            const size_t bytes = count * sizeof(output[0]);
            std::memcpy(scratch, output, bytes);
            stockRead(layout, scratch, count, offset);
            for (int i = count; i-- > 0;)
            {
                scratch[i][0] = float(double(scratch[i][0]) - transfer.x);
                scratch[i][1] = float(double(scratch[i][1]) - transfer.y);
                scratch[i][2] = float(double(scratch[i][2]) - transfer.z);
            }
            const unsigned expected = _mm_getcsr();
            _mm_setcsr(control);
            ParticleRead::ReadMask3Impl<true>(layout, output, count, offset, transfer.x, transfer.y, transfer.z);
            ++fusedRead[Checks];
            ++registeredRead[Checks];
            if (expected != _mm_getcsr() || std::memcmp(scratch, output, bytes))
            {
                ++fusedRead[Failures];
                std::memcpy(output, scratch, bytes);
                _mm_setcsr(expected);
            }
        }
        else
        {
            ParticleRead::ReadMask3Impl<true>(layout, output, count, offset, transfer.x, transfer.y, transfer.z);
            ++fusedRead[Batches];
            fusedRead[Particles] += count;
            ++registeredRead[Batches];
            registeredRead[Particles] += count;
        }
        transfer.shifted = true;
        transfer.layout = layout;
        transfer.buffer = output;
        transfer.eligibleWrite = !fusedRead[Failures] && !narrowWrite[Failures] && count <= maximumWriteBatch;
        if (transfer.eligibleWrite)
            for (size_t i = 3; i < transfer.originalPlanes.size(); ++i)
                transfer.originalPlanes[i] = ParticleRead::Read<const float*>(layout, ParticleWrite::planeOffsets[i]);
        return;
    }
    if (registered && CheckBatch(registeredRead))
    {
        const size_t bytes = count * sizeof(output[0]);
        const unsigned control = _mm_getcsr();
        std::memcpy(scratch, output, bytes);
        ParticleRead::ReadMask3(layout, scratch, count, offset);
        const unsigned candidateControl = _mm_getcsr();
        _mm_setcsr(control);
        stockRead(layout, output, count, offset);
        ++registeredRead[Checks];
        if (candidateControl != _mm_getcsr() || std::memcmp(scratch, output, bytes))
            ++registeredRead[Failures];
        return;
    }
    ParticleRead::ReadMask3(layout, output, count, offset);
    if (registered)
    {
        ++registeredRead[Batches];
        registeredRead[Particles] += count;
    }
    else ++readStats[Applied];
}

size_t WritePlane(size_t i)
{
    if (i < ParticleWrite::planeOffsets.size()) return ParticleWrite::planeOffsets[i];
    return i + 1 == writePlanes ? 0x3e0 : 0x3c0;
}

bool VerifyWrite(unsigned char* layout, const ParticleRead::Particle* input, int count, int offset,
    unsigned control, bool narrow = false)
{
    alignas(32) std::array<unsigned char, 0x800> shadow;
    std::memcpy(shadow.data(), layout, shadow.size());
    std::array<std::array<float, maximumWriteBatch>, writePlanes> expected;
    const size_t bytes = count * sizeof(float);
    for (size_t i = 0; i < writePlanes; ++i)
    {
        auto* actual = ParticleWrite::Read<float*>(layout, WritePlane(i)) + offset;
        auto* copy = expected[i].data();
        std::memcpy(copy, actual, bytes);
        std::memcpy(shadow.data() + WritePlane(i), &copy, sizeof(copy));
    }
    if (narrow) RegisteredParticlePlanes::WriteShiftOnly(shadow.data(), input, count, 0);
    else ParticleWrite::CopyMask3(shadow.data(), input, count, 0);
    const unsigned candidateControl = _mm_getcsr();
    _mm_setcsr(control);
    stockWrite(layout, input, count, offset);
    if (candidateControl != _mm_getcsr()) return false;
    for (size_t i = 0; i < writePlanes; ++i)
        if (std::memcmp(ParticleWrite::Read<float*>(layout, WritePlane(i)) + offset, expected[i].data(), bytes))
            return false;
    return true;
}

void WriteLean(unsigned char* layout, const void* data, int count, int offset)
{
    const auto* input = static_cast<const ParticleRead::Particle*>(data);
    const bool registered = !depth && registeredDepth;
    auto* stats = registered ? registeredWrite : writeStats;
    const unsigned control = _mm_getcsr();
    bool narrow = registered && transfer.eligibleWrite && !narrowWrite[Failures] &&
        transfer.layout == layout && transfer.buffer == input && transfer.count == count && offset == 0;
    if (registered) transfer.eligibleWrite = false;
    if ((!depth && !registered) || count > maximumWriteBatch || !ParticleRead::Supports(layout, count, offset) ||
        stats[Failures] || (control & _MM_MASK_MASK) != _MM_MASK_MASK)
    {
        stockWrite(layout, input, count, offset);
        return;
    }
    if (narrow)
    {
        narrow = ParticleRead::Read<size_t>(layout, 0x10) == size_t(count);
        for (size_t i = 3; narrow && i < transfer.originalPlanes.size(); ++i)
            narrow = transfer.originalPlanes[i] ==
                ParticleRead::Read<const float*>(layout, ParticleWrite::planeOffsets[i]);
        if (narrow)
        {
            if (CheckBatch(narrowWrite))
            {
                ++narrowWrite[Checks];
                ++stats[Checks];
                if (!VerifyWrite(layout, input, count, offset, control, true)) ++narrowWrite[Failures];
            }
            else
            {
                RegisteredParticlePlanes::WriteShiftOnly(layout, input, count, offset);
                ++narrowWrite[Batches];
                narrowWrite[Particles] += count;
                ++stats[Batches];
                stats[Particles] += count;
            }
            return;
        }
    }
    if (CheckBatch(stats))
    {
        ++stats[Checks];
        if (!VerifyWrite(layout, input, count, offset, control)) ++stats[Failures];
    }
    else
    {
        ParticleWrite::CopyMask3(layout, input, count, offset);
        ++stats[Batches];
        stats[Particles] += count;
    }
}
}

extern "C" __declspec(dllexport) int install_particle_trace(HMODULE unity, int readCandidate)
{
    if (!unity) return 0;
    if (readCandidate ? stockRead != nullptr : stock != nullptr) return 1;
    auto* leaf = reinterpret_cast<unsigned char*>(unity) + (readCandidate ? 0x18a400 : 0x189cd0);
    const unsigned char prologue[]{0x45, 0x85, 0xc0, 0x0f, 0x8e,
        static_cast<unsigned char>(readCandidate ? 0x82 : 0x0e), 0x03, 0x00, 0x00};
    if (std::memcmp(leaf, prologue, sizeof(prologue))) return 0;
    void* trampoline = nullptr;
    const auto status = MH_Initialize();
    void* observer = readCandidate ? reinterpret_cast<void*>(ReadCandidate) : reinterpret_cast<void*>(Observe);
    if (readCandidate == 2) observer = reinterpret_cast<void*>(ReadLean);
    if ((status != MH_OK && status != MH_ERROR_ALREADY_INITIALIZED) ||
        MH_CreateHook(leaf, observer, &trampoline) != MH_OK) return 0;
    if (readCandidate) stockRead = reinterpret_cast<Read>(trampoline);
    else stock = reinterpret_cast<Copy>(trampoline);
    if (MH_EnableHook(leaf) == MH_OK) return 1;
    MH_RemoveHook(leaf);
    if (readCandidate) stockRead = nullptr;
    else stock = nullptr;
    return 0;
}

extern "C" __declspec(dllexport) void enter_particle_trace() { ++depth; }
extern "C" __declspec(dllexport) void leave_particle_trace() { --depth; }

extern "C" __declspec(dllexport) void enter_registered_particles() { ++registeredDepth; }
extern "C" __declspec(dllexport) void leave_registered_particles()
{
    transfer.armed = transfer.eligibleWrite = false;
    if (registeredDepth) --registeredDepth;
}
extern "C" __declspec(dllexport) void clear_registered_particles()
{
    registeredDepth = 0;
    transfer.armed = transfer.eligibleWrite = false;
}

extern "C" __declspec(dllexport) void begin_registered_shift(int count, double x, double y, double z)
{
    transfer.armed = registeredDepth && stockRead && stockWrite;
    transfer.shifted = transfer.eligibleWrite = false;
    transfer.count = count;
    transfer.x = x;
    transfer.y = y;
    transfer.z = z;
}

extern "C" __declspec(dllexport) int end_registered_shift()
{
    transfer.armed = false;
    return transfer.shifted;
}

extern "C" __declspec(dllexport) void snapshot_registered_fused(uint64_t* destination)
{
    std::memcpy(destination, fusedRead, sizeof(fusedRead));
    std::memcpy(destination + std::size(fusedRead), narrowWrite, sizeof(narrowWrite));
}

extern "C" __declspec(dllexport) void snapshot_registered_io(uint64_t* destination)
{
    std::memcpy(destination, registeredRead, sizeof(registeredRead));
    std::memcpy(destination + std::size(registeredRead), registeredWrite, sizeof(registeredWrite));
}

extern "C" __declspec(dllexport) int snapshot_particle_trace(Bucket* destination, unsigned length)
{
    if (length != buckets) return 0;
    std::memcpy(destination, counters, sizeof(counters));
    return 1;
}

extern "C" __declspec(dllexport) int snapshot_particle_read(uint64_t* destination, unsigned length)
{
    if (length != ReadCounterCount) return 0;
    std::memcpy(destination, readStats, sizeof(readStats));
    return 1;
}

extern "C" __declspec(dllexport) int bind_particle_write(HMODULE unity)
{
    if (!unity) return 0;
    if (stockWrite) return 1;
    auto* leaf = reinterpret_cast<unsigned char*>(unity) + 0x189cd0;
    constexpr unsigned char prologue[]{0x45, 0x85, 0xc0, 0x0f, 0x8e, 0x0e, 0x03, 0x00, 0x00};
    if (std::memcmp(leaf, prologue, sizeof(prologue))) return 0;
    void* trampoline = nullptr;
    if (MH_CreateHook(leaf, reinterpret_cast<void*>(WriteLean), &trampoline) != MH_OK) return 0;
    stockWrite = reinterpret_cast<Copy>(trampoline);
    if (MH_EnableHook(leaf) == MH_OK) return 1;
    MH_RemoveHook(leaf);
    stockWrite = nullptr;
    return 0;
}

extern "C" __declspec(dllexport) int snapshot_particle_write(uint64_t* destination, unsigned length)
{
    if (length != std::size(writeStats)) return 0;
    std::memcpy(destination, writeStats, sizeof(writeStats));
    return 1;
}

extern "C" __declspec(dllexport) int bind_particle_clock(HMODULE unity)
{
    const auto* image = reinterpret_cast<const unsigned char*>(unity);
    if (!ParticleClock::MatchBindings(image)) return 0;
    randomValue = reinterpret_cast<ParticleClock::Scalar>(image + 0x9627a0);
    deltaTime = reinterpret_cast<ParticleClock::Scalar>(image + 0x980100);
    clockThread = GetCurrentThreadId();
    return 1;
}

extern "C" __declspec(dllexport) int shift_particle_clock(
    ParticleRead::Particle* particles, int count, const ParticleClock::Vector* velocity,
    const ParticleClock::Vector* offset, float* observations)
{
    if (!deltaTime || !depth || clockThread != GetCurrentThreadId() || count < 16 || count > 512 ||
        (_mm_getcsr() & _MM_MASK_MASK) != _MM_MASK_MASK) return 0;
    const float delta = deltaTime();
    if (!observations)
    {
        ParticleClock::CachedClock(particles, count, *velocity, *offset, randomValue, delta);
        return 1;
    }
    bool stable = true;
    while (count)
    {
        --count;
        const float random = randomValue(), current = deltaTime();
        stable &= std::memcmp(&delta, &current, sizeof(delta)) == 0;
        observations[count * 2] = random;
        observations[count * 2 + 1] = current;
        ParticleClock::Shift(particles[count], *velocity, *offset, random, current);
    }
    return stable ? 1 : -1;
}
