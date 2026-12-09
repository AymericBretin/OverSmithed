#include "relay_worker.h"

#include "dn2cpp/dn2cpp_http_vita.h"
#include "scripting/icalls.h"
#include "scripting/il2cpp_api.h"
#include "scripting/managed.h"

#include <cstring>
#include <netdb.h>
#include <netinet/in.h>
#include <psp2/net/net.h>

namespace
{
int loopback_socket = -1;

relay::Worker& transport()
{
    static relay::Worker worker;
    return worker;
}

template <size_t N>
bool copy_bytes(Il2CppArray* from, std::array<unsigned char, N>& to)
{
    if (!from || il2cpp::il2cpp_array_length(from) != N)
        return false;
    const auto* data = radical::managed::array_data(from);
    if (!data)
        return false;
    std::memcpy(to.data(), data, N);
    return true;
}

RADICAL_ICALL("Radical.RelayTransport::ResolveIpv4(System.String,System.UInt32&)",
              bool, vita_relay_resolve_ipv4, (Il2CppString* host, uint32_t* address))
{
    if (!host || !address || radical::vita_net::initialize() < 0)
        return false;
    *address = 0;
    const auto name = radical::managed::to_utf8(host);
    if (name.empty())
        return false;

    addrinfo hints{};
    hints.ai_family = AF_INET;
    hints.ai_socktype = SOCK_DGRAM;
    addrinfo* result = nullptr;
    if (getaddrinfo(name.c_str(), nullptr, &hints, &result) != 0 || !result)
        return false;
    const auto* ipv4 = reinterpret_cast<const sockaddr_in*>(result->ai_addr);
    const auto* bytes = reinterpret_cast<const uint8_t*>(&ipv4->sin_addr);
    *address = uint32_t(bytes[0]) | (uint32_t(bytes[1]) << 8) |
        (uint32_t(bytes[2]) << 16) | (uint32_t(bytes[3]) << 24);
    freeaddrinfo(result);
    return true;
}

RADICAL_ICALL("Radical.RelayTransport::OpenLoopback(System.UInt16)", bool, vita_open_loopback,
              (uint16_t port))
{
    if (port == 0 || loopback_socket >= 0 || radical::vita_net::initialize() < 0)
        return false;
    const int socket = sceNetSocket("OverSmithedLocal", SCE_NET_AF_INET, SCE_NET_SOCK_DGRAM,
                                   SCE_NET_IPPROTO_UDP);
    if (socket < 0)
        return false;
    SceNetSockaddrIn address{};
    address.sin_len = sizeof(address);
    address.sin_family = SCE_NET_AF_INET;
    address.sin_port = sceNetHtons(port);
    address.sin_addr.s_addr = sceNetHtonl(0x7f000001);
    if (sceNetBind(socket, reinterpret_cast<const SceNetSockaddr*>(&address), sizeof(address)) < 0)
    {
        sceNetSocketClose(socket);
        return false;
    }
    loopback_socket = socket;
    return true;
}

RADICAL_ICALL("Radical.RelayTransport::CloseLoopback()", void, vita_close_loopback, ())
{
    if (loopback_socket < 0)
        return;
    sceNetSocketClose(loopback_socket);
    loopback_socket = -1;
}

RADICAL_ICALL("Radical.RelayTransport::Start(System.String,System.Int32,System.Int32,System.Byte[],System.Byte[],System.Byte[],System.Byte[])",
              bool, vita_relay_start,
              (Il2CppString* host, int32_t port, int32_t nonce, Il2CppArray* key, Il2CppArray* identity,
               Il2CppArray* connection, Il2CppArray* host_connection))
{
    if (!host || port <= 0 || port > UINT16_MAX || nonce < 0 || nonce > UINT16_MAX)
        return false;
    relay::Allocation allocation;
    allocation.host = radical::managed::to_utf8(host);
    allocation.port = static_cast<uint16_t>(port);
    allocation.nonce = static_cast<uint16_t>(nonce);
    if (!copy_bytes(key, allocation.psk) || !copy_bytes(identity, allocation.identity) ||
        !copy_bytes(connection, allocation.connection) || !copy_bytes(host_connection, allocation.host_connection))
        return false;
    return radical::vita_net::initialize() >= 0 && transport().start(allocation);
}

RADICAL_ICALL("Radical.RelayTransport::Send(System.Byte[],System.Int32,System.Int32,System.Int32)",
              bool, vita_relay_send, (Il2CppArray* array, int32_t offset, int32_t count, int32_t delivery))
{
    if (!array || offset < 0 || count <= 0 || delivery < 0 || delivery > 4)
        return false;
    const auto length = il2cpp::il2cpp_array_length(array);
    if (static_cast<size_t>(offset) > length || static_cast<size_t>(count) > length - offset)
        return false;
    const auto* bytes = static_cast<const unsigned char*>(radical::managed::array_data(array));
    return bytes && transport().send(bytes + offset, count, static_cast<utp::Delivery>(delivery));
}

RADICAL_ICALL("Radical.RelayTransport::Poll(System.Byte[],System.Int32&)",
              int32_t, vita_relay_poll, (Il2CppArray* array, int32_t* count))
{
    if (!array || !count)
        return static_cast<int32_t>(relay::Event::Failure);
    auto* bytes = static_cast<unsigned char*>(radical::managed::array_data(array));
    const auto capacity = il2cpp::il2cpp_array_length(array);
    size_t size = 0;
    const auto event = transport().poll(bytes, capacity, size);
    *count = static_cast<int32_t>(size);
    return static_cast<int32_t>(event);
}

RADICAL_ICALL("Radical.RelayTransport::Close()", void, vita_relay_close, ())
{
    transport().close();
}
}
