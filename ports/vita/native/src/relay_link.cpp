#include "relay_link.h"

#include <mbedtls/ctr_drbg.h>
#include <mbedtls/entropy.h>
#include <mbedtls/md.h>
#include <mbedtls/net_sockets.h>
#include <mbedtls/ssl.h>
#include <mbedtls/ssl_ciphersuites.h>
#include <mbedtls/timing.h>
#include <psp2/kernel/processmgr.h>

#include <algorithm>
#include <cstring>
#include <utility>

namespace relay
{
namespace
{
constexpr size_t relay_header = 38;
constexpr unsigned char relay_magic[] = {0xda, 0x72, 0};
constexpr unsigned char utp_magic[] = {'U', 'T', 'P', 1};

uint64_t now_ms()
{
    return sceKernelGetProcessTimeWide() / 1000;
}

bool relay_frame(const unsigned char* frame, int count, uint8_t type, int minimum)
{
    return count >= minimum && std::memcmp(frame, relay_magic, sizeof(relay_magic)) == 0 && frame[3] == type;
}

void status(FILE* report, const char* label, int result)
{
    if (report)
        std::fprintf(report, "%s=%d\n", label, result);
}

bool report_response(FILE* report, const char* label, bool success, int result)
{
    if (report)
        std::fprintf(report, "%s=%s read=%d\n", label, success ? "yes" : "no", result);
    return success;
}
}

struct Link::Impl
{
    mbedtls_net_context socket;
    mbedtls_entropy_context entropy;
    mbedtls_ctr_drbg_context rng;
    mbedtls_ssl_config config;
    mbedtls_ssl_context ssl;
    mbedtls_timing_delay_context timer{};
    std::unique_ptr<utp::Channel> utp;
    std::array<unsigned char, 16> client_id{};
    std::array<unsigned char, 16> host_id{};
    State state = State::Disconnected;
    const std::atomic<bool>* cancel = nullptr;
    uint64_t last_host = 0;
    uint64_t last_ping = 0;

    bool cancelled() const { return cancel && cancel->load(std::memory_order_relaxed); }

    static int send_bio(void* context, const unsigned char* bytes, size_t size)
    {
        auto& client = *static_cast<Impl*>(context);
        return client.cancelled() ? MBEDTLS_ERR_NET_SEND_FAILED : mbedtls_net_send(&client.socket, bytes, size);
    }

    static int recv_bio(void* context, unsigned char* bytes, size_t size)
    {
        auto& client = *static_cast<Impl*>(context);
        return client.cancelled() ? MBEDTLS_ERR_NET_RECV_FAILED : mbedtls_net_recv(&client.socket, bytes, size);
    }

    static int recv_timeout_bio(void* context, unsigned char* bytes, size_t size, uint32_t timeout)
    {
        auto& client = *static_cast<Impl*>(context);
        const auto start = now_ms();
        uint64_t elapsed = 0;
        while (!client.cancelled())
        {
            const auto step = static_cast<unsigned>(timeout == 0 ? 100 : std::min<uint64_t>(timeout - elapsed, 100));
            const int result = mbedtls_net_recv_timeout(&client.socket, bytes, size, step);
            if (result != MBEDTLS_ERR_SSL_TIMEOUT)
                return result;
            elapsed = now_ms() - start;
            if (timeout != 0 && elapsed >= timeout)
                return result;
        }
        return MBEDTLS_ERR_NET_RECV_FAILED;
    }

    Impl()
    {
        mbedtls_net_init(&socket);
        mbedtls_entropy_init(&entropy);
        mbedtls_ctr_drbg_init(&rng);
        mbedtls_ssl_config_init(&config);
        mbedtls_ssl_init(&ssl);
    }

    ~Impl()
    {
        mbedtls_ssl_free(&ssl);
        mbedtls_ssl_config_free(&config);
        mbedtls_ctr_drbg_free(&rng);
        mbedtls_entropy_free(&entropy);
        mbedtls_net_free(&socket);
    }

    bool datagram(const unsigned char* body, size_t length)
    {
        unsigned char packet[1536] = {0xda, 0x72, 0, 10};
        if (length > sizeof(packet) - relay_header)
            return false;
        std::memcpy(packet + 4, client_id.data(), client_id.size());
        std::memcpy(packet + 20, host_id.data(), host_id.size());
        packet[36] = static_cast<unsigned char>(length >> 8);
        packet[37] = static_cast<unsigned char>(length);
        std::memcpy(packet + relay_header, body, length);
        const auto size = relay_header + length;
        return mbedtls_ssl_write(&ssl, packet, size) == static_cast<int>(size);
    }

