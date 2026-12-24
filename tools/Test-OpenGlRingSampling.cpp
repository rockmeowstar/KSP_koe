// SPDX-License-Identifier: MIT
#define GL_GLEXT_PROTOTYPES 1
#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <GL/gl.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <iostream>
#include <iterator>
#include <string>
#include <vector>

namespace
{
constexpr int Width = 80, Height = 48;
using Color = std::array<float, 4>;
using Image = std::array<Color, Width * Height>;

void Check(bool condition, const char* message)
{
    if (condition) return;
    std::fprintf(stderr, "%s\n", message);
    std::exit(1);
}

void Read(std::istream& stream, void* data, size_t size)
{
    Check(static_cast<bool>(stream.read(static_cast<char*>(data), size)), "Truncated ring sampling fixture");
}

GLuint Shader(GLenum kind, const char* text)
{
    const auto shader = glCreateShader(kind);
    glShaderSource(shader, 1, &text, nullptr);
    glCompileShader(shader);
    GLint valid = GL_FALSE;
    glGetShaderiv(shader, GL_COMPILE_STATUS, &valid);
    if (!valid)
    {
        char log[4096];
        glGetShaderInfoLog(shader, sizeof(log), nullptr, log);
        Check(false, log);
    }
    return shader;
}

GLuint Program(GLuint vertex, const char* fragment)
{
    auto pixel = Shader(GL_FRAGMENT_SHADER, fragment);
    auto program = glCreateProgram();
    glAttachShader(program, vertex);
    glAttachShader(program, pixel);
    glLinkProgram(program);
    GLint valid = GL_FALSE;
    glGetProgramiv(program, GL_LINK_STATUS, &valid);
    if (!valid)
    {
        char log[4096];
        glGetProgramInfoLog(program, sizeof(log), nullptr, log);
        Check(false, log);
    }
    glDeleteShader(pixel);
    return program;
}

void Draw(GLuint program, Color coordinates, Image& image)
{
    glUseProgram(program);
    glUniform4fv(glGetUniformLocation(program, "uvRect"), 1, coordinates.data());
    glDrawArrays(GL_TRIANGLES, 0, 3);
    glReadPixels(0, 0, Width, Height, GL_RGBA, GL_FLOAT, image.data());
    Check(glGetError() == GL_NO_ERROR, "OpenGL ring sampling failed");
}
}

