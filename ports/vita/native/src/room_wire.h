#pragma once

#include <cstddef>
#include <cstdint>
#include <vector>

namespace room_wire
{
inline uint16_t u16(const unsigned char* bytes)
{
    return static_cast<uint16_t>(bytes[0] | (bytes[1] << 8));
}

inline uint32_t u32(const unsigned char* bytes)
{
    return u16(bytes) | (static_cast<uint32_t>(u16(bytes + 2)) << 16);
}

inline bool packed(const unsigned char*& bytes, const unsigned char* end, uint32_t& value)
{
    if (bytes == end)
        return false;
    const auto length = bytes[0] & 7;
    if (length < 1 || length > 5 || end - bytes < length)
        return false;
    if (length == 5)
        value = u32(bytes + 1);
    else
    {
        value = 0;
        for (int index = 0; index < length; ++index)
            value |= static_cast<uint32_t>(bytes[index]) << (8 * index);
        value >>= 3;
    }
    bytes += length;
    return true;
}

class NgoStream
{
public:
    struct Events
    {
        bool approved = false;
        bool scene_sync = false;
        bool disconnected = false;
    };

    bool append(const unsigned char* bytes, size_t count, Events& events)
    {
        constexpr size_t maximum = 256 * 1024;
        if (count > maximum - pending_.size())
            return false;
        pending_.insert(pending_.end(), bytes, bytes + count);

        size_t consumed = 0;
        while (pending_.size() - consumed >= 4)
        {
            const auto* head = pending_.data() + consumed;
            const uint32_t length = u32(head);
            if (length < 16 || length > maximum - 4)
                return false;
            if (pending_.size() - consumed - 4 < length)
                break;
            if (!parse_batch(head + 4, length, events))
                return false;
            consumed += 4 + length;
        }
        pending_.erase(pending_.begin(), pending_.begin() + consumed);
        return true;
    }

private:
    static bool parse_batch(const unsigned char* batch, size_t length, Events& events)
    {
        if (u16(batch) != 0x1160 || u32(batch + 4) != length)
            return false;
        const auto count = u16(batch + 2);
        auto* next = batch + 16;
        const auto* end = batch + length;
        for (unsigned index = 0; index < count; ++index)
        {
            uint32_t type = 0, size = 0;
            if (!packed(next, end, type) || !packed(next, end, size) ||
                size > static_cast<size_t>(end - next))
                return false;
            // Netcode 2.13.3 NetworkMessageTypes and SceneEventType.
            events.approved |= type == 0 && size > 0;
            events.disconnected |= type == 8;
            events.scene_sync |= type == 17 && size > 0 && next[0] == 2;
            next += size;
        }
        return true;
    }

    std::vector<unsigned char> pending_;
};
}
