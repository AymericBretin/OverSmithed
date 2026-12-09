#include "bindings/marshal.h"
#include "dn2cpp/dn2cpp_http_vita.h"
#include "player/player.h"
#include "scripting/icalls.h"
#include "scripting/il2cpp_api.h"
#include "scripting/managed.h"

#include <curl/curl.h>

#include <algorithm>
#include <atomic>
#include <cctype>
#include <map>
#include <memory>
#include <mutex>
#include <new>
#include <string>
#include <string_view>
#include <thread>
#include <utility>
#include <vector>

extern "C" const unsigned char dn2cpp_ca_bundle_pem[];
extern "C" const unsigned int dn2cpp_ca_bundle_pem_len;

namespace
{
using radical::managed::ManagedSpanWrapper;
using radical::managed::set_out_string;
using radical::managed::to_utf8;
using Bytes = std::vector<unsigned char>;
using Headers = std::map<std::string, std::pair<std::string, std::string>>;

enum RequestResult : int32_t { InProgress, Success, ConnectionError, ProtocolError, DataProcessingError };
enum RequestError : int32_t {
    NoError = 0, Unknown = 2, UnsupportedProtocol = 4, InvalidUrl = 5, ResolveProxy = 6, ResolveHost = 7,
    CannotConnect = 8, HttpError = 10, WriteError = 11, ReadError = 12, OutOfMemory = 13, Timeout = 14,
    SslConnect = 16, Aborted = 17, TooManyRedirects = 18, NoData = 19, SendError = 21, ReceiveError = 22,
    BadCertificate = 23, BadCa = 25, CannotModify = 31, BadHeaderName = 32, BadHeaderValue = 33, InvalidMethod = 36
};

constexpr size_t maximum_download = 8 * 1024 * 1024;
constexpr size_t maximum_upload = 2 * 1024 * 1024;

struct Handler {
    std::mutex mutex;
    Bytes data;
    std::string content_type;
    bool done = false;
};

struct Request {
    std::mutex mutex;
    std::string url;
    std::string method = "GET";
    Headers headers;
    Headers response_headers;
    std::shared_ptr<Handler> upload;
    std::shared_ptr<Handler> download;
    std::atomic<bool> abort{false};
    std::atomic<bool> sent{false};
    std::atomic<RequestResult> result{InProgress};
    std::atomic<RequestError> error{NoError};
    std::atomic<int32_t> status{0};
    int32_t timeout_ms = 0;
    int32_t redirects = 32;
    bool use_continue = true;
};

template<class T> class Handles
{
public:
    intptr_t add(std::shared_ptr<T> item)
    {
        const std::lock_guard<std::mutex> lock(mutex_);
        const auto id = next_++;
        entries_.emplace(id, std::move(item));
        return id;
    }

    std::shared_ptr<T> get(intptr_t id)
    {
        const std::lock_guard<std::mutex> lock(mutex_);
        const auto it = entries_.find(id);
        return it == entries_.end() ? nullptr : it->second;
    }

    void release(intptr_t id)
    {
        const std::lock_guard<std::mutex> lock(mutex_);
        entries_.erase(id);
    }

private:
    std::mutex mutex_;
    std::map<intptr_t, std::shared_ptr<T>> entries_;
    intptr_t next_ = 1;
};

Handles<Request> requests;
Handles<Handler> handlers;

std::string lower(std::string value)
{
    for (char& c : value)
        c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    return value;
}

bool header_token(std::string_view token)
{
    constexpr std::string_view special = "!#$%&'*+-.^_`|~";
    return !token.empty() && std::all_of(token.begin(), token.end(), [&](unsigned char c) {
        return std::isalnum(c) || special.find(c) != std::string_view::npos;
    });
}

bool clean_header(std::string_view text)
{
    return std::none_of(text.begin(), text.end(), [](unsigned char c) {
        return (c < 32 && c != '\t') || c == 127;
    });
}

struct Transfer {
    std::shared_ptr<Request> request;
    Bytes body;
    Headers headers;
    size_t header_bytes = 0;
};

size_t receive_body(char* bytes, size_t size, size_t items, void* userdata) try
{
    auto& transfer = *static_cast<Transfer*>(userdata);
    const size_t count = size * items;
    if (count > maximum_download - transfer.body.size())
        return 0;
    const auto* first = reinterpret_cast<unsigned char*>(bytes);
    transfer.body.insert(transfer.body.end(), first, first + count);
    return count;
}
catch (const std::bad_alloc&) { return 0; }

size_t receive_header(char* bytes, size_t size, size_t items, void* userdata) try
{
    auto& transfer = *static_cast<Transfer*>(userdata);
    const size_t count = size * items;
    if (count > 65536 - transfer.header_bytes)
        return 0;
    transfer.header_bytes += count;
    const std::string_view line(bytes, count);
    if (line.substr(0, 5) == "HTTP/")
    {
        // Only expose the final response after redirects or 100 Continue.
        transfer.headers.clear();
        transfer.body.clear();
        return count;
    }
    const auto colon = line.find(':');
    if (colon == std::string_view::npos)
        return count;
    const auto name = line.substr(0, colon);
    if (!header_token(name))
        return count;
    auto value = line.substr(colon + 1);
    while (!value.empty() && (value.back() == '\r' || value.back() == '\n' || value.back() == ' ' || value.back() == '\t'))
        value.remove_suffix(1);
    while (!value.empty() && (value.front() == ' ' || value.front() == '\t'))
        value.remove_prefix(1);
    const auto key = lower(std::string(name));
    const auto found = transfer.headers.find(key);
    if (found != transfer.headers.end())
    {
        found->second.second += ", ";
        found->second.second.append(value.data(), value.size());
    }
    else
        transfer.headers.emplace(key, std::make_pair(std::string(name), std::string(value)));
    return count;
}
catch (const std::bad_alloc&) { return 0; }

int progress(void* userdata, curl_off_t, curl_off_t, curl_off_t, curl_off_t)
{
    return static_cast<Request*>(userdata)->abort.load(std::memory_order_relaxed) ? 1 : 0;
}

RequestError curl_error(CURLcode error)
{
    switch (error)
    {
        case CURLE_OK: return NoError;
        case CURLE_UNSUPPORTED_PROTOCOL: return UnsupportedProtocol;
        case CURLE_URL_MALFORMAT: return InvalidUrl;
        case CURLE_COULDNT_RESOLVE_PROXY: return ResolveProxy;
        case CURLE_COULDNT_RESOLVE_HOST: return ResolveHost;
        case CURLE_COULDNT_CONNECT: return CannotConnect;
        case CURLE_WRITE_ERROR: return WriteError;
        case CURLE_READ_ERROR: return ReadError;
        case CURLE_OUT_OF_MEMORY: return OutOfMemory;
        case CURLE_OPERATION_TIMEDOUT: return Timeout;
        case CURLE_SSL_CONNECT_ERROR: return SslConnect;
        case CURLE_ABORTED_BY_CALLBACK: return Aborted;
        case CURLE_TOO_MANY_REDIRECTS: return TooManyRedirects;
        case CURLE_GOT_NOTHING: return NoData;
        case CURLE_SEND_ERROR: return SendError;
        case CURLE_RECV_ERROR: return ReceiveError;
        case CURLE_PEER_FAILED_VERIFICATION: return BadCertificate;
        case CURLE_SSL_CACERT_BADFILE: return BadCa;
        default: return Unknown;
    }
}

const char* error_text(int32_t error)
{
    switch (error)
    {
        case NoError: return "";
        case ResolveHost: return "Cannot resolve destination host";
        case CannotConnect: return "Cannot connect to destination host";
        case InvalidUrl: return "Invalid URL";
        case HttpError: return "HTTP request failed";
        case Timeout: return "Request timeout";
        case SslConnect: return "Cannot establish secure connection";
        case Aborted: return "Request aborted";
        case TooManyRedirects: return "Redirect limit exceeded";
        case BadCertificate: case BadCa: return "Certificate validation failed";
        case CannotModify: return "Request already sent";
        case BadHeaderName: case BadHeaderValue: return "Invalid request header";
        case InvalidMethod: return "Invalid request method";
        default: return "Web request I/O failed";
    }
}

bool add_header(curl_slist*& list, const std::string& header)
{
    auto* entry = curl_slist_append(list, header.c_str());
    if (!entry)
        return false;
    list = entry;
    return true;
}

CURLcode perform_curl(Transfer& transfer, long& status)
{
    static std::once_flag initialize;
    static CURLcode initialized = CURLE_FAILED_INIT;
    std::call_once(initialize, [] {
        if (radical::vita_net::initialize() >= 0)
            initialized = curl_global_init(CURL_GLOBAL_DEFAULT);
    });
    if (initialized != CURLE_OK)
        return initialized;
    auto* curl = curl_easy_init();
    if (!curl)
        return CURLE_OUT_OF_MEMORY;
    struct TransferCleanup {
        CURL* curl;
        curl_slist* headers = nullptr;
        ~TransferCleanup() { curl_slist_free_all(headers); curl_easy_cleanup(curl); }
    } cleanup{curl};

    auto& request = *transfer.request;
    for (const auto& header : request.headers)
    {
        if (!add_header(cleanup.headers, header.second.first + ": " + header.second.second))
            return CURLE_OUT_OF_MEMORY;
    }
    if (!request.use_continue && !add_header(cleanup.headers, "Expect:"))
        return CURLE_OUT_OF_MEMORY;

    Bytes outgoing;
    if (request.upload)
    {
        const std::lock_guard<std::mutex> lock(request.upload->mutex);
        if (request.headers.count("content-type") == 0 && !request.upload->content_type.empty() &&
            !add_header(cleanup.headers, "Content-Type: " + request.upload->content_type))
            return CURLE_OUT_OF_MEMORY;
        outgoing = request.upload->data;
    }

    curl_blob ca{const_cast<unsigned char*>(dn2cpp_ca_bundle_pem), dn2cpp_ca_bundle_pem_len, CURL_BLOB_NOCOPY};
    curl_easy_setopt(curl, CURLOPT_CAINFO_BLOB, &ca);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYPEER, 1L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYHOST, 2L);
    curl_easy_setopt(curl, CURLOPT_PROTOCOLS_STR, "http,https");
    curl_easy_setopt(curl, CURLOPT_REDIR_PROTOCOLS_STR, "http,https");
    curl_easy_setopt(curl, CURLOPT_URL, request.url.c_str());
    curl_easy_setopt(curl, CURLOPT_CUSTOMREQUEST, request.method.c_str());
    curl_easy_setopt(curl, CURLOPT_NOSIGNAL, 1L);
    curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT_MS, 12000L);
    curl_easy_setopt(curl, CURLOPT_TIMEOUT_MS, request.timeout_ms > 0 ? static_cast<long>(request.timeout_ms) : 30000L);
    curl_easy_setopt(curl, CURLOPT_FOLLOWLOCATION, request.redirects != 0 ? 1L : 0L);
    curl_easy_setopt(curl, CURLOPT_MAXREDIRS, static_cast<long>(request.redirects));
    curl_easy_setopt(curl, CURLOPT_HTTPHEADER, cleanup.headers);
    curl_easy_setopt(curl, CURLOPT_ACCEPT_ENCODING, "");
    curl_easy_setopt(curl, CURLOPT_HTTP_VERSION, CURL_HTTP_VERSION_1_1);
    curl_easy_setopt(curl, CURLOPT_HEADERFUNCTION, receive_header);
    curl_easy_setopt(curl, CURLOPT_HEADERDATA, &transfer);
    curl_easy_setopt(curl, CURLOPT_WRITEFUNCTION, receive_body);
    curl_easy_setopt(curl, CURLOPT_WRITEDATA, &transfer);
    curl_easy_setopt(curl, CURLOPT_NOPROGRESS, 0L);
    curl_easy_setopt(curl, CURLOPT_XFERINFOFUNCTION, progress);
    curl_easy_setopt(curl, CURLOPT_XFERINFODATA, &request);
    if (request.method == "HEAD")
        curl_easy_setopt(curl, CURLOPT_NOBODY, 1L);
    if (!outgoing.empty() || request.method == "POST" || request.method == "PUT" || request.method == "PATCH")
    {
        curl_easy_setopt(curl, CURLOPT_POSTFIELDS, outgoing.empty() ? "" : reinterpret_cast<const char*>(outgoing.data()));
        curl_easy_setopt(curl, CURLOPT_POSTFIELDSIZE, static_cast<long>(outgoing.size()));
    }
    const auto result = curl_easy_perform(curl);
    curl_easy_getinfo(curl, CURLINFO_RESPONSE_CODE, &status);
    return result;
}

