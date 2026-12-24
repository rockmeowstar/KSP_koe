// SPDX-License-Identifier: MIT
// This fixture mimics the standalone player's dynamic GL lookup without loading Unity.
#include <dlfcn.h>

extern "C" void* DirectGlShaderSource()
{
    auto module = dlopen("libGL.so.1", RTLD_NOW | RTLD_NOLOAD);
    void* volatile address = module ? dlsym(module, "glShaderSource") : nullptr;
    return address;
}

extern "C" void* EglGlShaderSource()
{
    auto module = dlopen("libEGL.so.1", RTLD_NOW | RTLD_NOLOAD);
    if (!module) return nullptr;
    auto get = reinterpret_cast<void* (*)(const char*)>(dlsym(module, "eglGetProcAddress"));
    void* volatile address = get ? get("glShaderSource") : nullptr;
    return address;
}
