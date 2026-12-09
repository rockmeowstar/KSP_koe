#pragma once

#include <cstdint>

namespace soefirefly
{
enum class ScopeBit : unsigned
{
    Owner = 1,
    Target = 2,
    NoWrites = 4,
    NoExternalEffects = 8
};

constexpr unsigned Flag(ScopeBit bit) noexcept { return static_cast<unsigned>(bit); }

// The renderer updates this state on binding commands. DrawIndexed is a read
// of the cached decision. The owning context, UAV/SO bindings and outstanding
// queries must be established before Begin; unknown state keeps normal draws.
class DepthNoOutputGate
{
    static constexpr unsigned complete = Flag(ScopeBit::Owner) | Flag(ScopeBit::Target) |
        Flag(ScopeBit::NoWrites) | Flag(ScopeBit::NoExternalEffects);
    std::uintptr_t owner = 0;
    unsigned bits = 0;

    void Select(ScopeBit bit, bool present) noexcept
    {
        const auto mask = Flag(bit);
        bits = (bits & ~mask) | (present ? mask : 0u);
    }

public:
    void Begin(std::uintptr_t context, bool effectsKnownAbsent) noexcept
    {
        owner = context;
        bits = context == 0 ? 0u : Flag(ScopeBit::Owner);
        Select(ScopeBit::NoExternalEffects, effectsKnownAbsent);
    }

    void Targets(std::uintptr_t context, bool matchingDepthTarget, bool colorTargetsAbsent) noexcept
    {
        if (context == owner)
            Select(ScopeBit::Target, matchingDepthTarget && colorTargetsAbsent);
    }

    void DepthStencil(std::uintptr_t context, bool stateKnown, bool depthWrites, bool stencilWrites) noexcept
    {
        if (context == owner)
            Select(ScopeBit::NoWrites, stateKnown && !depthWrites && !stencilWrites);
    }

    void UntrackedEffects(std::uintptr_t context) noexcept
    {
        if (context == owner)
            bits &= ~Flag(ScopeBit::NoExternalEffects);
    }

    bool CanOmit(std::uintptr_t context) const noexcept
    {
        return context == owner && bits == complete;
    }

    void End(std::uintptr_t context) noexcept
    {
        if (context != owner)
            return;
        bits = 0;
        owner = 0;
    }
};
}