void run_request(const std::shared_ptr<Request>& request, intptr_t op)
{
    Transfer transfer{request, {}, {}, 0};
    long http_status = 0;
    CURLcode result;
    try { result = perform_curl(transfer, http_status); }
    catch (...) { result = CURLE_OUT_OF_MEMORY; }
    auto category = ConnectionError;
    RequestError error = curl_error(result);
    if (result == CURLE_OK)
    {
        category = http_status >= 400 ? ProtocolError : Success;
        error = category == Success ? NoError : HttpError;
    }
    else if (result == CURLE_WRITE_ERROR)
        category = DataProcessingError;
    {
        const std::lock_guard<std::mutex> lock(request->mutex);
        request->response_headers = std::move(transfer.headers);
        if (request->download)
        {
            const std::lock_guard<std::mutex> download_lock(request->download->mutex);
            request->download->data = std::move(transfer.body);
            const auto type = request->response_headers.find("content-type");
            if (type != request->response_headers.end())
                request->download->content_type = type->second.second;
            request->download->done = true;
        }
        request->status = static_cast<int32_t>(http_status);
        request->error = error;
        request->result = category;
    }
    radical::player::complete_async_op(op);
}

std::string header_value(const Headers& headers, const ManagedSpanWrapper* name)
{
    const auto it = headers.find(lower(to_utf8(name)));
    return it != headers.end() ? it->second.second : std::string{};
}

