// SPDX-License-Identifier: MIT
// Mesa surfaceless fixture only. No game state is intercepted by this executable.
#define GL_GLEXT_PROTOTYPES 1
#include "../src/rendering/opengl/UniformVectorReplay.h"
#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <GL/gl.h>
#include <algorithm>
#include <array>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>

namespace
{
void Require(bool good, const char *reason)
{
    if (!good)
    {
        std::fprintf(stderr, "%s\n", reason);
        std::exit(1);
    }
}

GLuint Compile(GLenum type, const char *source)
{
    const auto shader = glCreateShader(type);
    glShaderSource(shader, 1, &source, nullptr);
    glCompileShader(shader);
    int status = 0;
    glGetShaderiv(shader, GL_COMPILE_STATUS, &status);
    Require(status != 0, "Shader compilation");
    return shader;
}

enum Mode
{
    Serial,
    Owner,
    Checked
};
struct Stats
{
    unsigned sent{}, skipped{}, stale{};
};

struct Scope
{
    koe::UniformVectorReplay cache;
    GLuint program;
    GLint first;
    Stats counters{};
    Scope(GLuint shader, GLint slot) : program(shader), first(slot) {}

    bool same(const float *source) const
    {
        int current = 0;
        glGetIntegerv(GL_CURRENT_PROGRAM, &current);
        if (current != int(program))
            return false;
        for (int i = 0; i < 4; i++)
        {
            float actual[4];
            glGetUniformfv(program, first + i, actual);
            if (std::memcmp(source + 4 * i, actual, sizeof(actual)))
                return false;
        }
        return true;
    }

    void push(Mode mode, const float *data)
    {
        if (mode != Serial && cache.unchanged(first, 4, data))
        {
            if (mode == Owner || same(data))
            {
                ++counters.skipped;
                return;
            }
            ++counters.stale;
            cache.clear();
        }
        ++counters.sent;
        glUniform4fv(first, 4, data);
    }
};

using Pixels = std::array<unsigned char, 64 * 64 * 4>;
Pixels render(GLuint shader, GLint slot, Mode mode)
{
    Scope lane(shader, slot);
    Pixels image{};
    glEnable(GL_SCISSOR_TEST);
    glDisable(GL_DITHER);
    for (unsigned n = 0; n < 64 * 64; ++n)
    {
        std::array<float, 16> values;
        for (unsigned k = 0; k < values.size(); ++k)
            values[k] = float((n / 5 + 29 * k) % 251) / 255.0f;
        if (n % 13 == 1)
        {
            glUniform4f(slot + 1, 0, 0, 0, 0);
            if (mode == Owner)
                lane.cache.clear();
        }
        lane.push(mode, values.data());
        glScissor(n % 64, n / 64, 1, 1);
        glDrawArrays(GL_TRIANGLES, 0, 3);
    }
    glDisable(GL_SCISSOR_TEST);
    glReadPixels(0, 0, 64, 64, GL_RGBA, GL_UNSIGNED_BYTE, image.data());
    Require(glGetError() == GL_NO_ERROR, "GL readback failed");
    Require(lane.counters.sent > 0 && (mode == Serial || lane.counters.skipped > 0), "Invalid counters");
    Require(mode != Checked || lane.counters.stale > 0, "External writes went undetected");
    std::printf("render mode=%d sent=%u skipped=%u stale=%u\n", mode, lane.counters.sent, lane.counters.skipped,
                lane.counters.stale);
    return image;
}

void bench(GLuint shader, GLint slot, int period)
{
    constexpr int rounds = 15, calls = 250000;
    double samples[3][rounds]{};
    unsigned hits[3]{};
    std::array<float, 16> data{};
    for (int pass = -3; pass < rounds; ++pass)
        for (int step = 0; step < 3; ++step)
        {
            auto mode = static_cast<Mode>((pass + step + 3) % 3);
            Scope lane(shader, slot);
            const auto start = std::chrono::steady_clock::now();
            for (int i = 0; i < calls; ++i)
            {
                // Different, 25% redundant or constant. Input generation is identical.
                data[0] = static_cast<float>(period == 0 ? 0 : (i - i / period));
                lane.push(mode, data.data());
            }
            const auto end = std::chrono::steady_clock::now();
            if (pass >= 0)
                samples[mode][pass] = std::chrono::duration<double, std::milli>(end - start).count();
            hits[mode] = lane.counters.skipped;
            Require(glGetError() == GL_NO_ERROR && !lane.counters.stale, "Invalid benchmark state");
        }
    for (int i = 0; i < 3; ++i)
        std::sort(samples[i], samples[i] + rounds);
    Require(hits[1] == hits[2], "Unchecked and checked paths diverged within owned stream");
    std::printf("period=%d skipped=%u/%d baseline=%.3f owned=%.3f verified=%.3f ms bytes=%zu\n", period,
                hits[1], calls, samples[0][rounds / 2], samples[1][rounds / 2], samples[2][rounds / 2],
                sizeof(Scope));
}
} // namespace

