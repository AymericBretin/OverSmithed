#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <deque>
#include <functional>
#include <map>
#include <vector>

namespace utp
{
using Bytes = std::vector<unsigned char>;
using Token = std::array<unsigned char, 8>;

enum class Delivery : uint8_t
{
    Unreliable = 0, UnreliableSequenced = 1, Reliable = 2, ReliableSequenced = 3, ReliableFragmentedSequenced = 4
};

enum class Input { Ignored, Accepted, Disconnected, Error };

class Channel
{
public:
    using Emit = std::function<bool(const unsigned char*, size_t)>;

    explicit Channel(Token token, Emit emit);
    bool send(const unsigned char* data, size_t size, Delivery delivery);
    Input receive(const unsigned char* bytes, size_t count);
    bool tick(uint64_t milliseconds);
    bool poll(Bytes& message);
    bool keep_alive() const;
    bool disconnect() const;

private:
    struct SentPacket
    {
        uint16_t sequence = 0;
        Bytes payload;
        uint64_t sent_at = 0;
        bool sent = false;
    };

    struct Fragments
    {
        Bytes ongoing;
        uint16_t expected = 0;
        bool assembling = false;
    };

    bool emit_reliable(const SentPacket* chunk) const;
    Input receive_reliable(const unsigned char* bytes, size_t size);
    Input receive_fragments(const unsigned char* bytes, size_t size, uint8_t pipeline);
    bool send_fragments(const Bytes& framed, uint8_t pipeline);
    bool read_framed(Bytes& pending, const unsigned char* data, size_t size, bool partial);
    Bytes header(uint8_t type) const;

    Token token_;
    Emit emit_;
    std::deque<SentPacket> reliable_send_;
    std::map<uint16_t, Bytes> reliable_hold_;
    std::deque<Bytes> completed_;
    Bytes reliable_frame_;
    std::array<Fragments, 2> unreliable_frames_;
    std::array<uint16_t, 2> fragment_send_{};
    uint16_t sequenced_send_ = 0;
    uint16_t sequenced_in_ = 0;
    bool sequenced_seen_ = false;
    size_t reliable_queued_ = 0;
    size_t completed_bytes_ = 0;
    uint16_t send_next_ = 0;
    uint16_t receive_next_ = 0;
    uint16_t highest_received_ = UINT16_MAX;
    uint64_t ack_bits_ = 0;
    bool ack_needed_ = false;
};
}
