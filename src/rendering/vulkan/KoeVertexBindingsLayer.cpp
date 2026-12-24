// SPDX-License-Identifier: MIT
#include "../VertexBindingCache.h"
#include <vulkan/vk_layer.h>
#include <atomic>
#include <cstdlib>
#include <cstring>
#include <memory>
#include <mutex>
#include <new>
#include <unordered_map>

namespace
{
using Function = PFN_vkVoidFunction;

struct Instance
{
    VkInstance handle;
    PFN_vkGetInstanceProcAddr get;
    PFN_GetPhysicalDeviceProcAddr getPhysical;
    PFN_vkDestroyInstance destroy;
    PFN_vkGetPhysicalDeviceProperties properties;
    std::uint32_t apiVersion;
};

struct PushConstants
{
    VkPipelineLayout layout{};
    std::uint64_t generation{};
    VkShaderStageFlags stages{};
    std::uint32_t offset{}, size{};
    std::array<unsigned char, 128> bytes{};

    bool unchanged(VkPipelineLayout newLayout, std::uint64_t epoch, VkShaderStageFlags newStages,
                   std::uint32_t newOffset, std::uint32_t count, const void* data)
    {
        if (!data || count == 0 || count > bytes.size())
        {
            size = 0;
            return false;
        }
        if (layout == newLayout && generation == epoch && stages == newStages && offset == newOffset &&
            size == count && std::memcmp(bytes.data(), data, count) == 0) return true;
        layout = newLayout;
        generation = epoch;
        stages = newStages;
        offset = newOffset;
        size = count;
        std::memcpy(bytes.data(), data, count);
        return false;
    }
};

struct Recording
{
    VkCommandPool pool;
    koe::VertexBindingCache<VkBuffer> bindings;
    std::unique_ptr<PushConstants> push;
    bool active{};

