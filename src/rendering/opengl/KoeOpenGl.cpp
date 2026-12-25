// SPDX-License-Identifier: MIT
#include "WetSurfaceShader.h"
#include "HorizonShader.h"
#if defined(__APPLE__)
#include <OpenGL/gl3.h>
#else
#define GL_GLEXT_PROTOTYPES 1
#include <GL/gl.h>
#include <GL/glext.h>
#endif
#include <dlfcn.h>
#include <atomic>
#include <cstdlib>
#include <cstring>

#define KOE_EXPORT extern "C" __attribute__((visibility("default")))

namespace
{
template<class T>
T Export(const char* name)
{
#if defined(__APPLE__)
    static void* library = dlopen("/System/Library/Frameworks/OpenGL.framework/OpenGL", RTLD_LOCAL | RTLD_NOW);
    return library ? reinterpret_cast<T>(dlsym(library, name)) : nullptr;
#else
    auto address = dlsym(RTLD_NEXT, name);
    if (!address)
    {
        static void* library = dlopen("libGL.so.1", RTLD_NOW | RTLD_NOLOAD);
        if (library) address = dlsym(library, name);
    }
    return reinterpret_cast<T>(address);
#endif
}

bool EnabledAtLaunch(const char* option)
{
    const char* value = std::getenv(option);
    return value && std::strcmp(value, "1") == 0;
}

std::atomic<bool> wetEnabled{EnabledAtLaunch("KOE_GL_WET_SLOPE")};
std::atomic<bool> horizonEnabled{EnabledAtLaunch("KOE_GL_HORIZON_SEAM")};
std::atomic<unsigned long long> wetPatched{0}, horizonPatched{0};
#if !defined(__APPLE__)
std::atomic<decltype(&glShaderSource)> resolvedShaderSource{};
#endif

bool Sha256Matches(std::string_view body, std::string_view expected)
{
#if defined(__APPLE__)
    using Sha256 = unsigned char* (*)(const unsigned char*, unsigned int, unsigned char*);
    static const auto hash = reinterpret_cast<Sha256>(dlsym(RTLD_DEFAULT, "CC_SHA256"));
#else
    using Sha256 = unsigned char* (*)(const unsigned char*, std::size_t, unsigned char*);
    static const auto hash = [] {
        auto module = dlopen("libcrypto.so.3", RTLD_NOW | RTLD_LOCAL);
        if (!module) module = dlopen("libcrypto.so.1.1", RTLD_NOW | RTLD_LOCAL);
        return module ? reinterpret_cast<Sha256>(dlsym(module, "SHA256")) : nullptr;
    }();
#endif
    if (!hash) return false;
    unsigned char bytes[32];
    if (!hash(reinterpret_cast<const unsigned char*>(body.data()), body.size(), bytes)) return false;
    constexpr char hex[] = "0123456789abcdef";
    for (std::size_t i = 0; i < sizeof(bytes); ++i)
        if (expected[i * 2] != hex[bytes[i] >> 4] || expected[i * 2 + 1] != hex[bytes[i] & 15]) return false;
    return true;
}

bool CompilerAccepts(GLuint original, decltype(&glShaderSource) setSource, const GLchar* source, GLint length)
{
    static const auto get = Export<decltype(&glGetShaderiv)>("glGetShaderiv");
    static const auto create = Export<decltype(&glCreateShader)>("glCreateShader");
    static const auto compile = Export<decltype(&glCompileShader)>("glCompileShader");
    static const auto destroy = Export<decltype(&glDeleteShader)>("glDeleteShader");
    if (!get || !create || !compile || !destroy) return false;
    GLint type = 0;
    get(original, GL_SHADER_TYPE, &type);
    if (type != GL_FRAGMENT_SHADER) return false;
    const auto candidate = create(GL_FRAGMENT_SHADER);
    if (!candidate) return false;
    setSource(candidate, 1, &source, &length);
    compile(candidate);
    GLint success = GL_FALSE;
    get(candidate, GL_COMPILE_STATUS, &success);
    destroy(candidate);
    return success == GL_TRUE;
}

// Unity normally terminates the program with LF or with the closing brace.
// Preserve the original matcher for split markers or trailing driver text.
bool CandidateBody(std::string_view first, std::string_view last, std::size_t total, bool wet, bool horizon)
{
    const auto start = first.find(koe::CameraUniform);
    if (start == first.npos) return first.size() != total;
    auto size = total - start;
    if (last.size() >= 2 && last.substr(last.size() - 2) == "\n}") ++size;
    else if (last.size() < 3 || last.substr(last.size() - 3) != "\n}\n") return true;
    using namespace koe::horizon;
    return (wet && (size == koe::wetShort || size == koe::wetLong)) ||
           (horizon && (size == LinuxBase || size == BaseA || size == ExtendedA || size == BaseB || size == ExtendedB));
}

bool CollectSource(GLsizei count, const GLchar* const* strings, const GLint* lengths, bool wet, bool horizon, std::string& output)
{
    if (count <= 0 || count > 32 || !strings) return false;
    const std::size_t limit = horizon ? 192000 : 40000;
    std::size_t sizes[32];
    std::size_t total = 0;
    for (GLsizei i = 0; i < count; ++i)
    {
        if (!strings[i]) return false;
        sizes[i] = lengths && lengths[i] >= 0 ? static_cast<std::size_t>(lengths[i]) : std::strlen(strings[i]);
        if (sizes[i] > limit - total) return false;
        total += sizes[i];
    }
    if (total < (wet ? koe::wetShort : koe::horizon::LinuxBase)) return false;
    if (!CandidateBody({strings[0], sizes[0]}, {strings[count - 1], sizes[count - 1]}, total, wet, horizon))
        return false;
    output.reserve(total + 1);
    for (GLsizei i = 0; i < count; ++i) output.append(strings[i], sizes[i]);
    // Unity 2019 strips the last LF before glShaderSource. Normalize the
    // scratch buffer only. Unapproved shaders go to GL with the original spans.
    if (output.size() >= 2 && output.compare(output.size() - 2, 2, "\n}") == 0)
        output.push_back('\n');
    return true;
}

void SetShaderSource(GLuint shader, GLsizei count, const GLchar* const* strings, const GLint* lengths)
{
    auto setSource = decltype(&glShaderSource){nullptr};
#if !defined(__APPLE__)
    setSource = resolvedShaderSource.load(std::memory_order_relaxed);
#endif
    if (!setSource)
    {
        static const auto original = Export<decltype(&glShaderSource)>("glShaderSource");
        setSource = original;
    }
    if (!setSource) return;
    const bool wet = wetEnabled.load(std::memory_order_relaxed);
    const bool horizon = horizonEnabled.load(std::memory_order_relaxed);
    if (wet || horizon)
    {
        try
        {
            std::string source;
            if (CollectSource(count, strings, lengths, wet, horizon, source))
            {
                const bool wetMatch = wet && koe::PatchWetSurface(source, Sha256Matches);
                const bool horizonMatch = !wetMatch && horizon && koe::PatchHorizonSeam(source, Sha256Matches);
                const auto* code = source.data();
                const auto length = static_cast<GLint>(source.size());
                if ((wetMatch || horizonMatch) && CompilerAccepts(shader, setSource, code, length))
                {
                    setSource(shader, 1, &code, &length);
                    ++(wetMatch ? wetPatched : horizonPatched);
                    return;
                }
            }
        }
        catch (...) {} // Forward the original source on any setup failure.
    }
    setSource(shader, count, strings, lengths);
}
}

