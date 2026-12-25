// SPDX-License-Identifier: MIT
#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <GL/gl.h>
#include <GL/glext.h>
#include <cstdio>
#include <cstdlib>
#include <dlfcn.h>
#include <fstream>
#include <iterator>
#include <string>

namespace
{
void Require(bool ok, const char* message)
{
    if (ok) return;
    std::fprintf(stderr, "%s\n", message);
    std::exit(1);
}

template<class T>
T Resolve(const char* name)
{
    auto entry = reinterpret_cast<T>(eglGetProcAddress(name));
    Require(entry != nullptr, name);
    return entry;
}

void Test(PFNGLSHADERSOURCEPROC setSource, GLuint shader, const std::string& source, const char* signature, bool patched, bool single = false, std::size_t split = 0)
{
    const auto get = Resolve<PFNGLGETSHADERIVPROC>("glGetShaderiv");
    const auto getSource = Resolve<PFNGLGETSHADERSOURCEPROC>("glGetShaderSource");
    const auto compile = Resolve<PFNGLCOMPILESHADERPROC>("glCompileShader");
    const auto log = Resolve<PFNGLGETSHADERINFOLOGPROC>("glGetShaderInfoLog");
    // Unity sends source fragments and explicit lengths on some GL drivers.
    if (!split) split = source.size() / 2;
    const char* parts[] = {source.data(), source.data() + split};
    const GLint lengths[] = {static_cast<GLint>(split), static_cast<GLint>(source.size() - split)};
    if (single) setSource(shader, 1, parts, nullptr);
    else setSource(shader, 2, parts, lengths);
    GLint length = 0;
    get(shader, GL_SHADER_SOURCE_LENGTH, &length);
    Require(length > 0, "No GL shader source");
    std::string actual(static_cast<std::size_t>(length), '\0');
    getSource(shader, length, nullptr, actual.data());
    Require((actual.find(signature) != actual.npos) == patched, "Incorrect shader replacement");
    compile(shader);
    GLint success = GL_FALSE;
    get(shader, GL_COMPILE_STATUS, &success);
    if (success != GL_TRUE)
    {
        char errors[4096]{};
        log(shader, sizeof(errors), nullptr, errors);
        Require(false, errors);
    }
    Require(glGetError() == GL_NO_ERROR, "OpenGL error after shader compilation");
}

}