    bool credentials(const Allocation& allocation, FILE* report)
    {
        constexpr auto seed = "oversmithed-vita-relay";
        static constexpr int suites[] = {
            MBEDTLS_TLS_PSK_WITH_AES_128_GCM_SHA256,
            MBEDTLS_TLS_PSK_WITH_AES_256_GCM_SHA384,
            MBEDTLS_TLS_PSK_WITH_AES_128_CCM,
            MBEDTLS_TLS_PSK_WITH_AES_128_CCM_8,
            MBEDTLS_TLS_PSK_WITH_CHACHA20_POLY1305_SHA256,
            MBEDTLS_TLS_PSK_WITH_AES_128_CBC_SHA256,
            0
        };
        int result = mbedtls_ctr_drbg_seed(&rng, mbedtls_entropy_func, &entropy,
            reinterpret_cast<const unsigned char*>(seed), std::strlen(seed));
        if (result == 0)
            result = mbedtls_ssl_config_defaults(&config, MBEDTLS_SSL_IS_CLIENT, MBEDTLS_SSL_TRANSPORT_DATAGRAM,
                                                 MBEDTLS_SSL_PRESET_DEFAULT);
        if (result == 0)
            result = mbedtls_ssl_conf_psk(&config, allocation.psk.data(), allocation.psk.size(),
                                          allocation.identity.data(), allocation.identity.size());
        if (result == 0)
        {
            mbedtls_ssl_conf_rng(&config, mbedtls_ctr_drbg_random, &rng);
            mbedtls_ssl_conf_ciphersuites(&config, suites);
            mbedtls_ssl_conf_handshake_timeout(&config, 500, 3000);
            mbedtls_ssl_conf_read_timeout(&config, 3000);
            result = mbedtls_ssl_setup(&ssl, &config);
        }
        if (result == 0)
            result = mbedtls_ssl_set_hostname(&ssl, allocation.host.c_str());
        if (result == 0)
        {
            const auto port = std::to_string(allocation.port);
            result = mbedtls_net_connect(&socket, allocation.host.c_str(), port.c_str(), MBEDTLS_NET_PROTO_UDP);
        }
        if (result != 0)
        {
            status(report, "relay-dtls-setup", result);
            return false;
        }
        mbedtls_ssl_set_bio(&ssl, this, send_bio, recv_bio, recv_timeout_bio);
        mbedtls_ssl_set_timer_cb(&ssl, &timer, mbedtls_timing_set_delay, mbedtls_timing_get_delay);
        const auto deadline = now_ms() + 12000;
        do
            result = mbedtls_ssl_handshake(&ssl);
        while ((result == MBEDTLS_ERR_SSL_WANT_READ || result == MBEDTLS_ERR_SSL_WANT_WRITE) &&
               !cancelled() && now_ms() < deadline);
        status(report, "relay-dtls-handshake", result);
        return result == 0;
    }

    bool bind(const Allocation& allocation, FILE* report)
    {
        unsigned char bind[295] = {0xda, 0x72, 0, 0, 0, 0, 0, 255};
        bind[5] = static_cast<uint8_t>(allocation.nonce);
        bind[6] = static_cast<uint8_t>(allocation.nonce >> 8);
        std::memcpy(bind + 8, allocation.connection.data(), allocation.connection.size());
        int result = mbedtls_md_hmac(mbedtls_md_info_from_type(MBEDTLS_MD_SHA256), allocation.psk.data(),
                                     allocation.psk.size(), bind, 263, bind + 263);
        if (result != 0)
            return false;
        result = mbedtls_ssl_write(&ssl, bind, sizeof(bind));
        status(report, "relay-bind-written", result);
        if (result != static_cast<int>(sizeof(bind)))
            return false;

        unsigned char response[512];
        result = mbedtls_ssl_read(&ssl, response, sizeof(response));
        const bool bound = relay_frame(response, result, 1, 4);
        if (!report_response(report, "relay-bind-confirmed", bound, result))
            return false;

        unsigned char connect[276] = {0xda, 0x72, 0, 3};
        std::memcpy(connect + 4, client_id.data(), client_id.size());
        connect[20] = 255;
        std::memcpy(connect + 21, allocation.host_connection.data(), allocation.host_connection.size());
        result = mbedtls_ssl_write(&ssl, connect, sizeof(connect));
        if (result == static_cast<int>(sizeof(connect)))
            result = mbedtls_ssl_read(&ssl, response, sizeof(response));
        const bool accepted = relay_frame(response, result, 6, 36) &&
                              std::memcmp(response + 20, client_id.data(), client_id.size()) == 0;
        if (!report_response(report, "relay-route-accepted", accepted, result))
            return false;
        std::memcpy(host_id.data(), response + 4, host_id.size());
        return true;
    }

