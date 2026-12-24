#if defined(_WIN32)
#include <windows.h>
#include <cstdint>
#include <cstring>
#define KOE_EXPORT extern "C" __declspec(dllexport)
#elif defined(KOE_RETOOLED)
#include <dlfcn.h>
#define KOE_EXPORT extern "C" __attribute__((visibility("default")))
#else
#error The retail material setter binds a Windows-specific native address.
#endif

namespace {
#if !defined(KOE_RETOOLED)
constexpr std::uintptr_t SetFloatOffset = 0x7c5a70;
constexpr unsigned char VerifiedPrologue[] = {
    0x48, 0x89, 0x5c, 0x24, 0x08, 0x48, 0x89, 0x74,
    0x24, 0x10, 0x57, 0x48, 0x83, 0xec, 0x40
};
#endif

struct Write {
    void* material;
    int property;
    float value;
};
static_assert(sizeof(Write) == 16, "The 64-bit material record must be 16 bytes");

using SetFloat = void(*)(void*, int, float);
SetFloat setFloat = nullptr;
}

#if defined(KOE_RETOOLED)
using LookupInternalCall = void*(*)(void*);
#if defined(_WIN32)
KOE_EXPORT int BindWaterfallMaterialBatch(void* managedMethod) {
    setFloat = nullptr;
    if (managedMethod == nullptr) return 0;
    const auto mono = GetModuleHandleW(L"mono-2.0-bdwgc.dll");
    if (mono == nullptr) return 0;
    const auto lookup = reinterpret_cast<LookupInternalCall>(GetProcAddress(mono, "mono_lookup_internal_call"));
    if (lookup == nullptr) return 0;
    setFloat = reinterpret_cast<SetFloat>(lookup(managedMethod));
    return setFloat != nullptr;
}
#else
KOE_EXPORT int BindWaterfallMaterialBatchUnix(void* managedMethod, const char* monoPath) {
    setFloat = nullptr;
    if (!managedMethod || !monoPath || *monoPath != '/') return 0;
    const auto mono = dlopen(monoPath, RTLD_NOW | RTLD_NOLOAD);
    if (!mono) return 0;
    const auto lookup = reinterpret_cast<LookupInternalCall>(dlsym(mono, "mono_lookup_internal_call"));
    if (lookup) setFloat = reinterpret_cast<SetFloat>(lookup(managedMethod));
    dlclose(mono);
    return setFloat != nullptr;
}
#endif
#else
KOE_EXPORT int BindWaterfallMaterialBatch() {
    setFloat = nullptr;
    const auto module = reinterpret_cast<std::uintptr_t>(GetModuleHandleW(L"UnityPlayer.dll"));
    if (module == 0) return 0;
    const auto* address = reinterpret_cast<const unsigned char*>(module + SetFloatOffset);
    if (std::memcmp(address, VerifiedPrologue, sizeof(VerifiedPrologue)) != 0) return 0;
    setFloat = reinterpret_cast<SetFloat>(module + SetFloatOffset);
    return 1;
}
#endif

KOE_EXPORT int WriteWaterfallMaterialBatch(const Write* writes, int count) {
    if (setFloat == nullptr || writes == nullptr || count <= 0) return 0;
    if (count == 1) {
        if (writes->material == nullptr) return 0;
        setFloat(writes->material, writes->property, writes->value);
        return 1;
    }
    for (int i = 0; i < count; ++i) {
        if (writes[i].material == nullptr) return 0;
    }
    for (int i = 0; i < count; ++i) {
        const auto& write = writes[i];
        setFloat(write.material, write.property, write.value);
    }
    return count;
}
