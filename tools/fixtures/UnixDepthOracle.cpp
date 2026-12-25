// SPDX-License-Identifier: MIT
// OpenGL 4.5 test fixture. Unity invokes the callback on the render thread.
#define GL_GLEXT_PROTOTYPES 1
#include <GL/gl.h>
#include <GL/glext.h>
#include <atomic>
#include <cstdint>
#include <cstring>
#include <initializer_list>
#include <memory>
#include <new>

namespace {
struct Readback {
    int width{}, height{};
    GLuint texture{};
    std::unique_ptr<std::uint32_t[]> pixels;
    std::atomic<int> status{};
};
Readback images[3];

void Capture(int index)
{
    if (index < 0 || index > 2) return;
    auto& shot = images[index];
    if (shot.status.load() != 1) return;
    if (!glGetString(GL_VERSION)) { shot.status.store(-1); return; }
    GLint major{}, minor{};
    glGetIntegerv(GL_MAJOR_VERSION, &major);
    glGetIntegerv(GL_MINOR_VERSION, &minor);
    if (major * 10 + minor < 45) { shot.status.store(-2); return; }
    for (auto param : {GL_PIXEL_PACK_BUFFER_BINDING, GL_PACK_ROW_LENGTH, GL_PACK_SKIP_PIXELS,
                       GL_PACK_SKIP_ROWS, GL_PACK_SWAP_BYTES})
    {
        GLint item{};
        glGetIntegerv(param, &item);
        if (item) { shot.status.store(-3); return; }
    }

    auto texture = shot.texture;
    if (!texture || !glIsTexture(texture))
    {
        GLint framebuffer{}, type{}, object{};
        glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &framebuffer);
        if (!framebuffer) { shot.status.store(-4); return; }
        glGetFramebufferAttachmentParameteriv(GL_DRAW_FRAMEBUFFER, GL_DEPTH_ATTACHMENT,
            GL_FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE, &type);
        if (type != GL_TEXTURE) { shot.status.store(-5); return; }
        glGetFramebufferAttachmentParameteriv(GL_DRAW_FRAMEBUFFER, GL_DEPTH_ATTACHMENT,
            GL_FRAMEBUFFER_ATTACHMENT_OBJECT_NAME, &object);
        texture = static_cast<GLuint>(object);
    }
    GLint width{}, height{}, bits{};
    glGetTextureLevelParameteriv(texture,0,GL_TEXTURE_WIDTH,&width);
    glGetTextureLevelParameteriv(texture,0,GL_TEXTURE_HEIGHT,&height);
    glGetTextureLevelParameteriv(texture,0,GL_TEXTURE_DEPTH_SIZE,&bits);
    if (width != shot.width || height != shot.height || !bits) { shot.status.store(-6); return; }
    glGetTextureImage(texture, 0, GL_DEPTH_COMPONENT, GL_UNSIGNED_INT, width * height * 4, shot.pixels.get());
    shot.status.store(glGetError() == GL_NO_ERROR ? 2 : -7);
}
}

extern "C" void (*KoeTestDepthEvent())(int) { return Capture; }

extern "C" int KoeTestPlan(int index, int width, int height, GLuint texture)
{
    if (index < 0 || index > 2 || width <= 0 || height <= 0 || width > 4096 || height > 4096 || width % 2) return -8;
    auto& shot = images[index];
    if (shot.status.load() != 0) return -9;
    shot.pixels.reset(new (std::nothrow) std::uint32_t[width * height]());
    if (!shot.pixels) return -10;
    shot.width = width;
    shot.height = height;
    shot.texture = texture;
    shot.status.store(1);
    return 0;
}

extern "C" int KoeTestFetch(int index, void* data, unsigned size)
{
    if (index < 0 || index > 2 || !data) return -8;
    auto& shot = images[index];
    const int status = shot.status.load();
    if (status != 2) return status;
    if (size != unsigned(shot.width * shot.height * 4)) return -11;
    std::memcpy(data, shot.pixels.get(), size);
    shot.pixels.reset();
    shot.status.store(0);
    return 2;
}
