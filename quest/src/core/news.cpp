#include "core/news.hpp"

#include <algorithm>
#include <cctype>
#include <ctime>

namespace HighSaber::News {
    /// Farther right, the panel would be behind the player's back
    static constexpr float Farthest = 170;

    State StateOf(NewsItem const& event, int64_t now) { return now < event.starts ? State::Soon : now < event.ends ? State::On : State::Over; }

    std::string Span(int64_t seconds) {
        auto say = [](int64_t count, char const* unit) { return std::to_string(count) + " " + unit + (count == 1 ? "" : "s"); };
        if (seconds >= 86400) return say(seconds / 86400, "day");
        if (seconds >= 3600) return say(seconds / 3600, "hour");
        return say(std::max<int64_t>(1, seconds / 60), "minute");
    }

    static std::string Moment(int64_t at, bool clock) {
        std::time_t const time = at;
        std::tm local{};
        localtime_r(&time, &local);
        char day[32], hour[16];
        std::strftime(day, sizeof day, "%A", &local);
        std::string text = std::string(day) + " " + std::to_string(local.tm_mday);
        std::strftime(day, sizeof day, " %B", &local);
        text += day;
        if (!clock) return text;
        std::strftime(hour, sizeof hour, ":%M %p", &local);
        return text + ", " + std::to_string((local.tm_hour + 11) % 12 + 1) + hour;
    }

    std::string Deadline(NewsItem const& item, int64_t now) {
        if (!item.IsEvent()) return Moment(item.at, false);
        switch (StateOf(item, now)) {
            case State::Soon: return "Starts " + Moment(item.starts, true) + " (in " + Span(item.starts - now) + ")\nDeadline " + Moment(item.ends, true);
            case State::On: return "Deadline " + Moment(item.ends, true) + " (in " + Span(item.ends - now) + ")";
            default: return "Ended " + Moment(item.ends, true);
        }
    }

    std::string PlaylistFile(std::string const& event) {
        std::string name;
        for (unsigned char c : event.substr(0, 60)) name.push_back(std::isalnum(c) || c == '-' ? static_cast<char>(c) : '_');
        return "HighSaber_" + name + ".bplist";
    }

    float LeftEdge(std::vector<Area> const& beside, std::vector<Area> const& others, float width, float half, float gap) {
        float start = -width / 2;
        if (!beside.empty()) start = std::max_element(beside.begin(), beside.end(), [](Area const& a, Area const& b) { return a.right < b.right; })->right + gap;
        float left = start;
        // Each step passes the right end of one of them, so this ends
        for (bool moved = true; moved;) {
            moved = false;
            for (auto const& area : others) {
                if (area.top <= -half || area.bottom >= half || area.right + gap <= left || area.left >= left + width) continue;
                left = area.right + gap;
                moved = true;
            }
        }
        return left > Farthest ? start : left;
    }
}
