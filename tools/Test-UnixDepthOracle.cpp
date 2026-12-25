// SPDX-License-Identifier: MIT
#define GL_GLEXT_PROTOTYPES 1
#include <EGL/egl.h>
#include <GL/gl.h>
#include <GL/glext.h>
#include <array>
#include <cassert>
#include <cstdio>
#include <cstdint>

extern "C" void (*KoeTestDepthEvent())(int);
extern "C" int KoeTestPlan(int, int, int, GLuint);
extern "C" int KoeTestFetch(int, void*, unsigned);

int main()
{
    const auto display = eglGetDisplay(EGL_DEFAULT_DISPLAY);
    assert(display != EGL_NO_DISPLAY && eglInitialize(display, nullptr, nullptr));
    assert(eglBindAPI(EGL_OPENGL_API));
    const EGLint flags[]{EGL_RENDERABLE_TYPE, EGL_OPENGL_BIT, EGL_SURFACE_TYPE, EGL_PBUFFER_BIT, EGL_NONE};
    EGLConfig config{};
    EGLint n{};
    assert(eglChooseConfig(display, flags, &config, 1, &n) && n == 1);
    const EGLint options[]{EGL_CONTEXT_MAJOR_VERSION, 4, EGL_CONTEXT_MINOR_VERSION, 5, EGL_NONE};
    const auto ctx = eglCreateContext(display, config, EGL_NO_CONTEXT, options);
    assert(ctx && eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, ctx));
    GLuint depth{}, fb{};
    glCreateTextures(GL_TEXTURE_2D, 1, &depth);
    glTextureStorage2D(depth, 1, GL_DEPTH_COMPONENT24, 32, 16);
    glCreateFramebuffers(1, &fb);
    glNamedFramebufferTexture(fb, GL_DEPTH_ATTACHMENT, depth, 0);
    glBindFramebuffer(GL_FRAMEBUFFER, fb);
    glDrawBuffer(GL_NONE);
    glReadBuffer(GL_NONE);
    assert(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE);
    std::array<std::uint32_t, 512> pixels{};
    assert(KoeTestPlan(-1, 32, 16, depth) < 0 && KoeTestPlan(2, 0, 16, depth) < 0);
    for (int i = 0; i < 3; ++i)
    {
        glDisable(GL_SCISSOR_TEST);
        glClearDepth(0);
        glClear(GL_DEPTH_BUFFER_BIT);
        glEnable(GL_SCISSOR_TEST);
        glScissor(i, 1, 16, 15);
        glClearDepth(1);
        glClear(GL_DEPTH_BUFFER_BIT);
        assert(KoeTestPlan(i, 32, 16, i == 1 ? 0 : depth) == 0);
        assert(KoeTestFetch(i, pixels.data(), sizeof(pixels)) == 1);
        KoeTestDepthEvent()(i);
        assert(KoeTestFetch(i, pixels.data(), sizeof(pixels)-4) < 0);
        assert(KoeTestFetch(i, pixels.data(), sizeof(pixels)) == 2);
        for (int y=0; y<16; ++y)
            for (int x=0; x<32; ++x)
                assert(pixels[y*32+x] == (y && x >= i && x < i+16 ? UINT32_MAX : 0));
    }
    std::puts("PASS: 1536 depth values, texture and FBO routes");
    glDeleteFramebuffers(1,&fb);
    glDeleteTextures(1,&depth);
    eglMakeCurrent(display,EGL_NO_SURFACE,EGL_NO_SURFACE,EGL_NO_CONTEXT);
    eglDestroyContext(display,ctx);
    eglTerminate(display);
}
