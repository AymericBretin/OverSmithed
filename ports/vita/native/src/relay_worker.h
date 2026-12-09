#pragma once

#include "relay_link.h"

namespace relay
{
enum class Event : int { Idle, Connected, Data, Disconnected, Failure, BufferTooSmall };

// Async client transport consumed by the original UnityTransport-compatible platform facade.
// Start, Send, Poll, and Close must be called by the game thread.
class Worker
{
public:
    Worker();
    ~Worker();
    Worker(const Worker&) = delete;
    Worker& operator=(const Worker&) = delete;

    bool start(const Allocation& allocation, FILE* report = nullptr);
    bool send(const unsigned char* bytes, size_t size, utp::Delivery delivery);
    Event poll(unsigned char* destination, size_t capacity, size_t& size);
    void close();

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