#if defined(__APPLE__)
__attribute__((used, section("__DATA,__interpose")))
static const struct { const void* replacement; const void* original; } shaderInterpose = {
    reinterpret_cast<const void*>(SetShaderSource), reinterpret_cast<const void*>(glShaderSource),
};
#else
KOE_EXPORT void glShaderSource(GLuint shader, GLsizei count, const GLchar* const* strings, const GLint* lengths)
{
    SetShaderSource(shader, count, strings, lengths);
}

KOE_EXPORT void* KoeAdoptGlShaderSource(void* original)
{
    auto call = reinterpret_cast<decltype(&glShaderSource)>(original);
    if (call && call != glShaderSource) resolvedShaderSource.store(call, std::memory_order_relaxed);
    return reinterpret_cast<void*>(glShaderSource);
}

namespace
{
using Procedure = void (*)();
using Resolver = Procedure (*)(const char*);

Procedure Resolve(Resolver next, const char* name)
{
    auto original = next ? next(name) : nullptr;
    return original && name && std::strcmp(name, "glShaderSource") == 0 ?
        reinterpret_cast<Procedure>(KoeAdoptGlShaderSource(reinterpret_cast<void*>(original))) : original;
}
}

KOE_EXPORT Procedure eglGetProcAddress(const char* name)
{
    static const auto next = Export<Resolver>("eglGetProcAddress");
    return Resolve(next, name);
}

KOE_EXPORT Procedure glXGetProcAddress(const unsigned char* name)
{
    static const auto next = Export<Resolver>("glXGetProcAddress");
    return Resolve(next, reinterpret_cast<const char*>(name));
}

KOE_EXPORT Procedure glXGetProcAddressARB(const unsigned char* name)
{
    static const auto next = Export<Resolver>("glXGetProcAddressARB");
    return Resolve(next, reinterpret_cast<const char*>(name));
}
#endif

KOE_EXPORT void KoeEnableGlWetSlope(int value) { wetEnabled.store(value != 0, std::memory_order_relaxed); }
KOE_EXPORT unsigned long long KoeGlWetSlopeReplacements() { return wetPatched.load(); }
KOE_EXPORT void KoeEnableGlHorizonSeam(int value) { horizonEnabled.store(value != 0, std::memory_order_relaxed); }
KOE_EXPORT unsigned long long KoeGlHorizonReplacements() { return horizonPatched.load(); }