#define REQUEST_ICALL(name, ret, symbol, params, abi) \
    RADICAL_ICALL("UnityEngine.Networking.UnityWebRequest::" name "(" params ")", ret, symbol, abi)
#define DOWNLOAD_ICALL(name, ret, symbol, params, abi) \
    RADICAL_ICALL("UnityEngine.Networking.DownloadHandler::" name "(" params ")", ret, symbol, abi)
#define UPLOAD_ICALL(name, ret, symbol, params, abi) \
    RADICAL_ICALL("UnityEngine.Networking.UploadHandler::" name "(" params ")", ret, symbol, abi)
#define SPAN "UnityEngine.Bindings.ManagedSpanWrapper&"

REQUEST_ICALL("Create", intptr_t, create_request, "", ()) {
    return requests.add(std::make_shared<Request>());
}
REQUEST_ICALL("Release_Injected", void, release_request, "System.IntPtr", (intptr_t id)) {
    if (auto request = requests.get(id)) request->abort = true;
    requests.release(id);
}
REQUEST_ICALL("Abort_Injected", void, abort_request, "System.IntPtr", (intptr_t id)) {
    if (auto request = requests.get(id)) request->abort = true;
}
REQUEST_ICALL("BeginWebRequest_Injected", intptr_t, start_request, "System.IntPtr", (intptr_t id)) {
    auto request = requests.get(id);
    if (!request || request->sent.exchange(true)) return 0;
    const auto op = radical::player::create_pending_async_op();
    try {
        std::thread(run_request, request, op).detach();
    } catch (...) {
        request->result = ConnectionError;
        request->error = Unknown;
        radical::player::complete_async_op(op);
    }
    return op;
}
REQUEST_ICALL("SetUrl_Injected", int32_t, set_url, "System.IntPtr," SPAN, (intptr_t id, ManagedSpanWrapper* url)) {
    auto request = requests.get(id);
    if (!request || request->sent) return CannotModify;
    request->url = to_utf8(url);
    return request->url.empty() ? InvalidUrl : NoError;
}
REQUEST_ICALL("GetUrl_Injected", void, get_url, "System.IntPtr," SPAN, (intptr_t id, ManagedSpanWrapper* output)) {
    auto request = requests.get(id);
    set_out_string(output, request ? request->url : std::string{});
}
REQUEST_ICALL("SetMethod_Injected", int32_t, set_method,
    "System.IntPtr,UnityEngine.Networking.UnityWebRequest/UnityWebRequestMethod", (intptr_t id, int32_t method)) {
    auto request = requests.get(id);
    if (!request || request->sent) return CannotModify;
    constexpr const char* choices[] = {"GET", "POST", "PUT", "HEAD"};
    if (method < 0 || method >= 4) return InvalidMethod;
    request->method = choices[method];
    return NoError;
}
REQUEST_ICALL("GetMethod_Injected", int32_t, get_method, "System.IntPtr", (intptr_t id)) {
    auto request = requests.get(id);
    if (!request || request->method == "GET") return 0;
    if (request->method == "POST") return 1;
    if (request->method == "PUT") return 2;
    return request->method == "HEAD" ? 3 : 4;
}
REQUEST_ICALL("SetCustomMethod_Injected", int32_t, set_custom_method, "System.IntPtr," SPAN,
    (intptr_t id, ManagedSpanWrapper* method)) {
    auto request = requests.get(id);
    if (!request || request->sent) return CannotModify;
    auto value = to_utf8(method);
    if (!header_token(value)) return InvalidMethod;
    request->method = std::move(value);
    return NoError;
}
REQUEST_ICALL("GetCustomMethod_Injected", void, get_custom_method, "System.IntPtr," SPAN,
    (intptr_t id, ManagedSpanWrapper* output)) {
    auto request = requests.get(id);
    set_out_string(output, request ? request->method : std::string{});
}
REQUEST_ICALL("get_isModifiable_Injected", bool, modifiable, "System.IntPtr", (intptr_t id)) {
    auto request = requests.get(id);
    return request && !request->sent;
}
REQUEST_ICALL("IsExecuting_Injected", bool, executing, "System.IntPtr", (intptr_t id)) {
    auto request = requests.get(id);
    return request && request->sent && request->result == InProgress;
}
REQUEST_ICALL("get_responseCode_Injected", int64_t, response_code, "System.IntPtr", (intptr_t id)) {
    auto request = requests.get(id);
    return request ? request->status.load() : 0;
}
REQUEST_ICALL("get_result_Injected", int32_t, request_result, "System.IntPtr", (intptr_t id)) {
    auto request = requests.get(id);
    return request ? request->result.load() : ConnectionError;
}
REQUEST_ICALL("GetError_Injected", int32_t, request_error, "System.IntPtr", (intptr_t id)) {
    auto request = requests.get(id);
    return request ? request->error.load() : Unknown;
}
REQUEST_ICALL("GetWebErrorString_Injected", void, get_error_text,
    "UnityEngine.Networking.UnityWebRequest/UnityWebRequestError," SPAN, (int32_t value, ManagedSpanWrapper* output)) {
    set_out_string(output, error_text(value));
}
REQUEST_ICALL("GetHTTPStatusString_Injected", void, get_status_text, "System.Int64," SPAN,
    (int64_t status, ManagedSpanWrapper* output)) {
    switch (status) {
        case 400: set_out_string(output, "Bad Request"); break;
        case 401: set_out_string(output, "Unauthorized"); break;
        case 403: set_out_string(output, "Forbidden"); break;
        case 404: set_out_string(output, "Not Found"); break;
        case 409: set_out_string(output, "Conflict"); break;
        case 429: set_out_string(output, "Too Many Requests"); break;
        case 500: set_out_string(output, "Internal Server Error"); break;
        case 503: set_out_string(output, "Service Unavailable"); break;
        default: set_out_string(output, "HTTP Error"); break;
    }
}
REQUEST_ICALL("InternalSetRequestHeader_Injected", int32_t, set_request_header, "System.IntPtr," SPAN "," SPAN,
    (intptr_t id, ManagedSpanWrapper* name, ManagedSpanWrapper* value)) {
    auto request = requests.get(id);
    if (!request || request->sent) return CannotModify;
    auto header_name = to_utf8(name);
    auto header_value_text = to_utf8(value);
    if (!header_token(header_name)) return BadHeaderName;
    if (!clean_header(header_value_text)) return BadHeaderValue;
    const auto key = lower(header_name);
    request->headers[key] = {std::move(header_name), std::move(header_value_text)};
    return NoError;
}
REQUEST_ICALL("GetRequestHeader_Injected", void, get_request_header, "System.IntPtr," SPAN "," SPAN,
    (intptr_t id, ManagedSpanWrapper* name, ManagedSpanWrapper* output)) {
    const auto request = requests.get(id);
    set_out_string(output, request ? header_value(request->headers, name) : std::string{});
}
REQUEST_ICALL("GetResponseHeader_Injected", void, get_response_header, "System.IntPtr," SPAN "," SPAN,
    (intptr_t id, ManagedSpanWrapper* name, ManagedSpanWrapper* output)) {
    const auto request = requests.get(id);
    std::string result;
    if (request) {
        const std::lock_guard<std::mutex> lock(request->mutex);
        result = header_value(request->response_headers, name);
    }
    set_out_string(output, result);
}
REQUEST_ICALL("GetResponseHeaderKeys_Injected", Il2CppArray*, get_response_keys, "System.IntPtr", (intptr_t id)) {
    const auto request = requests.get(id);
    if (!request) return nullptr;
    std::vector<std::string> names;
    {
        const std::lock_guard<std::mutex> lock(request->mutex);
        names.reserve(request->response_headers.size());
        for (const auto& header : request->response_headers)
            names.push_back(header.second.first);
    }
    if (names.empty()) return nullptr;
    auto* type = radical::bindings::string_class();
    if (!type) return nullptr;
    auto* array = il2cpp::il2cpp_array_new(type, names.size());
    if (!array) return nullptr;
    auto** slots = static_cast<Il2CppObject**>(radical::managed::array_data(array));
    for (size_t index = 0; index < names.size(); ++index)
        radical::managed::store_ref(reinterpret_cast<Il2CppObject*>(array), slots + index,
            reinterpret_cast<Il2CppObject*>(il2cpp::il2cpp_string_new(names[index].c_str())));
    return array;
}
REQUEST_ICALL("GetTimeoutMsec_Injected", int32_t, get_timeout, "System.IntPtr", (intptr_t id)) {
    const auto request = requests.get(id);
    return request ? request->timeout_ms : 0;
}
REQUEST_ICALL("SetTimeoutMsec_Injected", int32_t, set_timeout, "System.IntPtr,System.Int32",
    (intptr_t id, int32_t milliseconds)) {
    const auto request = requests.get(id);
    if (!request || request->sent) return CannotModify;
    request->timeout_ms = std::max<int32_t>(0, milliseconds);
    return NoError;
}
REQUEST_ICALL("GetRedirectLimit_Injected", int32_t, get_redirect_limit, "System.IntPtr", (intptr_t id)) {
    const auto request = requests.get(id);
    return request ? request->redirects : 0;
}
REQUEST_ICALL("SetRedirectLimitFromScripting_Injected", void, set_redirect_limit, "System.IntPtr,System.Int32",
    (intptr_t id, int32_t limit)) {
    const auto request = requests.get(id);
    if (request && !request->sent) request->redirects = limit;
}
REQUEST_ICALL("get_use100Continue_Injected", bool, get_continue, "System.IntPtr", (intptr_t id)) {
    const auto request = requests.get(id);
    return request && request->use_continue;
}
REQUEST_ICALL("set_use100Continue_Injected", void, set_continue, "System.IntPtr,System.Boolean",
    (intptr_t id, bool value)) {
    const auto request = requests.get(id);
    if (request && !request->sent) request->use_continue = value;
}
REQUEST_ICALL("SetUploadHandler_Injected", int32_t, set_upload_handler, "System.IntPtr,System.IntPtr",
    (intptr_t id, intptr_t handler)) {
    const auto request = requests.get(id);
    if (!request || request->sent) return CannotModify;
    request->upload = handlers.get(handler);
    return NoError;
}
REQUEST_ICALL("SetDownloadHandler_Injected", int32_t, set_download_handler, "System.IntPtr,System.IntPtr",
    (intptr_t id, intptr_t handler)) {
    const auto request = requests.get(id);
    if (!request || request->sent) return CannotModify;
    request->download = handlers.get(handler);
    return NoError;
}

