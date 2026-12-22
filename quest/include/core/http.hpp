#pragma once
#include <string>

namespace HighSaber::Http {
    struct Response {
        /// 0 when no answer came
        long status = 0;
        std::string body;
        bool Ok() const { return status >= 200 && status < 300; }
    };

    /// The file with the certificates to trust for https addresses. Call once, before the first request.
    void Init(std::string certificates);
    /// Blocks. Not for the main thread.
    Response Get(std::string const& url, std::string const& token = "", int timeoutSeconds = 15);
    Response Post(std::string const& url, std::string const& token = "", std::string const& body = "", int timeoutSeconds = 120, char const* type = "application/octet-stream");
    /// PUT or DELETE, without a body
    Response Do(char const* method, std::string const& url, std::string const& token, int timeoutSeconds = 15);
}
