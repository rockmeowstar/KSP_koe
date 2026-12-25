// SPDX-License-Identifier: MIT
#include <vulkan/vulkan.h>
#include <dlfcn.h>
#include <array>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <string>
#include <vector>

namespace
{
void Check(VkResult result)
{
    if (result == VK_SUCCESS) return;
    std::fprintf(stderr, "Vulkan result %d\n", result);
    std::exit(1);
}

void Require(bool condition, const char* message)
{
    if (condition) return;
    std::fprintf(stderr, "%s\n", message);
    std::exit(2);
}

long ResidentKiB()
{
    std::ifstream status("/proc/self/status");
    std::string label;
    while (std::getline(status, label))
        if (label.find("VmRSS:") == 0) return std::stol(label.substr(6));
    return -1;
}

#include "fixtures/VulkanVertexPixels.h"
#include "fixtures/VulkanDrawBatchPipelines.h"
}

int main(int argc, char** argv)
{
    const bool layer = argc >= 2 && std::strcmp(argv[1], "-") != 0;
    const bool audit = argc >= 3 && std::strcmp(argv[2], "audit") == 0;
    const bool mixed = argc >= 3 && std::strcmp(argv[2], "mixed") == 0;
    const bool unique = argc >= 3 && std::strcmp(argv[2], "unique") == 0;
    const char* name = "VK_LAYER_KOE_vertex_bindings";
    VkApplicationInfo app{};
    app.sType = VK_STRUCTURE_TYPE_APPLICATION_INFO;
    app.pApplicationName = "KOE offline vertex binding check";
    app.apiVersion = VK_API_VERSION_1_3;
    VkInstanceCreateInfo instanceInfo{};
    instanceInfo.sType = VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO;
    instanceInfo.pApplicationInfo = &app;
    if (layer)
    {
        instanceInfo.enabledLayerCount = 1;
        instanceInfo.ppEnabledLayerNames = &name;
    }
    VkInstance instance{};
    Check(vkCreateInstance(&instanceInfo, nullptr, &instance));
    std::uint32_t count = 1;
    VkPhysicalDevice physical{};
    const auto devices = vkEnumeratePhysicalDevices(instance, &count, &physical);
    Require(count == 1 && (devices == VK_SUCCESS || devices == VK_INCOMPLETE), "No Vulkan device");
    VkPhysicalDeviceProperties properties{};
    vkGetPhysicalDeviceProperties(physical, &properties);
    std::printf("Device: %s\n", properties.deviceName);

    std::array<VkQueueFamilyProperties, 64> families{};
    count = static_cast<std::uint32_t>(families.size());
    vkGetPhysicalDeviceQueueFamilyProperties(physical, &count, families.data());
    std::uint32_t queueFamily = 0;
    while (queueFamily < count && !(families[queueFamily].queueFlags & VK_QUEUE_GRAPHICS_BIT)) ++queueFamily;
    Require(queueFamily < count, "No graphics queue");
    float priority = 1;
    VkDeviceQueueCreateInfo queueInfo{};
    queueInfo.sType = VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO;
    queueInfo.queueFamilyIndex = queueFamily;
    queueInfo.queueCount = 1;
    queueInfo.pQueuePriorities = &priority;
    VkDeviceCreateInfo deviceInfo{};
    deviceInfo.sType = VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO;
    deviceInfo.queueCreateInfoCount = 1;
    deviceInfo.pQueueCreateInfos = &queueInfo;
    const char* vertexFixture = std::getenv("KOE_VERTEX_SPV");
    const char* fragmentFixture = std::getenv("KOE_FRAGMENT_SPV");
    const bool verifyPixels = vertexFixture && fragmentFixture;
    const char* batchFixture = std::getenv("KOE_DRAW_BATCH_SPV_DIRECTORY");
    VkPhysicalDeviceVulkan13Features features{};
    features.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_FEATURES;
    features.dynamicRendering = (verifyPixels || batchFixture) ? VK_TRUE : VK_FALSE;
    VkPhysicalDeviceVulkan11Features shaderFeatures{};
    shaderFeatures.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_1_FEATURES;
    shaderFeatures.shaderDrawParameters = VK_TRUE;
    if (batchFixture) features.pNext = &shaderFeatures;
    deviceInfo.pNext = &features;
    VkDevice device{};
    Check(vkCreateDevice(physical, &deviceInfo, nullptr, &device));
    void* module = nullptr;
    using Read = void (*)(std::uint64_t*);
    Read read = nullptr;
    if (layer)
    {
        module = dlopen(argv[1], RTLD_NOW | RTLD_NOLOAD);
        Require(module != nullptr, "Vulkan did not load the requested layer library");
        using Query = int (*)();
        using Toggle = int (*)(int);
        auto ready = reinterpret_cast<Query>(dlsym(module, "KoeVertexBindingDevices"));
        auto enable = reinterpret_cast<Toggle>(dlsym(module, "KoeEnableVertexBindings"));
        read = reinterpret_cast<Read>(dlsym(module, "KoeReadVertexBindings"));
        Require(ready && enable && read && ready() == 1, "Managed attachment contract unavailable");
        Require(enable(!audit) == 0, "Could not set optimization mode");
    }

    VkBufferCreateInfo vertexInfo{};
    vertexInfo.sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO;
    vertexInfo.size = 256;
    vertexInfo.usage = VK_BUFFER_USAGE_VERTEX_BUFFER_BIT;
    vertexInfo.sharingMode = VK_SHARING_MODE_EXCLUSIVE;
    VkBuffer vertex{};
    Check(vkCreateBuffer(device, &vertexInfo, nullptr, &vertex));
    VkMemoryRequirements required{};
    vkGetBufferMemoryRequirements(device, vertex, &required);
    VkPhysicalDeviceMemoryProperties memoryProperties{};
    vkGetPhysicalDeviceMemoryProperties(physical, &memoryProperties);
    const auto host = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
    std::uint32_t type = 0;
    while (type < memoryProperties.memoryTypeCount && (!(required.memoryTypeBits & (1u << type)) ||
        (verifyPixels && (memoryProperties.memoryTypes[type].propertyFlags & host) != host))) ++type;
    Require(type < memoryProperties.memoryTypeCount, "No vertex-buffer memory type");
    VkMemoryAllocateInfo memoryInfo{};
    memoryInfo.sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO;
    memoryInfo.allocationSize = required.size;
    memoryInfo.memoryTypeIndex = type;
    VkDeviceMemory memory{};
    Check(vkAllocateMemory(device, &memoryInfo, nullptr, &memory));
    Check(vkBindBufferMemory(device, vertex, memory, 0));
    if (verifyPixels)
    {
        constexpr float vertices[] = {
            -1, -1, 1, 0, 0,  0, -1, 1, 0, 0,  -1, 1, 1, 0, 0,  0, 1, 1, 0, 0,
             0, -1, 0, 1, 0,  1, -1, 0, 1, 0,   0, 1, 0, 1, 0,  1, 1, 0, 1, 0,
        };
        void* data{};
        Check(vkMapMemory(device, memory, 0, sizeof(vertices), 0, &data));
        std::memcpy(data, vertices, sizeof(vertices));
        vkUnmapMemory(device, memory);
    }

    VkCommandPoolCreateInfo poolInfo{};
    poolInfo.sType = VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO;
    poolInfo.queueFamilyIndex = queueFamily;
    poolInfo.flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT;
    VkCommandPool pool{};
    Check(vkCreateCommandPool(device, &poolInfo, nullptr, &pool));
    VkCommandBufferAllocateInfo allocation{};
    allocation.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO;
    allocation.commandPool = pool;
    allocation.commandBufferCount = 1;
    allocation.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
    VkCommandBuffer primary{}, secondary{};
    if (std::getenv("KOE_TEST_RECORDINGS"))
    {
        std::vector<VkCommandBuffer> recordings(4096);
        allocation.commandBufferCount = static_cast<std::uint32_t>(recordings.size());
        auto before = ResidentKiB();
        Check(vkAllocateCommandBuffers(device, &allocation, recordings.data()));
        auto after = ResidentKiB();
        std::printf("RecordingBench %u %ld KiB\n", allocation.commandBufferCount,
                    before < 0 || after < 0 ? -1 : after - before);
        vkFreeCommandBuffers(device, pool, allocation.commandBufferCount, recordings.data());
        allocation.commandBufferCount = 1;
    }
    Check(vkAllocateCommandBuffers(device, &allocation, &primary));
    allocation.level = VK_COMMAND_BUFFER_LEVEL_SECONDARY;
    Check(vkAllocateCommandBuffers(device, &allocation, &secondary));
    VkCommandBufferInheritanceInfo inheritance{};
    inheritance.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_INHERITANCE_INFO;
    VkCommandBufferBeginInfo begin{};
    begin.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO;
    begin.pInheritanceInfo = &inheritance;
    Check(vkBeginCommandBuffer(secondary, &begin));
    Check(vkEndCommandBuffer(secondary));
    begin.pInheritanceInfo = nullptr;
    Check(vkBeginCommandBuffer(primary, &begin));

    auto bind = reinterpret_cast<PFN_vkCmdBindVertexBuffers>(vkGetDeviceProcAddr(device, "vkCmdBindVertexBuffers"));
    auto bind2 = reinterpret_cast<PFN_vkCmdBindVertexBuffers2>(vkGetDeviceProcAddr(device, "vkCmdBindVertexBuffers2"));
    const VkDeviceSize offset = 0, other = 16, size = 48;
    bind(primary, 0, 1, &vertex, &offset); // original
    bind(primary, 0, 1, &vertex, &offset); // duplicate
    bind(primary, 0, 1, &vertex, &other);  // changed offset
    bind(primary, 0, 1, &vertex, &offset);
    if (bind2)
    {
        bind2(primary, 0, 1, &vertex, &offset, &size, nullptr);
        bind(primary, 0, 1, &vertex, &offset); // explicit size was invalidated
    }
    vkCmdExecuteCommands(primary, 1, &secondary);
    bind(primary, 0, 1, &vertex, &offset); // secondary invalidated state
    Check(vkEndCommandBuffer(primary));
    Check(vkResetCommandPool(device, pool, 0));
    Check(vkBeginCommandBuffer(primary, &begin));
    bind(primary, 0, 1, &vertex, &offset);

    constexpr int repeat = 200000;
    const auto started = std::chrono::steady_clock::now();
    for (int i = 0; i < repeat; ++i)
        bind(primary, 0, 1, &vertex, (mixed && i % 4 < 2) || (unique && i % 2 == 0) ? &other : &offset);
    const auto milliseconds = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - started).count();
    Check(vkEndCommandBuffer(primary));
    VkQueue queue{};
    vkGetDeviceQueue(device, queueFamily, 0, &queue);
    VkSubmitInfo submit{};
    submit.sType = VK_STRUCTURE_TYPE_SUBMIT_INFO;
    submit.commandBufferCount = 1;
    submit.pCommandBuffers = &primary;
    Check(vkQueueSubmit(queue, 1, &submit, VK_NULL_HANDLE));
    Check(vkQueueWaitIdle(queue));

    std::printf("Recorded %d %s binds in %.3f ms\n", repeat, unique ? "changing" : mixed ? "mixed" : "repeated", milliseconds);
    if (layer)
    {
        std::uint64_t values[3]{};
        read(values);
        const auto expected = std::uint64_t{repeat} + 6 + (bind2 ? 1 : 0);
        if (std::getenv("KOE_VK_BINDINGS_COUNTERS") || audit)
        {
            std::printf("Inspected=%llu duplicate=%llu forwarded=%llu\n",
                static_cast<unsigned long long>(values[0]), static_cast<unsigned long long>(values[1]),
                static_cast<unsigned long long>(values[2]));
            Require(values[0] == expected && values[1] == (unique ? 1 : mixed ? repeat / 2 + 1 : repeat + 1),
                "Command-boundary mismatch");
            Require(values[2] == (audit ? expected : expected - values[1]), "Incorrect forwarding count");
        }
    }
    if (verifyPixels) RenderVertexPixels(physical, device, queue, primary, vertex, vertexFixture, fragmentFixture);
    if (batchFixture)
    {
        const auto uniformLimit = std::getenv("KOE_TEST_SMALL_UNIFORM_LIMIT")
            ? 16u * 1024u : properties.limits.maxUniformBufferRange;
        VerifyVulkanDrawBatchPipelines(device, batchFixture, uniformLimit);
    }
    if (layer && verifyPixels && (std::getenv("KOE_VK_BINDINGS_COUNTERS") || audit))
    {
        const auto readPushes = reinterpret_cast<void(*)(std::uint64_t*)>(dlsym(module, "KoeReadPushConstants"));
        Require(readPushes, "Missing push-constant counters");
        std::uint64_t pushes[2]{};
        readPushes(pushes);
        const bool testPushes = std::getenv("KOE_VK_PUSH_CONSTANTS") != nullptr;
        const auto* workload = std::getenv("KOE_TEST_PUSH_WORKLOAD");
        std::uint64_t extra = 0;
        if (workload && std::strcmp(workload, "changing") != 0)
            extra = std::strcmp(workload, "same") == 0 ? 199999 : 199998;
        Require(pushes[0] == (testPushes ? (workload ? 200012 : 12) : 0) &&
                pushes[1] == (testPushes && !audit ? 7 + extra : 0), "Incorrect push-constant forwarding count");
        std::printf("Push constants inspected=%llu omitted=%llu\n", static_cast<unsigned long long>(pushes[0]),
            static_cast<unsigned long long>(pushes[1]));
    }
    if (layer) dlclose(module);
    vkDestroyCommandPool(device, pool, nullptr);
    vkDestroyBuffer(device, vertex, nullptr);
    vkFreeMemory(device, memory, nullptr);
    vkDestroyDevice(device, nullptr);
    vkDestroyInstance(instance, nullptr);
}