    bool received_from_host(const unsigned char* message, int count, size_t& payload_size) const
    {
        if (!relay_frame(message, count, 10, relay_header) ||
            std::memcmp(message + 4, host_id.data(), host_id.size()) != 0 ||
            std::memcmp(message + 20, client_id.data(), client_id.size()) != 0)
            return false;
        payload_size = static_cast<size_t>(count - relay_header);
        return payload_size == (static_cast<unsigned>(message[36]) << 8 | message[37]);
    }

    bool handshake(FILE* report)
    {
        utp::Token token;
        unsigned char request[13] = {'U', 'T', 'P', 1, 1};
        if (mbedtls_ctr_drbg_random(&rng, token.data(), token.size()) != 0)
            return false;
        std::memcpy(request + 5, token.data(), token.size());
        if (!datagram(request, sizeof(request)))
            return false;

        unsigned char response[1536];
        bool accepted = false;
        int count = 0;
        for (unsigned attempt = 0; attempt < 4; ++attempt)
        {
            count = mbedtls_ssl_read(&ssl, response, sizeof(response));
            if (count < 0)
                break;
            size_t length = 0;
            if (!received_from_host(response, count, length) || length < sizeof(request))
                continue;
            const auto* body = response + relay_header;
            if (std::memcmp(body, utp_magic, sizeof(utp_magic)) == 0 &&
                body[4] == 2 && std::memcmp(body + 5, token.data(), token.size()) == 0)
            {
                accepted = true;
                break;
            }
        }
        if (!report_response(report, "utp-host-handshake", accepted, count))
            return false;
        utp = std::make_unique<utp::Channel>(token, [this](const unsigned char* bytes, size_t length) {
            return datagram(bytes, length);
        });
        last_host = last_ping = now_ms();
        state = State::Connected;
        return true;
    }

    State pump(unsigned timeout_ms)
    {
        if (state != State::Connected)
            return state;
        const auto now = now_ms();
        if (now - last_host > 12000)
            return state = State::Disconnected;
        if (!utp->tick(now))
            return state = State::Error;
        if (now - last_ping >= 1000)
        {
            unsigned char ping[22] = {0xda, 0x72, 0, 2};
            std::memcpy(ping + 4, client_id.data(), client_id.size());
            ping[20] = 1;
            mbedtls_ssl_write(&ssl, ping, sizeof(ping));
            if (!utp->keep_alive())
                return state = State::Error;
            last_ping = now;
        }

        unsigned char response[1536];
        mbedtls_ssl_conf_read_timeout(&config, std::max(timeout_ms, 1u));
        const int count = mbedtls_ssl_read(&ssl, response, sizeof(response));
        if (count == MBEDTLS_ERR_SSL_TIMEOUT || count == MBEDTLS_ERR_SSL_WANT_READ || count == MBEDTLS_ERR_SSL_WANT_WRITE)
            return state;
        if (count <= 0)
            return state = State::Disconnected;
        size_t payload_size = 0;
        if (!received_from_host(response, count, payload_size))
            return state;
        switch (utp->receive(response + relay_header, payload_size))
        {
            case utp::Input::Disconnected: return state = State::Disconnected;
            case utp::Input::Error: return state = State::Error;
            case utp::Input::Ignored: return state;
            case utp::Input::Accepted:
                last_host = now_ms();
                if (!utp->tick(last_host))
                    return state = State::Error;
                return state;
        }
        return state = State::Error;
    }
};

Link::Link() = default;
Link::~Link() { close(); }

bool Link::open(const Allocation& allocation, FILE* report, const std::atomic<bool>* cancel)
{
    close();
    if (allocation.host.empty() || allocation.port == 0)
        return false;
    auto session = std::make_unique<Impl>();
    session->client_id = allocation.identity;
    session->cancel = cancel;
    if (!session->credentials(allocation, report) || !session->bind(allocation, report) ||
        !session->handshake(report))
        return false;
    impl_ = std::move(session);
    return true;
}

bool Link::send(const unsigned char* data, size_t size, utp::Delivery delivery)
{
    return impl_ && impl_->state == State::Connected && impl_->utp->send(data, size, delivery) && impl_->utp->tick(now_ms());
}

State Link::pump(unsigned timeout_ms)
{
    return impl_ ? impl_->pump(timeout_ms) : State::Disconnected;
}

bool Link::poll(utp::Bytes& message)
{
    return impl_ && impl_->utp->poll(message);
}

void Link::close()
{
    if (!impl_)
        return;
    impl_->cancel = nullptr;
    if (impl_->state == State::Connected)
        impl_->utp->disconnect();
    mbedtls_ssl_close_notify(&impl_->ssl);
    impl_.reset();
}
}
