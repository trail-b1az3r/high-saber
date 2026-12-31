#include "core/http.hpp"

#include <chrono>

#include "libcurl/shared/curl.h"

namespace HighSaber::Http {
    static std::string certificateFile;
    static constexpr size_t MaxAnswer = 128 * 1024 * 1024;

    void Init(std::string certificates) {
        certificateFile = std::move(certificates);
        curl_global_init(CURL_GLOBAL_ALL);
    }

    static size_t Append(char* data, size_t size, size_t count, void* into) {
        auto& body = *static_cast<std::string*>(into);
        if (body.size() + size * count > MaxAnswer) return 0;
        body.append(data, size * count);
        return size * count;
    }

    struct Watch {
        Patience patience;
        curl_off_t sent = 0;
        std::chrono::steady_clock::time_point moved = std::chrono::steady_clock::now();
    };

    /// curl asks this about once a second. Anything but 0 ends the request
    static int StandsStill(void* of, curl_off_t, curl_off_t got, curl_off_t total, curl_off_t sent) {
        auto& watch = *static_cast<Watch*>(of);
        auto now = std::chrono::steady_clock::now();
        if (sent + got != watch.sent) {
            watch.sent = sent + got;
            watch.moved = now;
        }
        return now - watch.moved > std::chrono::seconds(total > 0 && sent >= total ? watch.patience.answer : watch.patience.stalled);
    }

    static Response Send(std::string const& url, std::string const& token, std::string const* body, int timeoutSeconds, char const* type = nullptr, char const* method = nullptr, Watch* watch = nullptr) {
        Response response;
        auto curl = curl_easy_init();
        if (!curl) return response;
        curl_slist* headers = nullptr;
        if (!token.empty()) headers = curl_slist_append(headers, ("Authorization: Bearer " + token).c_str());
        if (body) {
            headers = curl_slist_append(headers, (std::string("Content-Type: ") + type).c_str());
            headers = curl_slist_append(headers, "Expect:");
            curl_easy_setopt(curl, CURLOPT_POST, 1L);
            curl_easy_setopt(curl, CURLOPT_POSTFIELDS, body->data());
            curl_easy_setopt(curl, CURLOPT_POSTFIELDSIZE_LARGE, static_cast<curl_off_t>(body->size()));
        }
        if (watch) {
            curl_easy_setopt(curl, CURLOPT_NOPROGRESS, 0L);
            curl_easy_setopt(curl, CURLOPT_XFERINFOFUNCTION, StandsStill);
            curl_easy_setopt(curl, CURLOPT_XFERINFODATA, watch);
        }
        if (method) curl_easy_setopt(curl, CURLOPT_CUSTOMREQUEST, method);
        curl_easy_setopt(curl, CURLOPT_URL, url.c_str());
        curl_easy_setopt(curl, CURLOPT_PROTOCOLS_STR, "http,https");
        curl_easy_setopt(curl, CURLOPT_HTTPHEADER, headers);
        curl_easy_setopt(curl, CURLOPT_USERAGENT, "HighSaber-Quest");
        curl_easy_setopt(curl, CURLOPT_ACCEPT_ENCODING, "");
        curl_easy_setopt(curl, CURLOPT_NOSIGNAL, 1L);
        curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT, 6L);
        curl_easy_setopt(curl, CURLOPT_TIMEOUT, static_cast<long>(timeoutSeconds));
        if (!certificateFile.empty()) curl_easy_setopt(curl, CURLOPT_CAINFO, certificateFile.c_str());
        curl_easy_setopt(curl, CURLOPT_WRITEFUNCTION, Append);
        curl_easy_setopt(curl, CURLOPT_WRITEDATA, &response.body);
        if (curl_easy_perform(curl) == CURLE_OK) curl_easy_getinfo(curl, CURLINFO_RESPONSE_CODE, &response.status);
        else response.body.clear();
        curl_slist_free_all(headers);
        curl_easy_cleanup(curl);
        return response;
    }

    Response Get(std::string const& url, std::string const& token, int timeoutSeconds) { return Send(url, token, nullptr, timeoutSeconds); }
    Response Post(std::string const& url, std::string const& token, std::string const& body, int timeoutSeconds, char const* type) { return Send(url, token, &body, timeoutSeconds, type); }
    Response Upload(std::string const& url, std::string const& token, std::string const& body, Patience patience) {
        Watch watch{patience};
        return Send(url, token, &body, patience.all, "application/octet-stream", nullptr, &watch);
    }
    Response Download(std::string const& url, Patience patience) {
        Watch watch{patience};
        return Send(url, "", nullptr, patience.all, nullptr, nullptr, &watch);
    }
    Response Do(char const* method, std::string const& url, std::string const& token, int timeoutSeconds) {
        std::string const nothing;
        return Send(url, token, &nothing, timeoutSeconds, "application/octet-stream", method);
    }
}