    void Clear()
    {
        bindings.clear();
        if (push) push->size = 0;
    }
};

struct Device
{
    PFN_vkGetDeviceProcAddr get;
    PFN_vkCmdBindVertexBuffers bind;
    PFN_vkCmdBindVertexBuffers2 bind2;
    PFN_vkCmdBindVertexBuffers2EXT bind2Ext;
    PFN_vkCmdExecuteCommands execute;
    PFN_vkBeginCommandBuffer begin;
    PFN_vkEndCommandBuffer end;
    PFN_vkResetCommandBuffer reset;
    PFN_vkDestroyDevice destroy;
    PFN_vkAllocateCommandBuffers allocate;
    PFN_vkFreeCommandBuffers free;
    PFN_vkDestroyCommandPool destroyPool;
    PFN_vkResetCommandPool resetPool;
    PFN_vkCmdPushConstants push;
    PFN_vkDestroyPipelineLayout destroyLayout;
    std::uint32_t maxBindings{};
    bool allowPush{};
    std::mutex lock;
    std::unordered_map<VkCommandBuffer, Recording> buffers;
    std::atomic<std::uint64_t> revision{1};
    std::atomic<std::uint64_t> layoutRevision{1};
    std::atomic<bool> track{true};
};

std::mutex dispatchLock;
std::unordered_map<void*, Instance> instances;
std::unordered_map<void*, std::unique_ptr<Device>> devices;
std::atomic<std::uint64_t> dispatchRevision{1};
std::atomic<std::uint64_t> inspected{}, redundant{}, forwarded{};
std::atomic<std::uint64_t> pushInspected{}, pushOmitted{};

bool Flag(const char* name)
{
    const auto value = std::getenv(name);
    return value && std::strcmp(value, "1") == 0;
}

const bool audit = Flag("KOE_VK_BINDINGS_AUDIT");
const bool counters = audit || Flag("KOE_VK_BINDINGS_COUNTERS");
const bool usePushConstants = Flag("KOE_VK_PUSH_CONSTANTS");
std::atomic<bool> enabled{};

template<class Handle>
void* Key(Handle handle)
{
    return handle ? *reinterpret_cast<void* const*>(handle) : nullptr;
}

template<class Link, class Info>
Link* FindLink(const Info* info, VkStructureType kind)
{
    auto item = reinterpret_cast<const VkBaseInStructure*>(info->pNext);
    while (item)
    {
        if (item->sType == kind)
        {
            auto link = reinterpret_cast<Link*>(const_cast<VkBaseInStructure*>(item));
            if (link->function == VK_LAYER_LINK_INFO) return link;
        }
        item = item->pNext;
    }
    return nullptr;
}

template<class Handle>
Device* FindDevice(Handle handle)
{
    struct Cached
    {
        void* key{};
        Device* device{};
        std::uint64_t revision{};
    };
    static thread_local Cached last;
    const auto key = Key(handle);
    const auto revision = dispatchRevision.load(std::memory_order_acquire);
    if (key == last.key && revision == last.revision) return last.device;

    std::lock_guard guard(dispatchLock);
    const auto found = devices.find(key);
    last = {key, found == devices.end() ? nullptr : found->second.get(), revision};
    return last.device;
}

Instance FindInstance(void* key)
{
    std::lock_guard guard(dispatchLock);
    const auto found = instances.find(key);
    return found == instances.end() ? Instance{} : found->second;
}

Recording* FindRecording(Device& device, VkCommandBuffer buffer)
{
    if (!device.track.load(std::memory_order_acquire)) return nullptr;
    struct Cached
    {
        Device* device{};
        VkCommandBuffer buffer{};
        Recording* recording{};
        std::uint64_t revision{}, generation{};
    };
    static thread_local Cached last;
    const auto revision = device.revision.load(std::memory_order_acquire);
    const auto generation = dispatchRevision.load(std::memory_order_acquire);
    if (last.device == &device && last.buffer == buffer && last.revision == revision && last.generation == generation)
        return last.recording;

    // Vulkan requires external synchronization for recording and freeing this buffer.
    std::lock_guard guard(device.lock);
    const auto found = device.buffers.find(buffer);
    last = {&device, buffer, found == device.buffers.end() ? nullptr : &found->second, revision, generation};
    return last.recording;
}

struct BindingRoute { Device* device; Recording* recording; };

BindingRoute FindBindingRoute(VkCommandBuffer buffer)
{
    struct Cached
    {
        VkCommandBuffer buffer{};
        BindingRoute route{};
        std::uint64_t revision{}, generation{};
    };
    static thread_local Cached last;
    const auto generation = dispatchRevision.load(std::memory_order_acquire);
    if (last.buffer == buffer && last.generation == generation &&
        last.route.device->revision.load(std::memory_order_acquire) == last.revision)
        return last.route;
    auto* device = FindDevice(buffer);
    const auto revision = device->revision.load(std::memory_order_acquire);
    last = {buffer, {device, FindRecording(*device, buffer)}, revision, generation};
    return last.route;
}

template<class F>
F Next(Device& device, VkDevice handle, const char* name)
{
    return reinterpret_cast<F>(device.get(handle, name));
}

VKAPI_ATTR VkResult VKAPI_CALL CreateInstance(const VkInstanceCreateInfo* info,
    const VkAllocationCallbacks* allocator, VkInstance* output)
{
    auto link = FindLink<VkLayerInstanceCreateInfo>(info, VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO);
    if (!link || !link->u.pLayerInfo) return VK_ERROR_INITIALIZATION_FAILED;
    const auto next = *link->u.pLayerInfo;
    const auto create = reinterpret_cast<PFN_vkCreateInstance>(next.pfnNextGetInstanceProcAddr(nullptr, "vkCreateInstance"));
    if (!create) return VK_ERROR_INITIALIZATION_FAILED;
    link->u.pLayerInfo = next.pNext;
    const auto result = create(info, allocator, output);
    if (result != VK_SUCCESS) return result;
    const auto get = next.pfnNextGetInstanceProcAddr;
    const auto destroy = reinterpret_cast<PFN_vkDestroyInstance>(get(*output, "vkDestroyInstance"));
    try
    {
        std::lock_guard guard(dispatchLock);
        instances.emplace(Key(*output), Instance{*output, get, next.pfnNextGetPhysicalDeviceProcAddr, destroy,
            reinterpret_cast<PFN_vkGetPhysicalDeviceProperties>(get(*output, "vkGetPhysicalDeviceProperties")),
            info->pApplicationInfo ? info->pApplicationInfo->apiVersion : VK_API_VERSION_1_0});
        return VK_SUCCESS;
    }
    catch (const std::bad_alloc&)
    {
        destroy(*output, allocator);
        *output = VK_NULL_HANDLE;
        return VK_ERROR_OUT_OF_HOST_MEMORY;
    }
}

VKAPI_ATTR void VKAPI_CALL DestroyInstance(VkInstance instance, const VkAllocationCallbacks* allocator)
{
    const auto key = Key(instance);
    const auto saved = FindInstance(key);
    if (!saved.destroy) return;
    {
        std::lock_guard guard(dispatchLock);
        instances.erase(key);
    }
    saved.destroy(instance, allocator);
}

VKAPI_ATTR VkResult VKAPI_CALL CreateDevice(VkPhysicalDevice physical, const VkDeviceCreateInfo* info,
    const VkAllocationCallbacks* allocator, VkDevice* output)
{
    auto link = FindLink<VkLayerDeviceCreateInfo>(info, VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO);
    if (!link || !link->u.pLayerInfo) return VK_ERROR_INITIALIZATION_FAILED;
    const auto next = *link->u.pLayerInfo;
    const auto instance = FindInstance(Key(physical));
    const auto create = reinterpret_cast<PFN_vkCreateDevice>(next.pfnNextGetInstanceProcAddr(instance.handle, "vkCreateDevice"));
    if (!create) return VK_ERROR_INITIALIZATION_FAILED;
    link->u.pLayerInfo = next.pNext;
    const auto result = create(physical, info, allocator, output);
    if (result != VK_SUCCESS) return result;
    const auto destroy = reinterpret_cast<PFN_vkDestroyDevice>(next.pfnNextGetDeviceProcAddr(*output, "vkDestroyDevice"));
    try
    {
        auto device = std::make_unique<Device>();
        device->get = next.pfnNextGetDeviceProcAddr;
        device->bind = Next<PFN_vkCmdBindVertexBuffers>(*device, *output, "vkCmdBindVertexBuffers");
        device->bind2 = Next<PFN_vkCmdBindVertexBuffers2>(*device, *output, "vkCmdBindVertexBuffers2");
        device->bind2Ext = Next<PFN_vkCmdBindVertexBuffers2EXT>(*device, *output, "vkCmdBindVertexBuffers2EXT");
        device->execute = Next<PFN_vkCmdExecuteCommands>(*device, *output, "vkCmdExecuteCommands");
        device->begin = Next<PFN_vkBeginCommandBuffer>(*device, *output, "vkBeginCommandBuffer");
        device->end = Next<PFN_vkEndCommandBuffer>(*device, *output, "vkEndCommandBuffer");
        device->reset = Next<PFN_vkResetCommandBuffer>(*device, *output, "vkResetCommandBuffer");
        device->destroy = destroy;
        device->allocate = Next<PFN_vkAllocateCommandBuffers>(*device, *output, "vkAllocateCommandBuffers");
        device->free = Next<PFN_vkFreeCommandBuffers>(*device, *output, "vkFreeCommandBuffers");
        device->destroyPool = Next<PFN_vkDestroyCommandPool>(*device, *output, "vkDestroyCommandPool");
        device->resetPool = Next<PFN_vkResetCommandPool>(*device, *output, "vkResetCommandPool");
        if (usePushConstants)
        {
            device->push = Next<PFN_vkCmdPushConstants>(*device, *output, "vkCmdPushConstants");
            device->destroyLayout = Next<PFN_vkDestroyPipelineLayout>(*device, *output, "vkDestroyPipelineLayout");
            device->allowPush = instance.apiVersion < VK_MAKE_API_VERSION(0, 1, 4, 0);
        }
        if (instance.properties)
        {
            VkPhysicalDeviceProperties caps{};
            instance.properties(physical, &caps);
            device->maxBindings = caps.limits.maxVertexInputBindings;
        }
        // Generated commands may replace vertex state without an ordinary bind.
        for (std::uint32_t i = 0; i < info->enabledExtensionCount; ++i)
        {
            const auto extension = info->ppEnabledExtensionNames[i];
            if (std::strstr(extension, "device_generated_commands")) device->track = false;
            if (std::strstr(extension, "maintenance6") || std::strstr(extension, "descriptor_heap"))
                device->allowPush = false;
        }
        std::lock_guard guard(dispatchLock);
        devices.emplace(Key(*output), std::move(device));
        ++dispatchRevision;
        return VK_SUCCESS;
    }
    catch (const std::bad_alloc&)
    {
        destroy(*output, allocator);
        *output = VK_NULL_HANDLE;
        return VK_ERROR_OUT_OF_HOST_MEMORY;
    }
}

VKAPI_ATTR void VKAPI_CALL DestroyDevice(VkDevice device, const VkAllocationCallbacks* allocator)
{
    const auto key = Key(device);
    const auto state = FindDevice(device);
    const auto destroy = state->destroy;
    {
        std::lock_guard guard(dispatchLock);
        devices.erase(key);
        ++dispatchRevision;
    }
    destroy(device, allocator);
}

VKAPI_ATTR VkResult VKAPI_CALL AllocateCommandBuffers(VkDevice device, const VkCommandBufferAllocateInfo* info,
    VkCommandBuffer* output)
{
    auto& state = *FindDevice(device);
    const auto result = state.allocate(device, info, output);
    if (result != VK_SUCCESS || !state.track.load(std::memory_order_relaxed)) return result;
    try
    {
        std::lock_guard guard(state.lock);
        for (std::uint32_t i = 0; i < info->commandBufferCount; ++i)
            state.buffers.emplace(output[i], Recording{info->commandPool, {}, {}, false});
        ++state.revision;
    }
    catch (const std::bad_alloc&)
    {
        state.track = false;
        ++state.revision;
    }
    return result;
}

VKAPI_ATTR void VKAPI_CALL FreeCommandBuffers(VkDevice device, VkCommandPool pool, std::uint32_t count,
    const VkCommandBuffer* buffers)
{
    auto& state = *FindDevice(device);
    {
        std::lock_guard guard(state.lock);
        for (std::uint32_t i = 0; i < count; ++i) state.buffers.erase(buffers[i]);
        ++state.revision;
    }
    state.free(device, pool, count, buffers);
}

VKAPI_ATTR void VKAPI_CALL DestroyCommandPool(VkDevice device, VkCommandPool pool, const VkAllocationCallbacks* allocator)
{
    auto& state = *FindDevice(device);
    {
        std::lock_guard guard(state.lock);
        for (auto it = state.buffers.begin(); it != state.buffers.end();)
        {
            if (it->second.pool == pool) it = state.buffers.erase(it);
            else ++it;
        }
        ++state.revision;
    }
    state.destroyPool(device, pool, allocator);
}

VKAPI_ATTR VkResult VKAPI_CALL ResetCommandPool(VkDevice device, VkCommandPool pool, VkCommandPoolResetFlags flags)
{
    auto& state = *FindDevice(device);
    {
        std::lock_guard guard(state.lock);
        for (auto& pair : state.buffers)
            if (pair.second.pool == pool)
            {
                pair.second.active = false;
                pair.second.Clear();
            }
    }
    return state.resetPool(device, pool, flags);
}

VKAPI_ATTR VkResult VKAPI_CALL BeginCommandBuffer(VkCommandBuffer buffer, const VkCommandBufferBeginInfo* info)
{
    auto& state = *FindDevice(buffer);
    const auto result = state.begin(buffer, info);
    if (auto recording = FindRecording(state, buffer))
    {
        recording->Clear();
        recording->active = result == VK_SUCCESS;
    }
    return result;
}

VKAPI_ATTR VkResult VKAPI_CALL EndCommandBuffer(VkCommandBuffer buffer)
{
    auto& state = *FindDevice(buffer);
    if (auto recording = FindRecording(state, buffer)) recording->active = false;
    return state.end(buffer);
}

VKAPI_ATTR VkResult VKAPI_CALL ResetCommandBuffer(VkCommandBuffer buffer, VkCommandBufferResetFlags flags)
{
    auto& state = *FindDevice(buffer);
    if (auto recording = FindRecording(state, buffer)) recording->active = false;
    return state.reset(buffer, flags);
}

VKAPI_ATTR void VKAPI_CALL CmdBindVertexBuffers(VkCommandBuffer buffer, std::uint32_t first, std::uint32_t count,
    const VkBuffer* buffers, const VkDeviceSize* offsets)
{
    const auto route = FindBindingRoute(buffer);
    const auto& state = *route.device;
    const auto recording = route.recording;
    bool duplicate = false;
    if (recording && recording->active)
    {
        if (first == 0 && count == 1 && state.maxBindings && buffers && offsets)
            duplicate = recording->bindings.unchangedFirst(buffers[0], offsets[0]);
        else if (first < state.maxBindings && count <= state.maxBindings - first && buffers && offsets)
            duplicate = recording->bindings.unchanged(first, count, buffers, offsets);
        else
            recording->bindings.clear();
    }
    if (counters)
    {
        ++inspected;
        if (duplicate) ++redundant;
    }
    if (duplicate && enabled.load(std::memory_order_relaxed) && !audit) return;
    if (counters) ++forwarded;
    state.bind(buffer, first, count, buffers, offsets);
}

template<bool extension>
VKAPI_ATTR void VKAPI_CALL CmdBindVertexBuffers2(VkCommandBuffer buffer, std::uint32_t first, std::uint32_t count,
    const VkBuffer* buffers, const VkDeviceSize* offsets, const VkDeviceSize* sizes, const VkDeviceSize* strides)
{
    auto& state = *FindDevice(buffer);
    if (auto recording = FindRecording(state, buffer)) recording->bindings.clear();
    const auto next = extension ? state.bind2Ext : state.bind2;
    next(buffer, first, count, buffers, offsets, sizes, strides);
}

VKAPI_ATTR void VKAPI_CALL CmdExecuteCommands(VkCommandBuffer buffer, std::uint32_t count, const VkCommandBuffer* children)
{
    auto& state = *FindDevice(buffer);
    if (auto recording = FindRecording(state, buffer)) recording->Clear();
    state.execute(buffer, count, children);
}

VKAPI_ATTR void VKAPI_CALL CmdPushConstants(VkCommandBuffer buffer, VkPipelineLayout layout, VkShaderStageFlags stages,
                                          std::uint32_t offset, std::uint32_t size, const void* data)
{
    const auto route = FindBindingRoute(buffer);
    auto& state = *route.device;
    if (counters) ++pushInspected;
    if (state.allowPush && route.recording && route.recording->active)
    {
        auto& cache = route.recording->push;
        if (!cache) cache.reset(new (std::nothrow) PushConstants);
        const auto generation = state.layoutRevision.load(std::memory_order_acquire);
        if (cache && cache->unchanged(layout, generation, stages, offset, size, data) && !audit)
        {
            if (counters) ++pushOmitted;
            return;
        }
    }
    state.push(buffer, layout, stages, offset, size, data);
}

VKAPI_ATTR void VKAPI_CALL DestroyPipelineLayout(VkDevice device, VkPipelineLayout layout,
                                               const VkAllocationCallbacks* allocator)
{
    auto& state = *FindDevice(device);
    ++state.layoutRevision;
    state.destroyLayout(device, layout, allocator);
}

Function DeviceFunction(const char* name)
{
#define KOE_DEVICE(name) if (std::strcmp(nameString, "vk" #name) == 0) return reinterpret_cast<Function>(name)
    const char* nameString = name;
    KOE_DEVICE(DestroyDevice);
    KOE_DEVICE(AllocateCommandBuffers);
    KOE_DEVICE(FreeCommandBuffers);
    KOE_DEVICE(DestroyCommandPool);
    KOE_DEVICE(ResetCommandPool);
    KOE_DEVICE(BeginCommandBuffer);
    KOE_DEVICE(EndCommandBuffer);
    KOE_DEVICE(ResetCommandBuffer);
    KOE_DEVICE(CmdBindVertexBuffers);
    KOE_DEVICE(CmdExecuteCommands);
    if (usePushConstants)
    {
        KOE_DEVICE(CmdPushConstants);
        KOE_DEVICE(DestroyPipelineLayout);
    }
#undef KOE_DEVICE
    if (std::strcmp(name, "vkCmdBindVertexBuffers2") == 0) return reinterpret_cast<Function>(CmdBindVertexBuffers2<false>);
    if (std::strcmp(name, "vkCmdBindVertexBuffers2EXT") == 0) return reinterpret_cast<Function>(CmdBindVertexBuffers2<true>);
    return nullptr;
}

VKAPI_ATTR Function VKAPI_CALL GetDeviceProcAddr(VkDevice device, const char* name)
{
    if (std::strcmp(name, "vkGetDeviceProcAddr") == 0) return reinterpret_cast<Function>(GetDeviceProcAddr);
    const auto state = FindDevice(device);
    if (!state) return nullptr;
    const auto next = state->get(device, name);
    if (next)
        if (const auto ours = DeviceFunction(name)) return ours;
    return next;
}

VKAPI_ATTR Function VKAPI_CALL GetInstanceProcAddr(VkInstance instance, const char* name)
{
    if (std::strcmp(name, "vkGetInstanceProcAddr") == 0) return reinterpret_cast<Function>(GetInstanceProcAddr);
    if (std::strcmp(name, "vkGetDeviceProcAddr") == 0) return reinterpret_cast<Function>(GetDeviceProcAddr);
    if (std::strcmp(name, "vkCreateInstance") == 0) return reinterpret_cast<Function>(CreateInstance);
    if (!instance) return nullptr;
    if (std::strcmp(name, "vkDestroyInstance") == 0) return reinterpret_cast<Function>(DestroyInstance);
    if (std::strcmp(name, "vkCreateDevice") == 0) return reinterpret_cast<Function>(CreateDevice);
    const auto saved = FindInstance(Key(instance));
    if (!saved.get) return nullptr;
    const auto next = saved.get(instance, name);
    if (next)
        if (const auto ours = DeviceFunction(name)) return ours;
    return next;
}

VKAPI_ATTR Function VKAPI_CALL GetPhysicalDeviceProcAddr(VkInstance instance, const char* name)
{
    const auto saved = FindInstance(Key(instance));
    return saved.getPhysical ? saved.getPhysical(instance, name) : nullptr;
}
}

