// SPDX-License-Identifier: MIT
// Compile this fixture alone. The Objective-C message receiver is a CPU recorder.
#include <dlfcn.h>
#include <cstdlib>
#include <cstring>
#include <iostream>
#include <fstream>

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
    if (target != &calls || !value || slot > 1 || (length != 32 && length != 1536 && length != 192)) std::abort();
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


static int CheckTransforms(const char* path)
{
    constexpr auto capacity = koe::MetalTransformBank::capacity;
    static_assert(capacity == 1536, "Unity shadow bank ABI");
    std::array<unsigned char,capacity> packet{};
    if (path)
    {
        std::ifstream f(path,std::ios::binary);
        std::uint32_t draws = 0;
        f.read(reinterpret_cast<char*>(&draws),4);
        if (!f || draws!=24) return 10;
        for(std::size_t i=0; i<draws; ++i)
        {
            std::uint32_t points=0, indices=0;
            f.read(reinterpret_cast<char*>(&points),4);
            f.read(reinterpret_cast<char*>(&indices),4);
            f.read(reinterpret_cast<char*>(packet.data()+i*64),64);
            if(!f || !points || points>131070 || !indices || indices>1048576) return 11;
            f.seekg(points*12+indices*2, std::ios::cur);
        }
        if(f.peek()!=std::char_traits<char>::eof())return 12;
    }
    auto encoder=KoeBeginMetalBindings(&calls);
    if(!encoder || encoder->transforms) return 13;
    unsigned char small[32]{};
    KoeSetMetalBytes(encoder,0,small,32,0);
    if(encoder->transforms)return 14;
    auto data=packet;
    const auto origin=calls[2];
    for (int i=0;i<10000;++i)
    {
        // Every matrix block is owned by this simulated encoder. Interleave
        // a short write on a different slot and fragment state on the same slot.
        KoeSetMetalBytes(encoder,0,small,32,0);
        KoeSetMetalBytes(encoder,1,small,32,1);
        KoeSetMetalBytes(encoder,0,data.data(),data.size(),1);
    }
    if(!encoder->transforms || calls[2]!=origin+1) return 15;
    data.back()^=1;
    KoeSetMetalBytes(encoder,0,data.data(),data.size(),1);
    if(calls[2]!=origin+2)return 16;
    KoeSetMetalBytes(encoder,0,data.data(),192,1);
    KoeSetMetalBytes(encoder,0,data.data(),192,1);
    if(calls[2]!=origin+3)return 17;
    KoeSetMetalBuffer(encoder,0,small,32,1);
    KoeSetMetalBuffer(encoder,0,small,32,1);
    KoeSetMetalBytes(encoder,0,data.data(),192,1);
    if(calls[2]!=origin+4)return 18;
    KoeSetMetalBytes(encoder,0,small,32,1);
    KoeSetMetalBytes(encoder,0,data.data(),192,1);
    if(calls[2]!=origin+6)return 19;
    // Invalidate all tables and change the slot. A dropped write to a
    // different slot must be impossible even for a byte-identical payload.
    KoeInvalidateMetalBindings(encoder);
    KoeSetMetalBytes(encoder,0,data.data(),192,1);
    KoeSetMetalBytes(encoder,0,data.data(),192,0);
    if(calls[2]!=origin+8)return 20;
    KoeEndMetalBindings(encoder);
    encoder=KoeBeginMetalBindings(&calls);
    if(!encoder)return 21;
    KoeSetMetalBytes(encoder,0,data.data(),192,0);
    KoeEndMetalBindings(encoder);
    if (calls[2]!=origin+9)return 22;
    if (koe::MetalTransformBank::eligible(small,129,0) ||
        koe::MetalTransformBank::eligible(small,capacity+64,0) ||
        koe::MetalTransformBank::eligible(nullptr,192,0) ||
        koe::MetalTransformBank::eligible(small,192,31))
        return 23;
    std::cout<<"Metal matrix replay: inputs=10000 sends=1 storage="<<sizeof(koe::MetalTransformBank)
        <<" geometry="<<(path?"stock":"synthetic")<<"\n";
    return 0;
}

int main(int argc, char** argv)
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
    return calls[0] == 2 && calls[1] == 2 && calls[2] == 8 && calls[3] == 6 ? CheckTransforms(argc == 2 ? argv[1] : nullptr) : 3;
}