int main(int argc, char** argv)
{
    Check(argc == 4, "Usage: Test-OpenGlRingSampling <atlas> <source-generated-fragment> <linear|srgb> < original mip bytes");
    const GLenum format = std::string(argv[3]) == "srgb" ? GL_SRGB8_ALPHA8 : GL_RGBA8;
    const auto open = reinterpret_cast<PFNEGLGETPLATFORMDISPLAYEXTPROC>(eglGetProcAddress("eglGetPlatformDisplayEXT"));
    Check(open != nullptr, "No surfaceless EGL");
    const auto display = open(EGL_PLATFORM_SURFACELESS_MESA, EGL_DEFAULT_DISPLAY, nullptr);
    Check(display != EGL_NO_DISPLAY && eglInitialize(display, nullptr, nullptr) && eglBindAPI(EGL_OPENGL_API), "No EGL GL display");
    const EGLint configuration[] = {EGL_RENDERABLE_TYPE, EGL_OPENGL_BIT, EGL_SURFACE_TYPE, EGL_PBUFFER_BIT, EGL_NONE};
    EGLConfig config{};
    EGLint count = 0;
    Check(eglChooseConfig(display, configuration, &config, 1, &count) && count == 1, "Missing EGL configuration");
    const EGLint attributes[] = {EGL_CONTEXT_MAJOR_VERSION, 4, EGL_CONTEXT_MINOR_VERSION, 1,
        EGL_CONTEXT_OPENGL_PROFILE_MASK, EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT, EGL_NONE};
    const auto context = eglCreateContext(display, config, EGL_NO_CONTEXT, attributes);
    Check(context != EGL_NO_CONTEXT && eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, context), "No OpenGL core context");

    GLuint textures[4];
    glGenTextures(4, textures);
    glActiveTexture(GL_TEXTURE0);
    glBindTexture(GL_TEXTURE_2D, textures[0]);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_REPEAT);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR_MIPMAP_LINEAR);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    std::uint32_t levels = 0;
    Read(std::cin, &levels, sizeof levels);
    for (std::uint32_t level = 0; level < levels; ++level)
    {
        std::uint32_t size[2];
        Read(std::cin, size, sizeof size);
        std::vector<std::uint8_t> rgba(static_cast<size_t>(size[0]) * size[1] * 4);
        Read(std::cin, rgba.data(), rgba.size());
        glTexImage2D(GL_TEXTURE_2D, level, format, size[0], size[1], 0, GL_RGBA, GL_UNSIGNED_BYTE, rgba.data());
    }
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, levels - 1);

    std::ifstream file(argv[1], std::ios::binary);
    Check(file.good(), "Missing ring atlas fixture");
    std::uint32_t dims[5];
    Read(file, dims, sizeof dims);
    Check(levels == dims[4] && levels <= 16, "Unexpected mip count");
    std::array<std::uint32_t, 4 + 16 * 4> uniforms{};
    uniforms[0] = dims[0]; uniforms[1] = dims[1]; uniforms[2] = dims[2]; uniforms[3] = dims[4];
    for (std::uint32_t i = 0; i < levels; ++i) Read(file, uniforms.data() + 4 + 4 * i, 3 * sizeof(std::uint32_t));

    std::vector<std::uint8_t> atlas(static_cast<size_t>(dims[0]) * dims[1] * 4);
    Read(file, atlas.data(), atlas.size());
    glActiveTexture(GL_TEXTURE1);
    glBindTexture(GL_TEXTURE_2D, textures[1]);
    glTexImage2D(GL_TEXTURE_2D, 0, format, dims[0], dims[1], 0, GL_RGBA, GL_UNSIGNED_BYTE, atlas.data());
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
    std::vector<std::uint16_t> pages(static_cast<size_t>(dims[2]) * dims[3]);
    Read(file, pages.data(), pages.size() * sizeof(std::uint16_t));
    glActiveTexture(GL_TEXTURE2);
    glBindTexture(GL_TEXTURE_2D, textures[2]);
    glTexImage2D(GL_TEXTURE_2D, 0, GL_R16UI, dims[2], dims[3], 0, GL_RED_INTEGER, GL_UNSIGNED_SHORT, pages.data());
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);

    glActiveTexture(GL_TEXTURE3);
    glBindTexture(GL_TEXTURE_2D, textures[3]);
    glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA32F, Width, Height, 0, GL_RGBA, GL_FLOAT, nullptr);
    GLuint framebuffer{}, vertexArray{}, block{};
    glGenFramebuffers(1, &framebuffer);
    glBindFramebuffer(GL_FRAMEBUFFER, framebuffer);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, textures[3], 0);
    Check(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE, "Incomplete test framebuffer");
    glViewport(0, 0, Width, Height);
    glGenVertexArrays(1, &vertexArray);
    glBindVertexArray(vertexArray);
    glGenBuffers(1, &block);
    glBindBuffer(GL_UNIFORM_BUFFER, block);
    glBufferData(GL_UNIFORM_BUFFER, sizeof uniforms, uniforms.data(), GL_STATIC_DRAW);
    glBindBufferBase(GL_UNIFORM_BUFFER, 0, block);

    const auto vertex = Shader(GL_VERTEX_SHADER, R"(#version 410
layout(location = 0) out vec2 uv;
uniform vec4 uvRect;
void main() {
    vec2 grid = gl_VertexID == 0 ? vec2(0, 0) : gl_VertexID == 1 ? vec2(2, 0) : vec2(0, 2);
    gl_Position = vec4(grid * 2.0 - 1.0, 0.0, 1.0);
    uv = uvRect.xy + grid * uvRect.zw;
})");
    const auto reference = Program(vertex, R"(#version 410
layout(location = 0) in vec2 uv;
layout(location = 0) out vec4 color;
uniform sampler2D original;
uniform bool hardwareMip;
void main() {
    float lod = textureQueryLod(original, uv).y;
    color = hardwareMip ? texture(original, uv) : textureLod(original, uv, lod);
})");
    std::ifstream programFile(argv[2]);
    Check(programFile.good(), "Missing cross-compiled atlas fragment shader");
    const std::string fragment{std::istreambuf_iterator<char>(programFile), std::istreambuf_iterator<char>()};
    const auto candidate = Program(vertex, fragment.c_str());
    glUseProgram(reference);
    glUniform1i(glGetUniformLocation(reference, "original"), 0);
    glUseProgram(candidate);
    glUniformBlockBinding(candidate, glGetUniformBlockIndex(candidate, "Parameters"), 0);
    glUniform1i(glGetUniformLocation(candidate, "SPIRV_Cross_Combinedtilesbilinear"), 1);
    glUniform1i(glGetUniformLocation(candidate, "SPIRV_Cross_CombinedpagesSPIRV_Cross_DummySampler"), 2);

    constexpr Color regions[] = {{-0.01f, -0.02f, 1.02f, 1.05f}, {-0.15f, 0.04f, 0.45f, 0.94f},
        {0.49f, 0.1f, 0.01f, 0.2f}, {0.98f, 0.98f, 0.04f, 0.04f}, {-0.01f, 0.17f, 0.02f, 0.06f},
        {0.08f, 0.27f, 0.003f, 0.007f}, {-0.2f, -0.125f, 3.5f, 2.6f}};
    Image rendered{}, original{};
    float maximum[2]{};
    double squared[2]{};
    long changed[2]{};
    for (const auto& region : regions)
    {
        Draw(candidate, region, rendered);
        for (int mode = 0; mode < 2; ++mode)
        {
            glUseProgram(reference);
            glUniform1i(glGetUniformLocation(reference, "hardwareMip"), mode);
            Draw(reference, region, original);
            for (size_t pixel = 0; pixel < original.size(); ++pixel)
            for (size_t channel = 0; channel < 4; ++channel)
            {
                const float error = std::abs(original[pixel][channel] - rendered[pixel][channel]);
                maximum[mode] = std::max(maximum[mode], error);
                squared[mode] += error * error;
                if (error > 1.0f / 255) ++changed[mode];
            }
        }
    }
    const auto channels = Width * Height * (sizeof regions / sizeof regions[0]) * 4;
    for (int mode = 0; mode < 2; ++mode)
        std::printf("%s %s: %zu channels, max=%.6f, RMS=%.6f, above 1/255=%ld\n", argv[3],
            mode == 0 ? "explicit reference LOD" : "hardware reference LOD", channels, maximum[mode],
            std::sqrt(squared[mode] / channels), changed[mode]);

    glDeleteBuffers(1, &block);
    glDeleteVertexArrays(1, &vertexArray);
    glDeleteFramebuffers(1, &framebuffer);
    glDeleteTextures(4, textures);
    glDeleteProgram(reference);
    glDeleteProgram(candidate);
    glDeleteShader(vertex);
    eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
    eglDestroyContext(display, context);
    eglTerminate(display);
}
