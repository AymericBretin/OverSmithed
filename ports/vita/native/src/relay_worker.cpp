#include "relay_worker.h"

#include <psp2/kernel/threadmgr.h>

#include <atomic>
#include <cstring>
#include <deque>
#include <utility>

namespace relay
{
namespace
{
constexpr size_t max_queued_bytes = 256 * 1024;
constexpr size_t max_queued_packets = 512;

class Guard
{
public:
    explicit Guard(SceUID id) : id_(id) { sceKernelLockMutex(id_, 1, nullptr); }
    ~Guard() { sceKernelUnlockMutex(id_, 1); }
    Guard(const Guard&) = delete;
    Guard& operator=(const Guard&) = delete;

private:
    SceUID id_;
};
}

struct Worker::Impl
{
    struct Sent
    {
        utp::Bytes bytes;
        utp::Delivery delivery;
    };

    struct Received
    {
        Event event;
        utp::Bytes bytes;
    };

    Allocation allocation;
    FILE* report = nullptr;
    SceUID thread = -1;
    SceUID mutex = -1;
    std::atomic<bool> stop{false};
    std::atomic<bool> connected{false};
    std::atomic<bool> failed{false};
    size_t queued_in = 0, queued_out = 0;
    std::deque<Sent> sends;
    std::deque<Received> events;

    ~Impl()
    {
        if (thread >= 0)
            sceKernelDeleteThread(thread);
        if (mutex >= 0)
            sceKernelDeleteMutex(mutex);
    }

    bool post(Event event, utp::Bytes data = {})
    {
        const Guard guard(mutex);
        if (data.size() > max_queued_bytes - queued_in || events.size() == max_queued_packets)
            return false;
        queued_in += data.size();
        events.push_back({event, std::move(data)});
        return true;
    }

    bool get_send(Sent& outgoing)
    {
        const Guard guard(mutex);
        if (sends.empty())
            return false;
        outgoing = std::move(sends.front());
        queued_out -= outgoing.bytes.size();
        sends.pop_front();
        return true;
    }

    bool send_data(Link& link)
    {
        Sent packet;
        while (get_send(packet))
        {
            if (stop.load(std::memory_order_relaxed))
                return true;
            if (!link.send(packet.bytes.data(), packet.bytes.size(), packet.delivery))
                return false;
        }
        return true;
    }

    void run()
    {
        Link link;
        if (!link.open(allocation, report, &stop))
        {
            if (!stop.load(std::memory_order_relaxed))
                failed = true;
            return;
        }
        connected = true;
        post(Event::Connected);
        State status = State::Connected;
        while (!stop.load(std::memory_order_relaxed))
        {
            if (!send_data(link))
            {
                status = State::Error;
                break;
            }
            status = link.pump(12);
            utp::Bytes batch;
            while (status == State::Connected && link.poll(batch))
            {
                if (!post(Event::Data, std::move(batch)))
                    status = State::Error;
            }
            if (status != State::Connected)
                break;
        }
        connected = false;
        if (!stop.load(std::memory_order_relaxed) &&
            !post(status == State::Error ? Event::Failure : Event::Disconnected))
            failed = true;
    }

    static int entry(SceSize size, void* data)
    {
        if (size == sizeof(Impl*) && data)
            (*static_cast<Impl**>(data))->run();
        return 0;
    }
};

Worker::Worker() = default;
Worker::~Worker() { close(); }

bool Worker::start(const Allocation& allocation, FILE* report)
{
    if (impl_ || allocation.host.empty() || allocation.port == 0)
        return false;
    auto value = std::make_unique<Impl>();
    value->allocation = allocation;
    value->report = report;
    value->mutex = sceKernelCreateMutex("relay_transport_queue", 0, 0, nullptr);
    if (value->mutex < 0)
        return false;
    value->thread = sceKernelCreateThread("relay_transport_io", Impl::entry, 0x10000100, 0x16000, 0, 0, nullptr);
    if (value->thread < 0)
        return false;
    auto* worker = value.get();
    const auto result = sceKernelStartThread(worker->thread, sizeof(worker), &worker);
    if (result < 0)
        return false;
    impl_ = std::move(value);
    return true;
}

bool Worker::send(const unsigned char* bytes, size_t size, utp::Delivery delivery)
{
    if (!impl_ || !impl_->connected || size == 0 || size > max_queued_bytes - 4 || !bytes)
        return false;
    const Guard guard(impl_->mutex);
    if (size > max_queued_bytes - impl_->queued_out || impl_->sends.size() == max_queued_packets)
        return false;
    impl_->sends.push_back({utp::Bytes(bytes, bytes + size), delivery});
    impl_->queued_out += size;
    return true;
}

Event Worker::poll(unsigned char* destination, size_t capacity, size_t& size)
{
    size = 0;
    if (!impl_)
        return Event::Idle;
    const Guard guard(impl_->mutex);
    if (impl_->events.empty())
        return impl_->failed.exchange(false) ? Event::Failure : Event::Idle;
    const auto& next = impl_->events.front();
    size = next.bytes.size();
    if (size > capacity || (size != 0 && !destination))
        return Event::BufferTooSmall;
    if (size != 0)
        std::memcpy(destination, next.bytes.data(), size);
    const auto event = next.event;
    impl_->queued_in -= size;
    impl_->events.pop_front();
    return event;
}

void Worker::close()
{
    if (!impl_)
        return;
    impl_->stop = true;
    sceKernelWaitThreadEnd(impl_->thread, nullptr, nullptr);
    impl_.reset();
}
}
