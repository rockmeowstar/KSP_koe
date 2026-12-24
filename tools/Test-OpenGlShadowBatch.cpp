// SPDX-License-Identifier: MIT
#define GL_GLEXT_PROTOTYPES 1
#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <GL/gl.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstdlib>
#include <fstream>
#include <iostream>
#include <iterator>
#include <string>

extern "C"
{
struct Snapshot
{
    const void* vertices;
    std::size_t vertexBytes, stride, position, normal;
    const void* indices;
    std::size_t indexCount, indexStride;
    std::int64_t indexBias;
    const void* constants;
    std::size_t constantBytes;
};

struct Bank
{
    const void* vertices;
    std::size_t vertexBytes;
    const std::uint32_t* indices;
    std::size_t indexCount;
    const void* constants;
    std::size_t constantBytes, objects;
};

void* ShadowQueueCreate(std::size_t, std::size_t, std::size_t, std::size_t);
int ShadowQueuePush(void*, std::uint64_t, const Snapshot*);
int ShadowQueueView(const void*, Bank*);
void ShadowQueueFree(void*);
}

namespace
{
constexpr int width = 192, height = 144;
constexpr std::size_t objects = 24;
using Depth = std::array<std::uint32_t, width * height>;
using Transform = std::array<float, 16>;

void Require(bool value, const char* error)
{
    if (!value) { std::cerr << error << '\n'; std::exit(1); }
}

GLuint Compile(GLenum stage, const char* source)
{
    const auto shader = glCreateShader(stage);
    glShaderSource(shader, 1, &source, nullptr);
    glCompileShader(shader);
    GLint valid{};
    glGetShaderiv(shader, GL_COMPILE_STATUS, &valid);
    char log[2048]{};
    if (!valid) glGetShaderInfoLog(shader, sizeof(log), nullptr, log);
    Require(valid, log);
    return shader;
}

std::string ReadShader(const char* path)
{
    std::ifstream input(path);
    Require(input.good(), "Missing translated shader");
    return {std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};
}

GLuint Link(const char* vertexPath, const char* fragmentPath = nullptr)
{
    const auto source = ReadShader(vertexPath);
    const auto fragmentSource = fragmentPath ? ReadShader(fragmentPath) : "#version 410 core\nvoid main() {}\n";
    const auto vertex = Compile(GL_VERTEX_SHADER, source.c_str());
    const auto fragment = Compile(GL_FRAGMENT_SHADER, fragmentSource.c_str());
    const auto program = glCreateProgram();
    glAttachShader(program, vertex);
    glAttachShader(program, fragment);
    glLinkProgram(program);
    GLint valid{};
    glGetProgramiv(program, GL_LINK_STATUS, &valid);
    char log[2048]{};
    if (!valid) glGetProgramInfoLog(program, sizeof(log), nullptr, log);
    Require(valid, log);
    glDeleteShader(vertex);
    glDeleteShader(fragment);
    return program;
}

#include "fixtures/OpenGlLightPixels.h"

struct Vertex { float unused, position[3], normal[3]; };

void ConfigureVertexArrays(bool banked)
{
    glEnableVertexAttribArray(0);
    glEnableVertexAttribArray(1);
    glVertexAttribPointer(0, 3, GL_FLOAT, GL_FALSE, 28, reinterpret_cast<const void*>(banked ? 0 : 4));
    glVertexAttribPointer(1, 3, GL_FLOAT, GL_FALSE, 28, reinterpret_cast<const void*>(banked ? 12 : 16));
    if (banked)
    {
        glEnableVertexAttribArray(2);
        glVertexAttribIPointer(2, 1, GL_UNSIGNED_INT, 28, reinterpret_cast<const void*>(24));
    }
}

Depth ReadDepth()
{
    Depth depth{};
    glReadPixels(0, 0, width, height, GL_DEPTH_COMPONENT, GL_UNSIGNED_INT, depth.data());
    Require(glGetError() == GL_NO_ERROR, "OpenGL error while rendering depth");
    return depth;
}
}

