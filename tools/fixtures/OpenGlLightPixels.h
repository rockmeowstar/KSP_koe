// SPDX-License-Identifier: MIT
#pragma once

void VerifyPointLights(const std::string& shaderDirectory)
{
    constexpr GLsizei w = 64, h = 40, lightCount = 12;
    using Color = std::array<float, 4>;
    using Record = std::array<Color, 128>;
    using Image = std::array<Color, w * h>;
    // These ranges are the original InstancedLightBatch record layout.
    constexpr std::array<int, 7> sizes{3, 6, 4, 21, 6, 8, 22};
    constexpr std::array<int, 7> starts{0, 3, 9, 13, 34, 40, 48};
    constexpr Color identity[]{{1, 0, 0, 0}, {0, 1, 0, 0}, {0, 0, 1, 0}, {0, 0, 0, 1}};

    GLuint fbo{}, target{}, sources[5]{}, buffers[10]{}, vao{};
    glGenFramebuffers(1, &fbo);
    glGenTextures(1, &target);
    glBindTexture(GL_TEXTURE_2D, target);
    glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA32F, w, h, 0, GL_RGBA, GL_FLOAT, nullptr);
    glBindFramebuffer(GL_FRAMEBUFFER, fbo);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, target, 0);
    Require(glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE, "Incomplete light target");
    glViewport(0, 0, w, h);
    glDisable(GL_DEPTH_TEST);
    glEnable(GL_BLEND);
    glBlendFunc(GL_ONE, GL_ONE);
    glClearColor(0, 0, 0, 0);

    const Color colors[]{{0.5f, 0, 0, 1}, {0.65f, 0, 0, 1}, {0.25f, 0.35f, 0.45f, 1},
        {0.16f, 0.11f, 0.10f, 0.4f}, {0.5f, 0.5f, 1, 1}};
    glGenTextures(5, sources);
    for (int i = 0; i < 5; ++i)
    {
        glActiveTexture(GL_TEXTURE0 + i);
        glBindTexture(GL_TEXTURE_2D, sources[i]);
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA32F, 1, 1, 0, GL_RGBA, GL_FLOAT, colors[i].data());
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
    }

    constexpr float vertices[]{-0.85f, -0.80f, 0.4f, 0, 0, 1, 0.85f, -0.80f, 0.4f, 0, 0, 1,
        -0.85f, 0.80f, 0.4f, 0, 0, 1, 0.85f, 0.80f, 0.4f, 0, 0, 1};
    constexpr std::uint16_t indices[]{0, 1, 2, 2, 1, 3};
    glGenBuffers(10, buffers);
    glGenVertexArrays(1, &vao);
    glBindVertexArray(vao);
    glBindBuffer(GL_ARRAY_BUFFER, buffers[8]);
    glBufferData(GL_ARRAY_BUFFER, sizeof(vertices), vertices, GL_STATIC_DRAW);
    glVertexAttribPointer(0, 3, GL_FLOAT, GL_FALSE, 24, nullptr);
    glVertexAttribPointer(1, 3, GL_FLOAT, GL_FALSE, 24, reinterpret_cast<const void*>(12));
    glEnableVertexAttribArray(0);
    glEnableVertexAttribArray(1);
    glBindBuffer(GL_ELEMENT_ARRAY_BUFFER, buffers[9]);
    glBufferData(GL_ELEMENT_ARRAY_BUFFER, sizeof(indices), indices, GL_STATIC_DRAW);

    std::array<Record, 32> bank{};
    for (int i = 0; i < lightCount; ++i)
    {
        auto& record = bank[i];
        std::copy_n(identity, 4, record.begin() + 9);
        std::copy_n(identity, 4, record.begin() + 22);
        std::copy_n(identity, 4, record.begin() + 30);
        std::copy_n(identity, 4, record.begin() + 66);
        record[8][0] = 1.0f;
        record[38] = {i * 0.06f - 0.3f, 0, 2, 1};
        record[39] = {0.02f + i * 0.002f, 0.04f, 0.03f, 1};
        record[44] = {0, 0, 5, 1};
        record[45][2] = 1.0f;
        record[47][1] = 1.0f;
    }
    glBindBuffer(GL_UNIFORM_BUFFER, buffers[7]);
    glBufferData(GL_UNIFORM_BUFFER, sizeof(bank), bank.data(), GL_STATIC_DRAW);
    const auto textures = [](GLuint program) {
        glUseProgram(program);
        for (int i = 0; i < 5; ++i)
        {
            const auto digit = std::to_string(i);
            const auto name = "SPIRV_Cross_Combinedt" + digit + "s" + digit;
            glUniform1i(glGetUniformLocation(program, name.c_str()), i);
        }
    };

    for (const auto* name : {"light0", "light1"})
    {
        const auto prefix = shaderDirectory + "/" + name;
        const auto serial = Link((prefix + "-vs.source.glsl").c_str(), (prefix + "-ps.source.glsl").c_str());
        const auto batched = Link((prefix + "-vs.glsl").c_str(), (prefix + "-ps.glsl").c_str());
        textures(serial);
        for (unsigned i = 0; i < sizes.size(); ++i)
        {
            const auto block = std::string(i < 4 ? "vs_cb" : "ps_cb") + std::to_string(sizes[i]) + "_struct";
            const auto index = glGetUniformBlockIndex(serial, block.c_str());
            Require(index != GL_INVALID_INDEX, "Missing original point-light constants");
            glUniformBlockBinding(serial, index, i);
            glBindBufferBase(GL_UNIFORM_BUFFER, i, buffers[i]);
            glBufferData(GL_UNIFORM_BUFFER, sizes[i] * sizeof(Color), nullptr, GL_DYNAMIC_DRAW);
        }
        glClear(GL_COLOR_BUFFER_BIT);
        for (int source = 0; source < lightCount; ++source)
        {
            for (unsigned i = 0; i < sizes.size(); ++i)
            {
                glBindBuffer(GL_UNIFORM_BUFFER, buffers[i]);
                glBufferSubData(GL_UNIFORM_BUFFER, 0, sizes[i] * sizeof(Color), bank[source].data() + starts[i]);
            }
            glDrawElements(GL_TRIANGLES, 6, GL_UNSIGNED_SHORT, nullptr);
        }
        Image expected{}, actual{};
        glReadPixels(0, 0, w, h, GL_RGBA, GL_FLOAT, expected.data());
        textures(batched);
        const auto block = glGetUniformBlockIndex(batched, "cb4096_struct");
        Require(block != GL_INVALID_INDEX, "Missing instanced point-light bank");
        glUniformBlockBinding(batched, block, 7);
        glBindBufferBase(GL_UNIFORM_BUFFER, 7, buffers[7]);
        glClear(GL_COLOR_BUFFER_BIT);
        glDrawElementsInstanced(GL_TRIANGLES, 6, GL_UNSIGNED_SHORT, nullptr, lightCount);
        glReadPixels(0, 0, w, h, GL_RGBA, GL_FLOAT, actual.data());

        Require(glGetError() == GL_NO_ERROR, "OpenGL error while rendering point lights");
        unsigned illuminated = 0;
        for (std::size_t i = 0; i < expected.size(); ++i)
        {
            for (std::size_t channel = 0; channel < 4; ++channel)
                Require(std::isfinite(expected[i][channel]) && expected[i][channel] == actual[i][channel],
                    "Instanced point-light raster differs from the original serial draws");
            if (expected[i][0] > 0.0f) ++illuminated;
        }
        Require(illuminated > 1000, "Fixture must contain lit geometry");
        std::cout << name << ": " << lightCount << " draws -> 1, " << expected.size() << " equal RGBA pixels, "
                  << illuminated << " illuminated\n";
        glDeleteProgram(serial);
        glDeleteProgram(batched);
    }

    glDisable(GL_BLEND);
    glDeleteBuffers(10, buffers);
    glDeleteVertexArrays(1, &vao);
    glDeleteTextures(5, sources);
    glDeleteTextures(1, &target);
    glDeleteFramebuffers(1, &fbo);
}
