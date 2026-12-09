#pragma once

#include "utp_channel.h"

#include <array>
#include <atomic>
#include <cstdio>
#include <memory>
#include <string>

namespace relay
{
struct Allocation
{
    std::string host;
    uint16_t port = 0;
    uint16_t nonce = 0;
    std::array<unsigned char, 64> psk{};
    std::array<unsigned char, 16> identity{};
    std::array<unsigned char, 255> connection{};
    std::array<unsigned char, 255> host_connection{};
};

enum class State { Disconnected, Connected, Error };

// Client-only Vita backend beneath UnityTransport. All send/poll calls belong to the same owner thread.
class Link
{
public:
    Link();
    ~Link();
    Link(const Link&) = delete;
    Link& operator=(const Link&) = delete;

    bool open(const Allocation& allocation, FILE* report = nullptr, const std::atomic<bool>* cancel = nullptr);
    bool send(const unsigned char* data, size_t size, utp::Delivery delivery);
    State pump(unsigned timeout_ms = 25);
    bool poll(utp::Bytes& message);
    void close();

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