int main(int argc, char** argv)
{
    Require(argc == 3 || argc == 4, "Expected direct and banked GLSL variants, optionally followed by a point-light shader directory");
    const auto getDisplay = reinterpret_cast<PFNEGLGETPLATFORMDISPLAYEXTPROC>(eglGetProcAddress("eglGetPlatformDisplayEXT"));
    Require(getDisplay != nullptr, "Missing EGL offscreen platform");
    const auto display = getDisplay(EGL_PLATFORM_SURFACELESS_MESA, EGL_DEFAULT_DISPLAY, nullptr);
    Require(display != EGL_NO_DISPLAY && eglInitialize(display, nullptr, nullptr) && eglBindAPI(EGL_OPENGL_API),
        "Unable to initialize EGL OpenGL");
    const EGLint configFlags[]{EGL_RENDERABLE_TYPE, EGL_OPENGL_BIT, EGL_SURFACE_TYPE, EGL_PBUFFER_BIT, EGL_NONE};
    EGLConfig config{};
    EGLint found{};
    Require(eglChooseConfig(display, configFlags, &config, 1, &found) && found, "Missing EGL config");
    const EGLint attributes[]{EGL_CONTEXT_MAJOR_VERSION, 4, EGL_CONTEXT_MINOR_VERSION, 1,
        EGL_CONTEXT_OPENGL_PROFILE_MASK, EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT, EGL_NONE};
    const auto context = eglCreateContext(display, config, EGL_NO_CONTEXT, attributes);
    Require(context != EGL_NO_CONTEXT && eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, context), "No GL context");
    std::cout << "OpenGL renderer: " << glGetString(GL_RENDERER) << '\n';

    if (argc == 4) VerifyPointLights(argv[3]);

    const auto direct = Link(argv[1]);
    const auto banked = Link(argv[2]);
    for (const auto program : {direct, banked})
    {
        const auto bank = glGetUniformBlockIndex(program, "ShadowTransforms");
        Require(bank != GL_INVALID_INDEX, "Missing matrix bank");
        glUniformBlockBinding(program, bank, 0);
    }
    GLuint fbo{}, depthBuffer{}, buffers[3]{}, vaos[2]{};
    glGenFramebuffers(1, &fbo);
    glGenRenderbuffers(1, &depthBuffer);
    glBindRenderbuffer(GL_RENDERBUFFER, depthBuffer);
    glRenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_COMPONENT24, width, height);
    glBindFramebuffer(GL_FRAMEBUFFER, fbo);
    glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, depthBuffer);
    glDrawBuffer(GL_NONE);
    glReadBuffer(GL_NONE);
    Require(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE, "Incomplete depth target");
    glViewport(0, 0, width, height);
    glEnable(GL_DEPTH_TEST);
    glGenBuffers(3, buffers);
    glGenVertexArrays(2, vaos);
    glBindVertexArray(vaos[0]);
    glBindBuffer(GL_ARRAY_BUFFER, buffers[0]);
    glBindBuffer(GL_ELEMENT_ARRAY_BUFFER, buffers[1]);
    glBindBuffer(GL_UNIFORM_BUFFER, buffers[2]);
    glBindBufferBase(GL_UNIFORM_BUFFER, 0, buffers[2]);

    static_assert(sizeof(Vertex) == 28);
    const Vertex source[]{{0, {-0.6f, -0.5f, 0.01f}, {0, 0, 1}}, {0, {0.55f, -0.5f, 0.03f}, {0, 1, 0}},
        {0, {0.05f, 0.6f, 0.07f}, {1, 0, 0}}};
    const std::uint16_t indices[]{0, 1, 2};
    glBufferData(GL_ARRAY_BUFFER, sizeof(source), source, GL_STATIC_DRAW);
    glBufferData(GL_ELEMENT_ARRAY_BUFFER, sizeof(indices), indices, GL_STATIC_DRAW);
    glBufferData(GL_UNIFORM_BUFFER, objects * sizeof(Transform), nullptr, GL_DYNAMIC_DRAW);
    ConfigureVertexArrays(false);
    glUseProgram(direct);
    glClear(GL_DEPTH_BUFFER_BIT);
    auto* queue = ShadowQueueCreate(sizeof(Transform), objects, objects * sizeof(source), objects * 12);
    Require(queue != nullptr, "Could not create original shadow queue");
    for (std::size_t i = 0; i < objects; ++i)
    {
        Transform matrix{0.32f, 0.02f, 0, 0, -0.03f, 0.39f, 0, 0, 0, 0, 1, 0,
            static_cast<float>(i % 6) * 0.26f - 0.70f, static_cast<float>(i / 6) * 0.36f - 0.57f,
            static_cast<float>(i % 5) * 0.1f - 0.25f, 1};
        const Snapshot snapshot{source, sizeof(source), sizeof(Vertex), offsetof(Vertex, position), offsetof(Vertex, normal),
            indices, 3, sizeof(std::uint16_t), 0, matrix.data(), sizeof(matrix)};
        Require(ShadowQueuePush(queue, 1, &snapshot) == 1, "Original packer rejected a fixture object");
        glBufferSubData(GL_UNIFORM_BUFFER, 0, sizeof(matrix), matrix.data());
        glDrawElements(GL_TRIANGLES, 3, GL_UNSIGNED_SHORT, nullptr);
    }
    const auto expected = ReadDepth();
    Bank packed{};
    Require(ShadowQueueView(queue, &packed) == 0 && packed.objects == objects && packed.indexCount == objects * 3,
        "Unexpected packet metadata");
    glBindVertexArray(vaos[1]);
    glBindBuffer(GL_ARRAY_BUFFER, buffers[0]);
    glBufferData(GL_ARRAY_BUFFER, packed.vertexBytes, packed.vertices, GL_STATIC_DRAW);
    glBindBuffer(GL_ELEMENT_ARRAY_BUFFER, buffers[1]);
    glBufferData(GL_ELEMENT_ARRAY_BUFFER, packed.indexCount * sizeof(std::uint32_t), packed.indices, GL_STATIC_DRAW);
    glBufferSubData(GL_UNIFORM_BUFFER, 0, packed.constantBytes, packed.constants);
    ShadowQueueFree(queue);
    ConfigureVertexArrays(true);
    glUseProgram(banked);
    glClear(GL_DEPTH_BUFFER_BIT);
    glDrawElements(GL_TRIANGLES, static_cast<GLsizei>(packed.indexCount), GL_UNSIGNED_INT, nullptr);
    const auto actual = ReadDepth();
    const auto written = std::count_if(expected.begin(), expected.end(), [](std::uint32_t value) { return value != 0xffffffffu; });
    Require(written > 3000 && actual == expected, "Banked depth does not exactly match the direct draws");
    std::cout << "Shadow depth: " << objects << " draws -> 1, " << actual.size() << " equal pixels, " << written << " covered\n";
    glDeleteProgram(direct);
    glDeleteProgram(banked);
    glDeleteBuffers(3, buffers);
    glDeleteVertexArrays(2, vaos);
    glDeleteRenderbuffers(1, &depthBuffer);
    glDeleteFramebuffers(1, &fbo);
    eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
    eglDestroyContext(display, context);
    eglTerminate(display);
}