int main()
{
    auto get = reinterpret_cast<PFNEGLGETPLATFORMDISPLAYEXTPROC>(eglGetProcAddress("eglGetPlatformDisplayEXT"));
    Require(get != nullptr, "Missing EGL");
    auto display = get(EGL_PLATFORM_SURFACELESS_MESA, EGL_DEFAULT_DISPLAY, nullptr);
    Require(display != EGL_NO_DISPLAY && eglInitialize(display, nullptr, nullptr) && eglBindAPI(EGL_OPENGL_API),
            "No display");
    const EGLint cfg[] = {EGL_RENDERABLE_TYPE, EGL_OPENGL_BIT, EGL_SURFACE_TYPE, EGL_PBUFFER_BIT, EGL_NONE};
    EGLConfig config{};
    EGLint found{};
    Require(eglChooseConfig(display, cfg, &config, 1, &found) && found, "No configuration");
    const EGLint params[] = {EGL_CONTEXT_MAJOR_VERSION,
                             4,
                             EGL_CONTEXT_MINOR_VERSION,
                             1,
                             EGL_CONTEXT_OPENGL_PROFILE_MASK,
                             EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT,
                             EGL_NONE};
    auto ctx = eglCreateContext(display, config, EGL_NO_CONTEXT, params);
    Require(ctx != EGL_NO_CONTEXT && eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, ctx),
            "No core context");
    auto vs = Compile(GL_VERTEX_SHADER, R"(#version 410 core
    void main(){vec2 uv=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(uv*2-1,0,1);})");
    auto fs = Compile(GL_FRAGMENT_SHADER, R"(#version 410 core
    uniform vec4 block[4];
    out vec4 color;
    void main(){color=block[0]*0.1+block[1]*0.4+block[2]*0.3+block[3]*0.2;})");
    auto p = glCreateProgram();
    glAttachShader(p, vs);
    glAttachShader(p, fs);
    glLinkProgram(p);
    GLint ok = 0;
    glGetProgramiv(p, GL_LINK_STATUS, &ok);
    Require(ok != 0, "Link failed");
    glUseProgram(p);
    const int slot = glGetUniformLocation(p, "block[0]");
    Require(slot >= 0, "No vector block");
    GLuint fbo, rb, vao;
    glGenFramebuffers(1, &fbo);
    glBindFramebuffer(GL_FRAMEBUFFER, fbo);
    glGenRenderbuffers(1, &rb);
    glBindRenderbuffer(GL_RENDERBUFFER, rb);
    glRenderbufferStorage(GL_RENDERBUFFER, GL_RGBA8, 64, 64);
    glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, rb);
    glGenVertexArrays(1, &vao);
    glBindVertexArray(vao);
    glViewport(0, 0, 64, 64);
    Require(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE, "No framebuffer");
    auto reference = render(p, slot, Serial);
    Require(std::adjacent_find(reference.begin(), reference.end(), std::not_equal_to<unsigned char>()) !=
                reference.end(),
            "Flat control");
    Require(render(p, slot, Owner) == reference && render(p, slot, Checked) == reference, "Pixel mismatch");
    for (int period : {4, 0, 1000000})
        bench(p, slot, period);
    glDeleteRenderbuffers(1, &rb);
    glDeleteFramebuffers(1, &fbo);
    glDeleteVertexArrays(1, &vao);
    glUseProgram(0);
    glDeleteProgram(p);
    glDeleteShader(vs);
    glDeleteShader(fs);
    eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
    eglDestroyContext(display, ctx);
    eglTerminate(display);
}