int main(int argc, char** argv)
{
    Require(argc >= 8, "Usage: Test-OpenGlShaderFixes <layer.so> <two wet fragments> <four or more horizon fragments>");
    const auto open = Resolve<PFNEGLGETPLATFORMDISPLAYEXTPROC>("eglGetPlatformDisplayEXT");
    const auto display = open(EGL_PLATFORM_SURFACELESS_MESA, EGL_DEFAULT_DISPLAY, nullptr);
    Require(display != EGL_NO_DISPLAY && eglInitialize(display, nullptr, nullptr), "Could not initialize Mesa EGL");
    Require(eglBindAPI(EGL_OPENGL_API), "OpenGL unavailable in EGL");
    const EGLint configAttributes[] = {EGL_RENDERABLE_TYPE, EGL_OPENGL_BIT, EGL_SURFACE_TYPE, EGL_PBUFFER_BIT, EGL_NONE};
    EGLConfig config{};
    EGLint count = 0;
    Require(eglChooseConfig(display, configAttributes, &config, 1, &count) && count == 1, "No EGL config");
    const EGLint contextAttributes[] = {EGL_CONTEXT_MAJOR_VERSION, 4, EGL_CONTEXT_MINOR_VERSION, 1,
        EGL_CONTEXT_OPENGL_PROFILE_MASK, EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT, EGL_NONE};
    const auto context = eglCreateContext(display, config, EGL_NO_CONTEXT, contextAttributes);
    Require(context != EGL_NO_CONTEXT && eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, context), "No GL core context");
    std::printf("OpenGL %s, renderer %s\n", glGetString(GL_VERSION), glGetString(GL_RENDERER));

    auto module = dlopen(argv[1], RTLD_NOW | RTLD_NOLOAD);
    Require(module != nullptr, "Expected the KOE graphics adapter to be preloaded");
    using Toggle = void (*)(int);
    using Counter = unsigned long long (*)();
    const auto wet = reinterpret_cast<Toggle>(dlsym(module, "KoeEnableGlWetSlope"));
    const auto horizon = reinterpret_cast<Toggle>(dlsym(module, "KoeEnableGlHorizonSeam"));
    const auto wetReplacements = reinterpret_cast<Counter>(dlsym(module, "KoeGlWetSlopeReplacements"));
    const auto horizonReplacements = reinterpret_cast<Counter>(dlsym(module, "KoeGlHorizonReplacements"));
    Require(wet && horizon && wetReplacements && horizonReplacements, "Missing GL adapter controls");
    const auto create = Resolve<PFNGLCREATESHADERPROC>("glCreateShader");
    const auto destroy = Resolve<PFNGLDELETESHADERPROC>("glDeleteShader");
    auto ordinary = Resolve<PFNGLSHADERSOURCEPROC>("glShaderSource");
    PFNGLSHADERSOURCEPROC direct = nullptr, byEgl = nullptr;
    void* fixture = nullptr;
    if (const char* path = std::getenv("KOE_TEST_UNITY_GL_RESOLVER"))
    {
        fixture = dlopen(path, RTLD_NOW | RTLD_LOCAL);
        Require(fixture != nullptr, "Missing Unity-style dynamic resolver fixture");
        using Entry = void* (*)();
        auto directEntry = reinterpret_cast<Entry>(dlsym(fixture, "DirectGlShaderSource"));
        auto eglEntry = reinterpret_cast<Entry>(dlsym(fixture, "EglGlShaderSource"));
        Require(directEntry && eglEntry, "Missing fixture exports");
        direct = reinterpret_cast<PFNGLSHADERSOURCEPROC>(directEntry());
        byEgl = reinterpret_cast<PFNGLSHADERSOURCEPROC>(eglEntry());
        Require(direct && byEgl, "Unity-style procedure lookup failed");
    }
    for (int i = 2; i < argc; ++i)
    {
        std::ifstream input(argv[i], std::ios::binary);
        Require(input.good(), "Missing fragment source");
        std::string source{std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};
        const auto header = source.find("#define UNITY_SUPPORTS_UNIFORM_LOCATION 1");
        Require(header != source.npos, "Unexpected Unity shader header");
        source[header + sizeof("#define UNITY_SUPPORTS_UNIFORM_LOCATION ") - 1] = '0';
        const auto shader = create(GL_FRAGMENT_SHADER);
        Require(shader != 0, "Could not create shader");
        const auto enable = i < 4 ? wet : horizon;
        const char* signature = i < 4 ? "koeGeometricSlope" : "koeTangentRadius";
        const auto setSource = fixture ? (i % 2 == 0 ? direct : byEgl) : ordinary;
        enable(0);
        Test(setSource, shader, source, signature, false);
        enable(1);
        Test(setSource, shader, source, signature, true);
        // Compare the exported bundle spelling and UnityPlayer's no-LF input.
        auto other = source;
        if (other.back() == '}') other.push_back('\n');
        else if (other.size() >= 2 && other[other.size() - 2] == '}' && other.back() == '\n') other.pop_back();
        else Require(false, "Unexpected Unity shader terminator");
        Test(setSource, shader, other, signature, true);
        Test(setSource, shader, other, signature, true, true);
        Test(setSource, shader, source, signature, true, true);
        const auto camera = source.find("_WorldSpaceCameraPos");
        Require(camera != source.npos, "Missing camera marker");
        Test(setSource, shader, source, signature, true, false, camera + 5);
        Test(setSource, shader, other, signature, true, false, other.size() - 1);
        auto sameLength = source;
        const auto space = sameLength.find(' ', source.find("void main()"));
        Require(space != source.npos, "Missing whitespace after main");
        sameLength[space] = '\t';
        Test(setSource, shader, sameLength, signature, false, true);
        const auto change = source.find("u_xlat", source.find("void main()"));
        Require(change != source.npos, "Missing fragment slope variable");
        source.insert(change, " ");
        Test(setSource, shader, source, signature, false);
        destroy(shader);
    }
    Require(wetReplacements() == 12 && horizonReplacements() == static_cast<unsigned>(6 * (argc - 4)), "Unexpected variant replacement count");
    if (fixture) dlclose(fixture);
    dlclose(module);
    eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
    eglDestroyContext(display, context);
    eglTerminate(display);
    std::puts("PASS: wet-surface and horizon variants compile; disabled and changed sources remain original.");
}
