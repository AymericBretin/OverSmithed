#include "utp_channel.h"

#include "room_wire.h"

#include <algorithm>
#include <utility>

namespace utp
{
namespace
{
constexpr size_t transport_header = 9;
constexpr size_t reliable_header = 16;
constexpr uint8_t data_type = 1;
constexpr uint8_t disconnect_type = 2;
constexpr uint8_t heartbeat_type = 3;
constexpr uint8_t reliable_pipeline = 3;
constexpr size_t window = 64;
constexpr size_t max_chunk = 1100;
constexpr size_t max_pending = 256 * 1024;
constexpr uint64_t resend_ms = 175;

uint64_t read_mask(const unsigned char* bytes)
{
    return room_wire::u32(bytes) | (uint64_t{room_wire::u32(bytes + 4)} << 32);
}

void put(Bytes& output, uint64_t value, unsigned width)
{
    for (unsigned byte = 0; byte < width; ++byte)
        output.push_back(static_cast<unsigned char>(value >> (8 * byte)));
}

bool more_recent(uint16_t sequence, uint16_t previous)
{
    const auto distance = static_cast<uint16_t>(sequence - previous);
    return distance != 0 && distance < 32768;
}
}

Channel::Channel(Token token, Emit emit) : token_(token), emit_(std::move(emit)) {}

Bytes Channel::header(uint8_t type) const
{
    Bytes bytes{type};
    bytes.insert(bytes.end(), token_.begin(), token_.end());
    return bytes;
}

bool Channel::keep_alive() const
{
    const auto bytes = header(heartbeat_type);
    return emit_(bytes.data(), bytes.size());
}

bool Channel::disconnect() const
{
    const auto bytes = header(disconnect_type);
    return emit_(bytes.data(), bytes.size());
}

bool Channel::send(const unsigned char* data, size_t size, Delivery delivery)
{
    if (size == 0 || size > max_pending - 4 || !data)
        return false;
    const auto outgoing_size = size + 4;
    const bool reliable = delivery == Delivery::Reliable || delivery == Delivery::ReliableSequenced ||
                          delivery == Delivery::ReliableFragmentedSequenced;
    if (reliable && outgoing_size > max_pending - reliable_queued_)
        return false;
    Bytes framed;
    framed.reserve(outgoing_size);
    put(framed, size, 4);
    framed.insert(framed.end(), data, data + size);
    if (!reliable)
        return send_fragments(framed, delivery == Delivery::Unreliable ? 1 : 2);

    for (size_t start = 0; start < framed.size(); start += max_chunk)
    {
        const auto length = std::min(max_chunk, framed.size() - start);
        reliable_send_.push_back({send_next_++, Bytes(framed.begin() + start, framed.begin() + start + length), 0, false});
    }
    reliable_queued_ += outgoing_size;
    return true;
}

bool Channel::send_fragments(const Bytes& framed, uint8_t pipeline)
{
    for (size_t start = 0; start < framed.size(); start += max_chunk)
    {
        const auto length = std::min(max_chunk, framed.size() - start);
        auto bytes = header(data_type);
        bytes.push_back(pipeline);
        if (pipeline == 2)
            put(bytes, sequenced_send_++, 2);
        auto fragment = static_cast<uint16_t>(fragment_send_[pipeline - 1]++ & 0x3fffu);
        if (start == 0)
            fragment |= 0x8000u;
        if (start + length == framed.size())
            fragment |= 0x4000u;
        put(bytes, fragment, 2);
        bytes.insert(bytes.end(), framed.begin() + start, framed.begin() + start + length);
        if (!emit_(bytes.data(), bytes.size()))
            return false;
    }
    return true;
}

bool Channel::emit_reliable(const SentPacket* chunk) const
{
    auto bytes = header(data_type);
    bytes.push_back(reliable_pipeline);
    bytes.push_back(chunk ? 0 : 1);
    bytes.push_back(0); // 64-packet window uses a fixed eight-byte ACK mask.
    put(bytes, 0, 2); // ACK processing delay. We send immediately after reading.
    put(bytes, chunk ? chunk->sequence : 0, 2);
    put(bytes, highest_received_, 2);
    put(bytes, ack_bits_, 8);
    if (chunk)
        bytes.insert(bytes.end(), chunk->payload.begin(), chunk->payload.end());
    return emit_(bytes.data(), bytes.size());
}

bool Channel::tick(uint64_t milliseconds)
{
    if (!reliable_send_.empty())
    {
        const auto first = reliable_send_.front().sequence;
        for (auto& pending : reliable_send_)
        {
            if (static_cast<uint16_t>(pending.sequence - first) >= window)
                break;
            if (pending.sent && milliseconds - pending.sent_at < resend_ms)
                continue;
            if (!emit_reliable(&pending))
                return false;
            pending.sent = true;
            pending.sent_at = milliseconds;
            ack_needed_ = false;
        }
    }
    if (ack_needed_)
    {
        if (!emit_reliable(nullptr))
            return false;
        ack_needed_ = false;
    }
    return true;
}

Input Channel::receive(const unsigned char* bytes, size_t count)
{
    if (count < transport_header || !std::equal(token_.begin(), token_.end(), bytes + 1))
        return Input::Ignored;
    if (bytes[0] == disconnect_type)
        return Input::Disconnected;
    if (bytes[0] == heartbeat_type)
        return Input::Accepted;
    if (bytes[0] != data_type || count == transport_header)
        return Input::Ignored;
    const auto pipeline = bytes[transport_header];
    bytes += transport_header + 1;
    count -= transport_header + 1;
    if (pipeline == reliable_pipeline)
        return receive_reliable(bytes, count);
    if (pipeline == 1 || pipeline == 2)
        return receive_fragments(bytes, count, pipeline);
    if (pipeline == 0)
    {
        Bytes frame;
        return read_framed(frame, bytes, count, false) ? Input::Accepted : Input::Error;
    }
    return Input::Ignored;
}

Input Channel::receive_reliable(const unsigned char* bytes, size_t size)
{
    if (size < reliable_header || bytes[0] > 1 || bytes[1] != 0)
        return Input::Error;
    const auto ack = room_wire::u16(bytes + 6);
    const auto ack_mask = read_mask(bytes + 8);
    for (auto pending = reliable_send_.begin(); pending != reliable_send_.end();)
    {
        const auto distance = static_cast<uint16_t>(ack - pending->sequence);
        if (!pending->sent || distance >= window || (ack_mask & (uint64_t{1} << distance)) == 0)
        {
            ++pending;
            continue;
        }
        reliable_queued_ -= pending->payload.size();
        pending = reliable_send_.erase(pending);
    }
    if (bytes[0] == 1)
        return Input::Accepted;
    if (size == reliable_header || size > 1536)
        return Input::Error;
    const auto sequence = room_wire::u16(bytes + 4);
    const auto ahead = static_cast<uint16_t>(sequence - receive_next_);
    ack_needed_ = true; // A duplicate can mean the peer missed our last ACK.
    if (ahead >= window)
        return Input::Accepted;
    if (more_recent(sequence, highest_received_))
    {
        const auto distance = static_cast<uint16_t>(sequence - highest_received_);
        ack_bits_ = distance < window ? (ack_bits_ << distance) : 0;
        highest_received_ = sequence;
    }
    const auto distance = static_cast<uint16_t>(highest_received_ - sequence);
    if (distance >= window)
        return Input::Error;
    ack_bits_ |= uint64_t{1} << distance;
    if (reliable_hold_.find(sequence) == reliable_hold_.end())
        reliable_hold_.emplace(sequence, Bytes(bytes + reliable_header, bytes + size));
    auto next = reliable_hold_.find(receive_next_);
    while (next != reliable_hold_.end())
    {
        const auto& payload = next->second;
        if (!read_framed(reliable_frame_, payload.data(), payload.size(), true))
            return Input::Error;
        reliable_hold_.erase(next);
        next = reliable_hold_.find(++receive_next_);
    }
    return Input::Accepted;
}

Input Channel::receive_fragments(const unsigned char* bytes, size_t size, uint8_t pipeline)
{
    if (size < (pipeline == 2 ? 4u : 2u))
        return Input::Error;
    if (pipeline == 2)
    {
        const auto sequence = room_wire::u16(bytes);
        if (sequenced_seen_ && !more_recent(sequence, sequenced_in_))
            return Input::Ignored;
        sequenced_in_ = sequence;
        sequenced_seen_ = true;
        bytes += 2;
        size -= 2;
    }
    auto& state = unreliable_frames_[pipeline - 1];
    const auto flags = room_wire::u16(bytes);
    const auto sequence = static_cast<uint16_t>(flags & 0x3fffu);
    if (flags & 0x8000u)
    {
        state.ongoing.clear();
        state.expected = sequence;
        state.assembling = true;
    }
    if (!state.assembling || sequence != state.expected)
    {
        state.ongoing.clear();
        state.assembling = false;
        return Input::Ignored;
    }
    state.expected = static_cast<uint16_t>((sequence + 1) & 0x3fffu);
    if (size - 2 > max_pending - state.ongoing.size())
        return Input::Error;
    state.ongoing.insert(state.ongoing.end(), bytes + 2, bytes + size);
    if (flags & 0x4000u)
    {
        Bytes frame;
        const auto result = read_framed(frame, state.ongoing.data(), state.ongoing.size(), false);
        state.ongoing.clear();
        state.assembling = false;
        return result ? Input::Accepted : Input::Error;
    }
    return Input::Accepted;
}

bool Channel::read_framed(Bytes& pending, const unsigned char* data, size_t size, bool partial)
{
    if (size > max_pending - pending.size())
        return false;
    if (size != 0)
        pending.insert(pending.end(), data, data + size);
    size_t offset = 0;
    while (pending.size() - offset >= 4)
    {
        const auto size = room_wire::u32(pending.data() + offset);
        if (size == 0 || size > max_pending - 4)
            return false;
        if (size > pending.size() - offset - 4)
            break;
        if (size > max_pending - completed_bytes_ || completed_.size() == 512)
            return false;
        const auto start = pending.begin() + offset + 4;
        completed_.emplace_back(start, start + size);
        completed_bytes_ += size;
        offset += 4 + size;
    }
    pending.erase(pending.begin(), pending.begin() + offset);
    return partial || pending.empty();
}

bool Channel::poll(Bytes& message)
{
    if (completed_.empty())
        return false;
    completed_bytes_ -= completed_.front().size();
    message = std::move(completed_.front());
    completed_.pop_front();
    return true;
}
}
