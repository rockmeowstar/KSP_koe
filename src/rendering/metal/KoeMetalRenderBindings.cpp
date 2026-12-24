// SPDX-License-Identifier: MIT
#include "MetalRenderBindings.h"

#include <dlfcn.h>
#include <new>

namespace
{
using Slot = std::size_t;
using Stage = koe::MetalRenderBindings::Stage;
using SendBinding = void (*)(void*, void*, const void*, Slot, Slot);
using RegisterSelector = void* (*)(const char*);

struct Dispatch
{
    SendBinding send{};
    void* buffers[2]{};
    void* bytes[2]{};
};

Dispatch BindSelectors()
{
    static void* objc = dlopen("/usr/lib/libobjc.A.dylib", RTLD_NOW | RTLD_LOCAL);
    if (!objc) return {};
    const auto selector = reinterpret_cast<RegisterSelector>(dlsym(objc, "sel_registerName"));
    const auto message = reinterpret_cast<SendBinding>(dlsym(objc, "objc_msgSend"));
    if (!selector || !message) return {};
    return {message, {selector("setVertexBuffer:offset:atIndex:"), selector("setFragmentBuffer:offset:atIndex:")},
        {selector("setVertexBytes:length:atIndex:"), selector("setFragmentBytes:length:atIndex:")}};
}

struct Pass
{
    void* encoder;
    const Dispatch& calls;
    koe::MetalRenderBindings bindings;
};
}

#define KOE_METAL_EXPORT extern "C" __attribute__((visibility("default")))

KOE_METAL_EXPORT Pass* KoeBeginMetalBindings(void* encoder)
{
    if (!encoder) return nullptr;
    static const auto calls = BindSelectors();
    if (!calls.send) return nullptr;
    return new (std::nothrow) Pass{encoder, calls, {}};
}

KOE_METAL_EXPORT void KoeSetMetalBuffer(Pass* pass, unsigned stage, void* buffer, Slot offset, Slot slot)
{
    if (!pass || stage > 1) return;
    if (pass->bindings.bindBuffer(static_cast<Stage>(stage), buffer, offset, slot))
        pass->calls.send(pass->encoder, pass->calls.buffers[stage], buffer, offset, slot);
}

KOE_METAL_EXPORT void KoeSetMetalBytes(Pass* pass, unsigned stage, const void* bytes, Slot count, Slot slot)
{
    if (!pass || stage > 1) return;
    if (pass->bindings.bindBytes(static_cast<Stage>(stage), bytes, count, slot))
        pass->calls.send(pass->encoder, pass->calls.bytes[stage], bytes, count, slot);
}

KOE_METAL_EXPORT void KoeInvalidateMetalBindings(Pass* pass)
{
    if (pass) pass->bindings.invalidateTables();
}

KOE_METAL_EXPORT void KoeEndMetalBindings(Pass* pass)
{
    delete pass;
}
