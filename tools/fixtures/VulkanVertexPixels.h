// SPDX-License-Identifier: MIT
#pragma once

VkShaderModule ReadVulkanShaderModule(VkDevice device, const char* path)
{
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    Require(input.good() && input.tellg() > 0 && input.tellg() % 4 == 0, "Invalid shader fixture");
    std::vector<std::uint32_t> code(static_cast<std::size_t>(input.tellg()) / 4);
    input.seekg(0);
    Require(static_cast<bool>(input.read(reinterpret_cast<char*>(code.data()), code.size() * 4)), "Shader read failed");
    VkShaderModuleCreateInfo info{};
    info.sType = VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO;
    info.pCode = code.data();
    info.codeSize = code.size() * 4;
    VkShaderModule result{};
    Check(vkCreateShaderModule(device, &info, nullptr, &result));
    return result;
}

void RenderVertexPixels(VkPhysicalDevice physical, VkDevice device, VkQueue queue, VkCommandBuffer command,
                        VkBuffer vertices, const char* vertexPath, const char* fragmentPath)
{
    constexpr std::uint32_t width = 16, height = 4;
    constexpr VkFormat format = VK_FORMAT_R8G8B8A8_UNORM;
    constexpr VkDeviceSize pixelBytes = width * height * 4;
    const auto memory = [=](VkMemoryRequirements required, VkMemoryPropertyFlags flags) {
        VkPhysicalDeviceMemoryProperties properties{};
        vkGetPhysicalDeviceMemoryProperties(physical, &properties);
        std::uint32_t type = 0;
        while (type < properties.memoryTypeCount && (!(required.memoryTypeBits & (1u << type)) ||
            (properties.memoryTypes[type].propertyFlags & flags) != flags)) ++type;
        Require(type < properties.memoryTypeCount, "Memory type unavailable");
        VkMemoryAllocateInfo info{};
        info.sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO;
        info.allocationSize = required.size;
        info.memoryTypeIndex = type;
        VkDeviceMemory result{};
        Check(vkAllocateMemory(device, &info, nullptr, &result));
        return result;
    };

    VkImageCreateInfo imageInfo{};
    imageInfo.sType = VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO;
    imageInfo.imageType = VK_IMAGE_TYPE_2D;
    imageInfo.format = format;
    imageInfo.extent = {width, height, 1};
    imageInfo.mipLevels = imageInfo.arrayLayers = 1;
    imageInfo.samples = VK_SAMPLE_COUNT_1_BIT;
    imageInfo.usage = VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT | VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
    VkImage image{};
    Check(vkCreateImage(device, &imageInfo, nullptr, &image));
    VkMemoryRequirements required{};
    vkGetImageMemoryRequirements(device, image, &required);
    auto imageMemory = memory(required, 0);
    Check(vkBindImageMemory(device, image, imageMemory, 0));
    VkImageViewCreateInfo viewInfo{};
    viewInfo.sType = VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO;
    viewInfo.image = image;
    viewInfo.viewType = VK_IMAGE_VIEW_TYPE_2D;
    viewInfo.format = format;
    viewInfo.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
    VkImageView view{};
    Check(vkCreateImageView(device, &viewInfo, nullptr, &view));

    VkBufferCreateInfo bufferInfo{};
    bufferInfo.sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO;
    bufferInfo.size = pixelBytes;
    bufferInfo.usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT;
    VkBuffer readback{};
    Check(vkCreateBuffer(device, &bufferInfo, nullptr, &readback));
    vkGetBufferMemoryRequirements(device, readback, &required);
    auto readbackMemory = memory(required, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT);
    Check(vkBindBufferMemory(device, readback, readbackMemory, 0));

    auto vertexShader = ReadVulkanShaderModule(device, vertexPath);
    auto fragmentShader = ReadVulkanShaderModule(device, fragmentPath);
    VkPipelineShaderStageCreateInfo stages[2]{};
    for (auto& stage : stages)
    {
        stage.sType = VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO;
        stage.pName = "main";
    }
    stages[0].stage = VK_SHADER_STAGE_VERTEX_BIT;
    stages[0].module = vertexShader;
    stages[1].stage = VK_SHADER_STAGE_FRAGMENT_BIT;
    stages[1].module = fragmentShader;
    VkPipelineVertexInputStateCreateInfo input{};
    input.sType = VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO;
    const VkVertexInputBindingDescription binding{0, 5 * sizeof(float), VK_VERTEX_INPUT_RATE_VERTEX};
    const VkVertexInputAttributeDescription fields[] = {
        {0, 0, VK_FORMAT_R32G32_SFLOAT, 0}, {1, 0, VK_FORMAT_R32G32B32_SFLOAT, 2 * sizeof(float)}
    };
    input.vertexBindingDescriptionCount = 1;
    input.pVertexBindingDescriptions = &binding;
    input.vertexAttributeDescriptionCount = 2;
    input.pVertexAttributeDescriptions = fields;
    VkPipelineInputAssemblyStateCreateInfo assembly{};
    assembly.sType = VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO;
    assembly.topology = VK_PRIMITIVE_TOPOLOGY_TRIANGLE_STRIP;
    VkPipelineViewportStateCreateInfo viewportState{};
    viewportState.sType = VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO;
    const VkViewport viewport{0, 0, width, height, 0, 1};
    const VkRect2D scissor{{0, 0}, {width, height}};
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
    attachment.colorWriteMask = 15;
    VkPipelineColorBlendStateCreateInfo blend{};
    blend.sType = VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO;
    blend.attachmentCount = 1;
    blend.pAttachments = &attachment;
    VkPipelineLayoutCreateInfo layoutInfo{};
    layoutInfo.sType = VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO;
    const VkPushConstantRange tintRange{VK_SHADER_STAGE_VERTEX_BIT, 0, 4 * sizeof(float)};
    layoutInfo.pushConstantRangeCount = 1;
    layoutInfo.pPushConstantRanges = &tintRange;
    VkPipelineLayout layout{};
    Check(vkCreatePipelineLayout(device, &layoutInfo, nullptr, &layout));
    VkPipelineRenderingCreateInfo dynamic{};
    dynamic.sType = VK_STRUCTURE_TYPE_PIPELINE_RENDERING_CREATE_INFO;
    dynamic.colorAttachmentCount = 1;
    dynamic.pColorAttachmentFormats = &format;
    VkGraphicsPipelineCreateInfo graphics{};
    graphics.sType = VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO;
    graphics.pNext = &dynamic;
    graphics.stageCount = 2;
    graphics.pStages = stages;
    graphics.pVertexInputState = &input;
    graphics.pInputAssemblyState = &assembly;
    graphics.pViewportState = &viewportState;
    graphics.pRasterizationState = &rasterization;
    graphics.pMultisampleState = &multisampling;
    graphics.pColorBlendState = &blend;
    graphics.layout = layout;
    VkPipeline pipeline{};
    Check(vkCreateGraphicsPipelines(device, VK_NULL_HANDLE, 1, &graphics, nullptr, &pipeline));

    VkCommandBufferBeginInfo begin{};
    begin.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO;
    Check(vkBeginCommandBuffer(command, &begin));
    VkImageMemoryBarrier transition{};
    transition.sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER;
    transition.image = image;
    transition.subresourceRange = viewInfo.subresourceRange;
    transition.srcQueueFamilyIndex = transition.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
    transition.oldLayout = VK_IMAGE_LAYOUT_UNDEFINED;
    transition.newLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
    transition.dstAccessMask = VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT;
    vkCmdPipelineBarrier(command, VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
        0, 0, nullptr, 0, nullptr, 1, &transition);
    VkRenderingAttachmentInfo color{};
    color.sType = VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO;
    color.imageView = view;
    color.imageLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
    color.loadOp = VK_ATTACHMENT_LOAD_OP_CLEAR;
    color.storeOp = VK_ATTACHMENT_STORE_OP_STORE;
    VkRenderingInfo rendering{};
    rendering.sType = VK_STRUCTURE_TYPE_RENDERING_INFO;
    rendering.renderArea = scissor;
    rendering.layerCount = 1;
    rendering.colorAttachmentCount = 1;
    rendering.pColorAttachments = &color;
    vkCmdBeginRendering(command, &rendering);
    vkCmdBindPipeline(command, VK_PIPELINE_BIND_POINT_GRAPHICS, pipeline);
    // Optional recording benchmark. Restore the entire vector before the
    // first draw so the same RGBA oracle checks all benchmark workloads.
    if (const auto* workload = std::getenv("KOE_TEST_PUSH_WORKLOAD"))
    {
        const bool changing = std::strcmp(workload, "changing") == 0;
        const bool alternating = std::strcmp(workload, "alternating") == 0;
        Require(changing || alternating || std::strcmp(workload, "same") == 0, "Unknown push workload");
        constexpr unsigned iterations = 200000;
        const auto residentKiB = []() -> long {
            std::ifstream status("/proc/self/status");
            std::string label;
            while (std::getline(status, label))
                if (label.find("VmRSS:") == 0) return std::stol(label.substr(6));
            return -1;
        };
        const auto before = residentKiB();
        const auto start = std::chrono::steady_clock::now();
        for (unsigned i = 0; i < iterations; ++i)
        {
            const unsigned value = changing ? i : 1u;
            const unsigned word = alternating ? i % 2 : 0;
            vkCmdPushConstants(command, layout, VK_SHADER_STAGE_VERTEX_BIT, 4 * word, 4, &value);
        }
        const auto duration = std::chrono::steady_clock::now() - start;
        const auto after = residentKiB();
        std::printf("PushBench %s %.3f ms %ld KiB\n", workload, std::chrono::duration<double, std::milli>(duration).count(),
                    before < 0 || after < 0 ? -1 : after - before);
    }
    for (VkDeviceSize offset : {VkDeviceSize{0}, VkDeviceSize{4 * 5 * sizeof(float)}})
    {
        const float tint[]{1.0f, offset == 0 ? 1.0f : 0.5f, 1.0f, 1.0f};
        const float reset[]{1.0f, 0.25f, 1.0f, 1.0f};
        // Start with two disjoint writes, replace an overlapping subrange and
        // then re-submit the composed vector. The tint must reach both draws.
        vkCmdPushConstants(command, layout, VK_SHADER_STAGE_VERTEX_BIT, 0, 8, reset);
        vkCmdPushConstants(command, layout, VK_SHADER_STAGE_VERTEX_BIT, 8, 8, reset + 2);
        vkCmdPushConstants(command, layout, VK_SHADER_STAGE_VERTEX_BIT, 4, 8, tint + 1);
        vkCmdPushConstants(command, layout, VK_SHADER_STAGE_VERTEX_BIT, 0, sizeof(tint), tint);
        vkCmdPushConstants(command, layout, VK_SHADER_STAGE_VERTEX_BIT, 0, sizeof(tint), tint);
        vkCmdPushConstants(command, layout, VK_SHADER_STAGE_VERTEX_BIT, 12, 4, tint + 3);
        vkCmdBindVertexBuffers(command, 0, 1, &vertices, &offset);
        vkCmdBindVertexBuffers(command, 0, 1, &vertices, &offset);
        vkCmdDraw(command, 4, 1, 0, 0);
    }
    vkCmdEndRendering(command);
    transition.oldLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
    transition.newLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;
    transition.srcAccessMask = VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT;
    transition.dstAccessMask = VK_ACCESS_TRANSFER_READ_BIT;
    vkCmdPipelineBarrier(command, VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT,
        0, 0, nullptr, 0, nullptr, 1, &transition);
    VkBufferImageCopy copy{};
    copy.imageSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1};
    copy.imageExtent = imageInfo.extent;
    vkCmdCopyImageToBuffer(command, image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, readback, 1, &copy);
    VkBufferMemoryBarrier hostBarrier{};
    hostBarrier.sType = VK_STRUCTURE_TYPE_BUFFER_MEMORY_BARRIER;
    hostBarrier.srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT;
    hostBarrier.dstAccessMask = VK_ACCESS_HOST_READ_BIT;
    hostBarrier.srcQueueFamilyIndex = hostBarrier.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
    hostBarrier.buffer = readback;
    hostBarrier.size = pixelBytes;
    vkCmdPipelineBarrier(command, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_HOST_BIT,
        0, 0, nullptr, 1, &hostBarrier, 0, nullptr);
    Check(vkEndCommandBuffer(command));
    VkSubmitInfo submit{};
    submit.sType = VK_STRUCTURE_TYPE_SUBMIT_INFO;
    submit.commandBufferCount = 1;
    submit.pCommandBuffers = &command;
    Check(vkQueueSubmit(queue, 1, &submit, VK_NULL_HANDLE));
    Check(vkQueueWaitIdle(queue));
    void* mapped{};
    Check(vkMapMemory(device, readbackMemory, 0, pixelBytes, 0, &mapped));
    const auto* pixels = static_cast<const std::uint8_t*>(mapped);
    for (std::uint32_t i = 0; i < width * height; ++i)
    {
        const bool left = i % width < width / 2;
        const auto* pixel = pixels + i * 4;
        Require(pixel[0] == (left ? 255 : 0) && pixel[1] == (left ? 0 : 128) &&
            pixel[2] == 0 && pixel[3] == 255, "Rendered vertex state did not match the reference pixels");
    }
    std::printf("PASS: %u rendered RGBA pixels match the two vertex offsets and push-constant values\n", width * height);
    vkUnmapMemory(device, readbackMemory);
    vkDestroyPipeline(device, pipeline, nullptr);
    vkDestroyPipelineLayout(device, layout, nullptr);
    vkDestroyShaderModule(device, vertexShader, nullptr);
    vkDestroyShaderModule(device, fragmentShader, nullptr);
    vkDestroyImageView(device, view, nullptr);
    vkDestroyImage(device, image, nullptr);
    vkFreeMemory(device, imageMemory, nullptr);
    vkDestroyBuffer(device, readback, nullptr);
    vkFreeMemory(device, readbackMemory, nullptr);
}