RADICAL_ICALL("UnityEngine.Networking.DownloadHandlerBuffer::Create(UnityEngine.Networking.DownloadHandlerBuffer)",
    intptr_t, create_download, (Il2CppObject*)) {
    return handlers.add(std::make_shared<Handler>());
}
DOWNLOAD_ICALL("ReleaseFromScripting_Injected", void, release_download, "System.IntPtr", (intptr_t id)) {
    handlers.release(id);
}
DOWNLOAD_ICALL("InternalGetByteArray_Injected", unsigned char*, get_download_bytes, "System.IntPtr,System.Int32&",
    (intptr_t id, int32_t* size)) {
    if (size) *size = 0;
    const auto handler = handlers.get(id);
    if (!handler || !size) return nullptr;
    const std::lock_guard<std::mutex> lock(handler->mutex);
    if (!handler->done || handler->data.empty()) return nullptr;
    *size = static_cast<int32_t>(handler->data.size());
    return handler->data.data();
}
DOWNLOAD_ICALL("GetContentType_Injected", void, get_download_type, "System.IntPtr," SPAN,
    (intptr_t id, ManagedSpanWrapper* output)) {
    const auto handler = handlers.get(id);
    std::string result;
    if (handler) {
        const std::lock_guard<std::mutex> lock(handler->mutex);
        result = handler->content_type;
    }
    set_out_string(output, result);
}
DOWNLOAD_ICALL("IsDone_Injected", bool, download_done, "System.IntPtr", (intptr_t id)) {
    const auto handler = handlers.get(id);
    if (!handler) return false;
    const std::lock_guard<std::mutex> lock(handler->mutex);
    return handler->done;
}

