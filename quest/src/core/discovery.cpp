#include <arpa/inet.h>
#include <ifaddrs.h>
#include <net/if.h>
#include <poll.h>
#include <sys/socket.h>
#include <unistd.h>

#include <charconv>
#include <chrono>
#include <string_view>

#include "core/client.hpp"

namespace HighSaber {
    std::string Discover(int waitMs, int port) {
        int fd = socket(AF_INET, SOCK_DGRAM | SOCK_CLOEXEC, 0);
        if (fd < 0) return "";
        int on = 1;
        setsockopt(fd, SOL_SOCKET, SO_BROADCAST, &on, sizeof on);

        std::vector<in_addr_t> targets{INADDR_BROADCAST};
        ifaddrs* interfaces = nullptr;
        if (getifaddrs(&interfaces) == 0) {
            for (auto i = interfaces; i; i = i->ifa_next) {
                if (i->ifa_addr && i->ifa_addr->sa_family == AF_INET && (i->ifa_flags & IFF_BROADCAST) && i->ifa_broadaddr)
                    targets.push_back(reinterpret_cast<sockaddr_in*>(i->ifa_broadaddr)->sin_addr.s_addr);
            }
            freeifaddrs(interfaces);
        }

        static constexpr std::string_view ask = "HIGHSABER?", reply = "HIGHSABER! ";
        std::string found;
        auto until = std::chrono::steady_clock::now() + std::chrono::milliseconds(waitMs);
        // Asked again now and then: Wi-Fi drops broadcasts
        while (found.empty() && std::chrono::steady_clock::now() < until) {
            for (auto target : targets) {
                sockaddr_in to{};
                to.sin_family = AF_INET;
                to.sin_port = htons(port);
                to.sin_addr.s_addr = target;
                sendto(fd, ask.data(), ask.size(), 0, reinterpret_cast<sockaddr*>(&to), sizeof to);
            }
            pollfd waiting{fd, POLLIN, 0};
            if (poll(&waiting, 1, 400) <= 0) continue;
            char buffer[64];
            sockaddr_in from{};
            socklen_t length = sizeof from;
            auto size = recvfrom(fd, buffer, sizeof buffer, 0, reinterpret_cast<sockaddr*>(&from), &length);
            if (size <= 0) continue;
            std::string_view text(buffer, size);
            if (!text.starts_with(reply)) continue;
            int http = 0;
            std::from_chars(text.data() + reply.size(), text.data() + text.size(), http);
            char ip[INET_ADDRSTRLEN];
            if (http > 0 && http < 65536 && inet_ntop(AF_INET, &from.sin_addr, ip, sizeof ip)) found = "http://" + std::string(ip) + ":" + std::to_string(http);
        }
        close(fd);
        return found;
    }
}