extern "C" __attribute__((visibility("default"))) VKAPI_ATTR VkResult VKAPI_CALL
vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface* abi)
{
    if (!abi || abi->sType != LAYER_NEGOTIATE_INTERFACE_STRUCT || abi->loaderLayerInterfaceVersion < 2)
        return VK_ERROR_INITIALIZATION_FAILED;
    abi->loaderLayerInterfaceVersion = 2;
    abi->pfnGetInstanceProcAddr = GetInstanceProcAddr;
    abi->pfnGetDeviceProcAddr = GetDeviceProcAddr;
    abi->pfnGetPhysicalDeviceProcAddr = GetPhysicalDeviceProcAddr;
    return VK_SUCCESS;
}

extern "C" __attribute__((visibility("default"))) void KoeReadVertexBindings(std::uint64_t* values)
{
    if (!values) return;
    values[0] = inspected.load();
    values[1] = redundant.load();
    values[2] = forwarded.load();
}

extern "C" __attribute__((visibility("default"))) int KoeEnableVertexBindings(int value)
{
    enabled.store(value != 0, std::memory_order_relaxed);
    return 0;
}

extern "C" __attribute__((visibility("default"))) void KoeReadPushConstants(std::uint64_t* values)
{
    if (!values) return;
    values[0] = pushInspected.load();
    values[1] = pushOmitted.load();
}

extern "C" __attribute__((visibility("default"))) int KoeVertexBindingDevices()
{
    std::lock_guard guard(dispatchLock);
    int ready = 0;
    for (const auto& entry : devices)
        if (entry.second->track.load() && entry.second->maxBindings != 0) ++ready;
    return ready;
}
