// SPDX-License-Identifier: MIT
// Isolated Linux Unity fixture only. Do not package it with the mod.
// Test whether proposed skips are real: query driver state on every cache match.
// This intentionally slow readback mode does not estimate frame-rate gains.
#include "../../src/rendering/opengl/UniformVectorReplay.h"
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <link.h>

namespace
{
using uint = unsigned;
using Proc = void (*)();
using PFN = Proc (*)(const unsigned char *);
static std::atomic<PFN> resolveGlx{}, resolveArb{};
static std::atomic<Proc (*)(const char *)> resolveEgl{};

using SetProgram = void (*)(uint);
using Upload = void (*)(int, int, const float *);
using State = void (*)(uint, int *);
using Read = void (*)(uint, int, float *);
std::atomic<SetProgram> useNext{};
std::atomic<Upload> writeNext{};
thread_local unsigned program = 0;
thread_local koe::UniformVectorReplay cache;
thread_local uint64_t calls = 0, candidates = 0, verified = 0, failed = 0, bypassed = 0;

void use(uint id)
{
    useNext.load(std::memory_order_relaxed)(id);
    program = id;
    cache.clear();
}

template <class Fn> Fn resolve(const char *name)
{
    if (auto r = resolveGlx.load())
        return reinterpret_cast<Fn>(r(reinterpret_cast<const unsigned char *>(name)));
    if (auto r = resolveArb.load())
        return reinterpret_cast<Fn>(r(reinterpret_cast<const unsigned char *>(name)));
    if (auto r = resolveEgl.load())
        return reinterpret_cast<Fn>(r(name));
    return nullptr;
}

bool confirm(int location, int count, const float *expected)
{
    static const State current = resolve<State>("glGetIntegerv");
    static const Read read = resolve<Read>("glGetUniformfv");
    if (!current || !read)
        return false;
    int active = 0;
    current(0x8b8d, &active);
    if (!active || static_cast<unsigned>(active) != program)
        return false;
    float value[16]{};
    for (int i = 0; i < count; ++i)
    {
        read(program, location + i, value);
        if (std::memcmp(expected + 4 * i, value, 4 * sizeof(float)))
            return false;
    }
    return true;
}

void upload(int loc, int count, const float *data)
{
    ++calls;
    static thread_local uint64_t widths[6]{}, known = 0, invalid = 0;
    ++widths[count >= 1 && count <= 4 ? count : 0];
    if (program)
        ++known;
    if (loc < 0 || loc > 255)
        ++invalid;
    bool skip = false;
    if (program && cache.unchanged(loc, count, data))
    {
        ++candidates;
        if (confirm(loc, count, data))
        {
            ++verified;
            skip = true;
        }
        else
        {
            ++failed;
            cache.clear();
        }
    }
    if (skip)
        ++bypassed;
    else
        writeNext.load(std::memory_order_relaxed)(loc, count, data);
    if (calls % 8192 == 0 || calls == 1)
        std::fprintf(stderr,
                     "KOE_GL_REPLAY calls=%lu candidates=%lu verified=%lu mismatch=%lu skipped=%lu known=%lu "
                     "invalid=%lu w=%lu/%lu/%lu/%lu/%lu\n",
                     calls, candidates, verified, failed, bypassed, known, invalid, widths[0], widths[1],
                     widths[2], widths[3], widths[4]);
}
void *track(const char *n, void *addr)
{
    if (!n || !addr)
        return addr;
    if (!std::strcmp(n, "glUseProgram"))
    {
        SetProgram old = nullptr;
        auto actual = reinterpret_cast<SetProgram>(addr);
        if (useNext.compare_exchange_strong(old, actual) || old == actual)
            return reinterpret_cast<void *>(&use);
    }
    if (!std::strcmp(n, "glUniform4fv"))
    {
        Upload old = nullptr;
        auto actual = reinterpret_cast<Upload>(addr);
        if (writeNext.compare_exchange_strong(old, actual) || old == actual)
            return reinterpret_cast<void *>(&upload);
    }
    return addr;
}
template <class C, std::atomic<Proc (*)(const C *)> &Fn> Proc lookup(const C *name)
{
    return reinterpret_cast<Proc>(
        track(reinterpret_cast<const char *>(name), reinterpret_cast<void *>(Fn.load()(name))));
}
} // namespace
extern "C" unsigned la_version(unsigned v)
{
    return v >= LAV_CURRENT ? LAV_CURRENT : 0;
}
extern "C" unsigned la_objopen(link_map *m, Lmid_t, uintptr_t *cookie)
{
    *cookie = reinterpret_cast<uintptr_t>(m);
    const char *s = std::strrchr(m->l_name, '/');
    return LA_FLG_BINDTO | (!std::strcmp(s ? s + 1 : m->l_name, "UnityPlayer.so") ? LA_FLG_BINDFROM : 0);
}
extern "C" uintptr_t la_symbind64(Elf64_Sym *sym, unsigned, uintptr_t *, uintptr_t *, unsigned *, const char *n)
{
    auto addr = sym->st_value;
    if (!std::strcmp(n, "glXGetProcAddress"))
    {
        resolveGlx = reinterpret_cast<PFN>(addr);
        return reinterpret_cast<uintptr_t>(&lookup<unsigned char, resolveGlx>);
    }
    if (!std::strcmp(n, "glXGetProcAddressARB"))
    {
        resolveArb = reinterpret_cast<PFN>(addr);
        return reinterpret_cast<uintptr_t>(&lookup<unsigned char, resolveArb>);
    }
    if (!std::strcmp(n, "eglGetProcAddress"))
    {
        resolveEgl = reinterpret_cast<Proc (*)(const char *)>(addr);
        return reinterpret_cast<uintptr_t>(&lookup<char, resolveEgl>);
    }
    return reinterpret_cast<uintptr_t>(track(n, reinterpret_cast<void *>(addr)));
}
