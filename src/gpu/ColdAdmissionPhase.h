#pragma once
#include <chrono>
#include <condition_variable>
#include <mutex>

// Close creation before any lazily initialized texture reaches the renderer.
// The accepted workers finish CPU packaging and native resource creation first.
class ColdAdmissionPhase
{
    std::mutex mutex;
    std::condition_variable changed;
    size_t active = 0;
    bool closed = false;

    void Leave()
    {
        {
            std::lock_guard lock(mutex);
            --active;
        }
        changed.notify_all();
    }

public:
    class Permit
    {
        ColdAdmissionPhase* owner;

    public:
        explicit Permit(ColdAdmissionPhase* phase = nullptr) : owner(phase) {}
        Permit(const Permit&) = delete;
        Permit& operator=(const Permit&) = delete;
        ~Permit() { if (owner) owner->Leave(); }
        explicit operator bool() const { return owner != nullptr; }
    };

    Permit Enter()
    {
        std::lock_guard lock(mutex);
        if (closed) return Permit();
        ++active;
        return Permit(this);
    }

    bool Seal()
    {
        std::unique_lock lock(mutex);
        closed = true;
        return changed.wait_for(lock, std::chrono::seconds(8), [&] { return active == 0; });
    }

    bool TrySeal()
    {
        std::lock_guard lock(mutex);
        closed = true;
        return active == 0;
    }
};
