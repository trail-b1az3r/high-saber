#include "ui/format.hpp"

#include <algorithm>
#include <cmath>
#include <ctime>

#ifdef BEAT_SABER_1_45_3
#include "GlobalNamespace/BeatmapCharacteristicExtensions.hpp"
#else
#include "GlobalNamespace/BeatmapCharacteristicSO.hpp"
#endif

namespace HighSaber {
    std::string MapHash(GlobalNamespace::BeatmapKey const& key) {
        static constexpr std::string_view prefix = "custom_level_";
        if (!key.levelId) return "";
#ifndef BEAT_SABER_1_45_3
        if (!key.beatmapCharacteristic) return "";
#endif
        auto id = static_cast<std::string>(key.levelId);
        // Songs from the game have no hash: their name stands for them
        if (!id.starts_with(prefix)) {
            if (id.size() > 100) return "";
            for (char& c : id) if (!std::isalnum(static_cast<unsigned char>(c)) && c != '_' && c != '-') c = '_';
            return id;
        }
        id = id.substr(prefix.size());
        return id.size() == 40 && std::all_of(id.begin(), id.end(), [](unsigned char c) { return std::isxdigit(c); }) ? id : "";
    }

    std::string DifficultyName(GlobalNamespace::BeatmapDifficulty difficulty) {
        static constexpr char const* names[] = {"Easy", "Normal", "Hard", "Expert", "ExpertPlus"};
        int index = difficulty.value__;
        return index >= 0 && index < 5 ? names[index] : "";
    }

#ifdef BEAT_SABER_1_45_3
    std::string ModeName(GlobalNamespace::BeatmapKey const& key) { return static_cast<std::string>(GlobalNamespace::BeatmapCharacteristicExtensions::SerializedName(key.characteristic)); }
#else
    std::string ModeName(GlobalNamespace::BeatmapKey const& key) { return static_cast<std::string>(UnityW(key.beatmapCharacteristic)->serializedName); }
#endif

    namespace Format {
        std::string Plain(std::string const& text, size_t longest) {
            std::string out;
            size_t letters = 0;
            for (char c : text) {
                bool starts = (static_cast<unsigned char>(c) & 0xC0) != 0x80;
                if (starts && ++letters > longest) return out + "…";
                if (c == '<') out += "‹";
                else if (c == '>') out += "›";
                else out += c;
            }
            return out;
        }

        std::string Accuracy(double accuracy) {
            // From BeatLeader's colours: pale at low accuracy, red near 100%
            float t = std::pow(std::clamp(accuracy, 0.0, 1.0), 14.0);
            auto mix = [&](float a, float b) { return static_cast<int>((a + (b - a) * t) * 255); };
            return fmt::format("<color=#{:02X}{:02X}{:02X}>{:.2f}<size=70%>%</size></color>", mix(0.93f, 1), mix(1, 0.39f), mix(0.62f, 0.28f), accuracy * 100);
        }
        std::string Pp(double pp) { return fmt::format("<color=#C08BFF>{:.2f}<size=70%>pp</size></color>", pp); }
        std::string StarRating(Stars const& stars) {
            auto text = fmt::format("{:.2f}★", stars.stars);
            if (stars.modifiers.empty()) return text;
            auto names = stars.modifiers;
            std::replace(names.begin(), names.end(), ',', ' ');
            return text + " <size=80%><color=#8CFFFF>" + names + "</color></size>";
        }
        std::string Clans(std::vector<HighSaber::ClanTag> const& clans, size_t most) {
            std::string out;
            for (size_t i = 0; i < std::min(most, clans.size()); i++) out += fmt::format("<color={}>{}</color> ", clans[i].color, Plain(clans[i].tag, 4));
            return out;
        }
        std::string Modifiers(std::vector<std::pair<std::string, double>> const& modifiers) {
            std::string out;
            for (auto& [name, share] : modifiers) out += fmt::format("{}<color=#B0A8D6>{}</color> +{:.0f}%", out.empty() ? "" : "   ", Plain(name, 4), share * 100);
            return out;
        }
        std::string Number(int value) {
            auto text = std::to_string(value);
            for (int at = static_cast<int>(text.size()) - 3; at > (value < 0 ? 1 : 0); at -= 3) text.insert(at, " ");
            return text;
        }
        std::string Ago(int64_t then) {
            int64_t past = std::max<int64_t>(0, std::time(nullptr) - then);
            auto say = [](int64_t count, char const* unit) { return fmt::format("{} {}{} ago", count, unit, count == 1 ? "" : "s"); };
            if (past < 60) return "just now";
            if (past < 3600) return say(past / 60, "minute");
            if (past < 86400) return say(past / 3600, "hour");
            if (past < 86400 * 30) return say(past / 86400, "day");
            if (past < 86400 * 365) return say(past / (86400 * 30), "month");
            return say(past / (86400 * 365), "year");
        }
        std::string Date(int64_t unixSeconds) {
            static constexpr std::array<char const*, 12> Months{"January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"};
            std::time_t at = unixSeconds;
            std::tm day{};
            localtime_r(&at, &day);
            return fmt::format("{} {}, {}", Months[static_cast<size_t>(day.tm_mon)], day.tm_mday, day.tm_year + 1900);
        }
        std::string Clock(double seconds) {
            int whole = std::max(0, static_cast<int>(seconds));
            return fmt::format("{}:{:02}", whole / 60, whole % 60);
        }
        std::string Marks(Score const& score) {
            auto marks = std::string(score.fullCombo ? "FC" : "");
            if (!score.modifiers.empty()) marks += (marks.empty() ? "" : ",") + Plain(score.modifiers);
            return marks;
        }

        std::string Ending(Score const& score) {
            if (!score.failed) return "";
            auto how = score.ending == "quit" ? "Quit" : score.ending == "restart" ? "Restarted" : score.ending == "lower" ? "Cleared" : "Failed";
            return score.reached > 0 && score.reached < 1 ? fmt::format("{} at {:.0f}%", how, score.reached * 100) : how;
        }
    }
}
