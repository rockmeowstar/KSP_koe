// SPDX-License-Identifier: MIT
#pragma once

void VerifyVulkanDrawBatchPipelines(VkDevice device, const std::string& directory, std::uint32_t uniformLimit)
{
    Require(uniformLimit >= 16u * 1024u, "Vulkan fixture cannot test the compact uniform banks");
    const auto layout = [=](const std::vector<VkDescriptorSetLayoutBinding>& bindings) {
        VkDescriptorSetLayoutCreateInfo info{};
        info.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO;
        info.bindingCount = static_cast<std::uint32_t>(bindings.size());
        info.pBindings = bindings.data();
        VkDescriptorSetLayout result{};
        Check(vkCreateDescriptorSetLayout(device, &info, nullptr, &result));
        return result;
    };
    const auto fragmentBindings = [](std::uint32_t uniformCount, VkShaderStageFlags uniformStages) {
        std::vector<VkDescriptorSetLayoutBinding> result;
        for (std::uint32_t slot = 0; slot < uniformCount; ++slot)
            result.push_back({slot, VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1, uniformStages, nullptr});
        for (std::uint32_t slot = 0; slot < 5; ++slot)
        {
            result.push_back({uniformCount + slot, VK_DESCRIPTOR_TYPE_SAMPLER, 1, VK_SHADER_STAGE_FRAGMENT_BIT, nullptr});
            result.push_back({uniformCount + 5 + slot, VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, 1, VK_SHADER_STAGE_FRAGMENT_BIT, nullptr});
        }
        return result;
    };
    const auto batch = layout(fragmentBindings(1, VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT));
    std::vector<VkDescriptorSetLayoutBinding> vertexBindings;
    for (std::uint32_t i = 0; i < 4; ++i)
        vertexBindings.push_back({i, VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1, VK_SHADER_STAGE_VERTEX_BIT, nullptr});
    const VkDescriptorSetLayout serial[]{layout(vertexBindings), layout(fragmentBindings(3, VK_SHADER_STAGE_FRAGMENT_BIT))};

    VkPipelineVertexInputStateCreateInfo input{};
    input.sType = VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO;
    VkVertexInputBindingDescription binding{0, 6 * sizeof(float), VK_VERTEX_INPUT_RATE_VERTEX};
    const VkVertexInputAttributeDescription attributes[]{
        {0, 0, VK_FORMAT_R32G32B32_SFLOAT, 0}, {1, 0, VK_FORMAT_R32G32B32_SFLOAT, 3 * sizeof(float)},
        {3, 0, VK_FORMAT_R32_UINT, 6 * sizeof(float)}
    };
    input.vertexBindingDescriptionCount = 1;
    input.pVertexBindingDescriptions = &binding;
    input.vertexAttributeDescriptionCount = 2;
    input.pVertexAttributeDescriptions = attributes;
    VkPipelineInputAssemblyStateCreateInfo assembly{};
    assembly.sType = VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO;
    assembly.topology = VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST;
    const VkViewport viewport{0, 0, 64, 40, 0, 1};
    const VkRect2D scissor{{0, 0}, {64, 40}};
    VkPipelineViewportStateCreateInfo viewportState{};
    viewportState.sType = VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO;
    viewportState.viewportCount = viewportState.scissorCount = 1;
    viewportState.pViewports = &viewport;
    viewportState.pScissors = &scissor;
    VkPipelineRasterizationStateCreateInfo rasterization{};
    rasterization.sType = VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO;
    rasterization.lineWidth = 1;
    VkPipelineMultisampleStateCreateInfo multisampling{};
    multisampling.sType = VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO;
    multisampling.rasterizationSamples = VK_SAMPLE_COUNT_1_BIT;
    VkPipelineColorBlendAttachmentState attachment{};
    attachment.blendEnable = VK_TRUE;
    attachment.srcColorBlendFactor = attachment.dstColorBlendFactor = VK_BLEND_FACTOR_ONE;
    attachment.srcAlphaBlendFactor = attachment.dstAlphaBlendFactor = VK_BLEND_FACTOR_ONE;
    attachment.colorWriteMask = 15;
    VkPipelineColorBlendStateCreateInfo blend{};
    blend.sType = VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO;
    blend.attachmentCount = 1;
    blend.pAttachments = &attachment;
    const VkFormat format = VK_FORMAT_R32G32B32A32_SFLOAT;
    VkPipelineRenderingCreateInfo dynamic{};
    dynamic.sType = VK_STRUCTURE_TYPE_PIPELINE_RENDERING_CREATE_INFO;
    dynamic.colorAttachmentCount = 1;
    dynamic.pColorAttachmentFormats = &format;
    VkPipelineDepthStencilStateCreateInfo depth{};
    depth.sType = VK_STRUCTURE_TYPE_PIPELINE_DEPTH_STENCIL_STATE_CREATE_INFO;
    depth.depthTestEnable = depth.depthWriteEnable = VK_TRUE;
    depth.depthCompareOp = VK_COMPARE_OP_LESS_OR_EQUAL;

    const auto compile = [&](const std::string& vertexPath, const std::string& fragmentPath,
                             const VkDescriptorSetLayout* sets, std::uint32_t count) {
        const bool shadow = fragmentPath.empty();
        const auto vertex = ReadVulkanShaderModule(device, vertexPath.c_str());
        const auto fragment = shadow ? VK_NULL_HANDLE : ReadVulkanShaderModule(device, fragmentPath.c_str());
        VkPipelineShaderStageCreateInfo stages[2]{};
        for (auto& stage : stages) { stage.sType = VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO; stage.pName = "main"; }
        stages[0].stage = VK_SHADER_STAGE_VERTEX_BIT;
        stages[0].module = vertex;
        stages[1].stage = VK_SHADER_STAGE_FRAGMENT_BIT;
        stages[1].module = fragment;

        VkPipelineLayoutCreateInfo layoutInfo{};
        layoutInfo.sType = VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO;
        layoutInfo.setLayoutCount = count;
        layoutInfo.pSetLayouts = sets;
        VkPipelineLayout pipelineLayout{};
        Check(vkCreatePipelineLayout(device, &layoutInfo, nullptr, &pipelineLayout));
        VkGraphicsPipelineCreateInfo graphics{};
        graphics.sType = VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO;
        graphics.pNext = &dynamic;
        graphics.stageCount = shadow ? 1 : 2;
        graphics.pStages = stages;
        graphics.pVertexInputState = &input;
        graphics.pInputAssemblyState = &assembly;
        graphics.pViewportState = &viewportState;
        graphics.pRasterizationState = &rasterization;
        graphics.pMultisampleState = &multisampling;
        graphics.pColorBlendState = shadow ? nullptr : &blend;
        graphics.pDepthStencilState = shadow ? &depth : nullptr;
        graphics.layout = pipelineLayout;
        VkPipeline pipeline{};
        Check(vkCreateGraphicsPipelines(device, VK_NULL_HANDLE, 1, &graphics, nullptr, &pipeline));
        vkDestroyPipeline(device, pipeline, nullptr);
        vkDestroyPipelineLayout(device, pipelineLayout, nullptr);
        vkDestroyShaderModule(device, vertex, nullptr);
        if (fragment) vkDestroyShaderModule(device, fragment, nullptr);
    };

    for (const char* name : {"light0", "light1"})
    {
        for (const std::string variant : {".source", ".small", ""})
        {
            const auto uniformBytes = variant == ".small" ? 16u * 1024u : variant.empty() ? 64u * 1024u : 0u;
            if (uniformLimit < uniformBytes) continue;
            const auto source = directory + '/' + name;
            compile(source + "-vs" + variant + ".spv", source + "-ps" + variant + ".spv",
                uniformBytes ? &batch : serial, uniformBytes ? 1 : 2);
            std::printf("Vulkan native graphics pipeline %s%s: PASS\n", name, variant.c_str());
        }
    }

    binding.stride += sizeof(std::uint32_t);
    input.vertexAttributeDescriptionCount = 3;
    dynamic.colorAttachmentCount = 0;
    dynamic.pColorAttachmentFormats = nullptr;
    dynamic.depthAttachmentFormat = VK_FORMAT_D32_SFLOAT;
    constexpr auto bytesPerObject = 7u * 16u;
    for (const auto small : {false, true})
    {
        const auto count = small ? 146u : 585u;
        if (uniformLimit < count * bytesPerObject) continue;
        const std::string name = small ? "banked-vs.small" : "banked-vs";
        compile(directory + '/' + name + ".spv", {}, serial, 1);
        std::printf("Vulkan native depth pipeline %s (%u objects per bank): PASS\n", name.c_str(), count);
    }
    for (auto entry : serial) vkDestroyDescriptorSetLayout(device, entry, nullptr);
    vkDestroyDescriptorSetLayout(device, batch, nullptr);
}