RADICAL_ICALL("UnityEngine.Networking.UploadHandlerRaw::Create(UnityEngine.Networking.UploadHandlerRaw,System.Byte*,System.Int32)",
    intptr_t, create_upload, (Il2CppObject*, const unsigned char* data, int32_t size)) {
    if (size < 0 || static_cast<size_t>(size) > maximum_upload || (size != 0 && !data)) return 0;
    auto handler = std::make_shared<Handler>();
    if (size) handler->data.assign(data, data + size);
    handler->content_type = "application/octet-stream";
    return handlers.add(std::move(handler));
}
UPLOAD_ICALL("ReleaseFromScripting_Injected", void, release_upload, "System.IntPtr", (intptr_t id)) {
    handlers.release(id);
}
UPLOAD_ICALL("InternalSetContentType_Injected", void, set_upload_type, "System.IntPtr," SPAN,
    (intptr_t id, ManagedSpanWrapper* content_type)) {
    const auto handler = handlers.get(id);
    auto value = to_utf8(content_type);
    if (!handler || !clean_header(value)) return;
    const std::lock_guard<std::mutex> lock(handler->mutex);
    handler->content_type = std::move(value);
}
UPLOAD_ICALL("InternalGetContentType_Injected", void, get_upload_type, "System.IntPtr," SPAN,
    (intptr_t id, ManagedSpanWrapper* output)) {
    const auto handler = handlers.get(id);
    std::string result;
    if (handler) {
        const std::lock_guard<std::mutex> lock(handler->mutex);
        result = handler->content_type;
    }
    set_out_string(output, result);
}

#undef SPAN
#undef REQUEST_ICALL
#undef DOWNLOAD_ICALL
#undef UPLOAD_ICALL
}
