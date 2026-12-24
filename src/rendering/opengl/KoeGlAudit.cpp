// SPDX-License-Identifier: MIT
#include <atomic>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <link.h>

#define KOE_EXPORT extern "C" __attribute__((visibility("default")))

namespace
{
using ShaderSource = void (*)(unsigned, int, const char* const*, const int*);
using Procedure = void (*)();
template<class Char> using Resolve = Procedure (*)(const Char*);
using Adopt = void* (*)(void*);
std::atomic<ShaderSource> shaderSource{};
std::atomic<Resolve<char>> eglResolver{};
std::atomic<Resolve<unsigned char>> glxResolver{}, glxArbResolver{};

bool UnityObject(const link_map* object)
{
    if (!object || !object->l_name) return false;
    if (*object->l_name == '\0') return true; // A tail-called lookup may be attributed to the player executable.
    const auto slash = std::strrchr(object->l_name, '/');
    return std::strcmp(slash ? slash + 1 : object->l_name, "UnityPlayer.so") == 0;
}

void* Attach(void* original)
{
    // This runs after symbol binding, so the audit callback never opens a library.
    static const auto adopt = [] {
        const char* path = std::getenv("KOE_GL_ADAPTER");
        if (!path || *path != '/') return Adopt{};
        const auto loaded = dlmopen(LM_ID_BASE, path, RTLD_NOW | RTLD_NOLOAD);
        return loaded ? reinterpret_cast<Adopt>(dlsym(loaded, "KoeAdoptGlShaderSource")) : Adopt{};
    }();
    return adopt ? adopt(original) : original;
}

void DirectShaderSource(unsigned shader, int count, const char* const* strings, const int* lengths)
{
    const auto native = shaderSource.load(std::memory_order_relaxed);
    const auto chosen = reinterpret_cast<ShaderSource>(Attach(reinterpret_cast<void*>(native)));
    chosen(shader, count, strings, lengths);
}

template<class Char, std::atomic<Resolve<Char>>& Original>
Procedure GetProcedure(const Char* name)
{
    const auto native = Original.load(std::memory_order_relaxed)(name);
    if (!native || !name || std::strcmp(reinterpret_cast<const char*>(name), "glShaderSource") != 0) return native;
    return reinterpret_cast<Procedure>(Attach(reinterpret_cast<void*>(native)));
}
}

KOE_EXPORT unsigned la_version(unsigned version) { return version >= LAV_CURRENT ? LAV_CURRENT : 0; }

KOE_EXPORT unsigned la_objopen(link_map* map, Lmid_t, std::uintptr_t* cookie)
{
    *cookie = reinterpret_cast<std::uintptr_t>(map);
    return LA_FLG_BINDTO | (UnityObject(map) ? LA_FLG_BINDFROM : 0);
}

KOE_EXPORT std::uintptr_t la_symbind64(Elf64_Sym* symbol, unsigned, std::uintptr_t* caller,
                                     std::uintptr_t*, unsigned*, const char* name)
{
    auto actual = symbol->st_value;
    if (!UnityObject(reinterpret_cast<link_map*>(*caller))) return actual;
    if (std::strcmp(name, "glShaderSource") == 0)
    {
        shaderSource.store(reinterpret_cast<ShaderSource>(actual), std::memory_order_relaxed);
        return reinterpret_cast<std::uintptr_t>(DirectShaderSource);
    }
#define KOE_RESOLVER(api, slot, character) \
    if (std::strcmp(name, api) == 0) \
    { \
        slot.store(reinterpret_cast<Resolve<character>>(actual), std::memory_order_relaxed); \
        return reinterpret_cast<std::uintptr_t>(GetProcedure<character, slot>); \
    }
    KOE_RESOLVER("eglGetProcAddress", eglResolver, char);
    KOE_RESOLVER("glXGetProcAddress", glxResolver, unsigned char);
    KOE_RESOLVER("glXGetProcAddressARB", glxArbResolver, unsigned char);
#undef KOE_RESOLVER
    return actual;
}
