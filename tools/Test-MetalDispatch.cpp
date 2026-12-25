// SPDX-License-Identifier: MIT
// Compile this fixture alone. The Objective-C message receiver is a CPU recorder.
#include <dlfcn.h>
#include <cstdlib>
#include <cstring>
#include <iostream>

static unsigned calls[4]{};
static const char* names[] = {
    "setVertexBuffer:offset:atIndex:", "setFragmentBuffer:offset:atIndex:",
    "setVertexBytes:length:atIndex:", "setFragmentBytes:length:atIndex:"
};

static void* lookup(const char* name)
{
    for (unsigned i = 0; i < 4; ++i)
        if (std::strcmp(names[i], name) == 0) return &calls[i];
    std::abort();
}

static void record(void* target, void* selector, const void* value, std::size_t length, std::size_t slot)
{
    if (target != &calls || !value || slot > 1 || length != 32) std::abort();
    ++*static_cast<unsigned*>(selector);
}

static void* openRuntime(const char* path, int)
{
    if (std::strcmp(path, "/usr/lib/libobjc.A.dylib") != 0) std::abort();
    return &calls;
}

static void* symbol(void* module, const char* name)
{
    if (module != &calls) std::abort();
    if (std::strcmp(name, "sel_registerName") == 0) return reinterpret_cast<void*>(&lookup);
    if (std::strcmp(name, "objc_msgSend") == 0) return reinterpret_cast<void*>(&record);
    std::abort();
}

#define dlopen openRuntime
#define dlsym symbol
#include "../src/rendering/metal/KoeMetalRenderBindings.cpp"
#undef dlopen
#undef dlsym

int main()
{
    unsigned char bytes[32]{};
    if (KoeBeginMetalBindings(nullptr)) return 1;
    for (unsigned pass = 0; pass < 2; ++pass)
    {
        auto encoder = KoeBeginMetalBindings(&calls);
        if (!encoder) return 2;
        for (unsigned stage = 0; stage < 2; ++stage)
        {
            for (unsigned i = 0; i < 10000; ++i)
                KoeSetMetalBytes(encoder, stage, bytes, sizeof(bytes), i % 2);
            KoeSetMetalBuffer(encoder, stage, bytes, 32, 0);
            KoeSetMetalBuffer(encoder, stage, bytes, 32, 0);
            KoeSetMetalBytes(encoder, stage, bytes, sizeof(bytes), 0);
        }
        KoeInvalidateMetalBindings(encoder);
        KoeSetMetalBytes(encoder, 0, bytes, sizeof(bytes), 0);
        KoeEndMetalBindings(encoder);
    }
    std::cout << "Metal mock sends V/F buffers and V/F bytes:";
    for (auto n : calls) std::cout << ' ' << n;
    std::cout << '\n';
    return calls[0] == 2 && calls[1] == 2 && calls[2] == 8 && calls[3] == 6 ? 0 : 3;
}
