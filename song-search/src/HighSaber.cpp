#include "HighSaber.hpp"

#include <atomic>
#include <chrono>
#include <fstream>
#include <mutex>
#include <shared_mutex>
#include <sstream>
#include <thread>
#include <unordered_map>

#include "bsml/shared/BSML/MainThreadScheduler.hpp"
#include "DataHolder.hpp"
#include "logging.hpp"
#include "main.hpp"
#include "Util/TextUtil.hpp"
#include "web-utils/shared/WebUtils.hpp"

namespace BetterSongSearch::HighSaber {
    using SongDetailsCache::MapCharacteristic, SongDetailsCache::MapDifficulty;

    struct Ranked {
        MapCharacteristic mode;
        MapDifficulty difficulty;
        float stars;
    };
    using List = std::unordered_map<std::string, std::vector<Ranked>>;

    static constexpr char const* DefaultAddress = "https://highsaber.ing";
    /// Where the same server was before
    static constexpr char const* FormerAddress = "https://pep-wobbly-vivacious.ngrok-free.dev";
    static constexpr auto Again = std::chrono::minutes(5);

    static std::shared_mutex mutex;
    static List list;
    static std::string text;  // What the list was read from
    static std::atomic_bool busy = false;
    static std::chrono::steady_clock::time_point asked;  // Only touched while busy

    static std::optional<MapDifficulty> DifficultyOf(std::string const& name) {
        static std::unordered_map<std::string, MapDifficulty> const names = {
            {"Easy", MapDifficulty::Easy},
            {"Normal", MapDifficulty::Normal},
            {"Hard", MapDifficulty::Hard},
            {"Expert", MapDifficulty::Expert},
            {"ExpertPlus", MapDifficulty::ExpertPlus}
        };
        auto found = names.find(name);
        return found == names.end() ? std::nullopt : std::optional(found->second);
    }

    static MapCharacteristic ModeOf(std::string const& name) {
        static std::unordered_map<std::string, MapCharacteristic> const names = {
            {"Standard", MapCharacteristic::Standard},
            {"OneSaber", MapCharacteristic::OneSaber},
            {"NoArrows", MapCharacteristic::NoArrows},
            {"90Degree", MapCharacteristic::NinetyDegree},
            {"360Degree", MapCharacteristic::ThreeSixtyDegree},
            {"Lightshow", MapCharacteristic::LightShow},
            {"Lawless", MapCharacteristic::Lawless}
        };
        auto found = names.find(name);
        return found == names.end() ? MapCharacteristic::Custom : found->second;
    }

    /// One difficulty a line: hash, difficulty, stars, mode. Anything else, such as an error page, gives an empty list.
    static List Read(std::string const& from) {
        List read;
        std::istringstream lines(from);
        for (std::string line; std::getline(lines, line);) {
            std::istringstream parts(line);
            std::string hash, name, mode;
            float stars;
            if (!(parts >> hash >> name >> stars) || !std::getline(parts >> std::ws, mode) || hash.size() != 40) {
                continue;
            }
            if (auto difficulty = DifficultyOf(name)) {
                read[Util::toLower(hash)].push_back({ModeOf(mode), *difficulty, stars});
            }
        }
        return read;
    }

    /// False when it holds nothing, or nothing new
    static bool Take(std::string from) {
        if (from == text) {
            return false;
        }
        auto read = Read(from);
        if (read.empty()) {
            return false;
        }
        INFO("{} maps are ranked on HighSaber", read.size());
        std::unique_lock lock(mutex);
        list = std::move(read);
        text = std::move(from);
        return true;
    }

    static std::string ReadFile(std::string const& path) {
        std::ifstream file(path, std::ios::binary);
        return {std::istreambuf_iterator<char>(file), {}};
    }

    struct Server { std::string address, token; };

    /// The server the HighSaber mod is linked to, and its key
    static Server Linked() {
        rapidjson::Document config;
        config.Parse(ReadFile(fmt::format(CONFIG_PATH_FORMAT, modloader::get_application_id()) + "HighSaber.json").c_str());
        std::string address, token;
        if (!config.HasParseError() && config.IsObject()) {
            auto found = config.FindMember("Server address");
            if (found != config.MemberEnd() && found->value.IsString()) {
                address = found->value.GetString();
            }
            found = config.FindMember("Headset key");
            if (found != config.MemberEnd() && found->value.IsString()) {
                token = found->value.GetString();
            }
        }
        while (address.ends_with('/')) {
            address.pop_back();
        }
        return {address.empty() || address == FormerAddress ? DefaultAddress : address, token};
    }

    /// Searches again when the player is looking at the maps of the list that just changed
    static void SearchAgain() {
        if (dataHolder.filterOptions.getRankedType() != FilterTypes::RankedFilter::HighSaberRanked) {
            return;
        }
        for (int i = 0; i < 100 && dataHolder.searchInProgress; i++) {
            std::this_thread::sleep_for(std::chrono::milliseconds(100));
        }
        BSML::MainThreadScheduler::Schedule([] {
            dataHolder.forceReload = true;
            dataHolder.Search();
        });
    }

    void Refresh() {
        if (busy.exchange(true)) {
            return;
        }
        auto now = std::chrono::steady_clock::now();
        if (asked.time_since_epoch().count() != 0 && now - asked < Again) {
            busy = false;
            return;
        }
        asked = now;
        std::thread([] {
            try {
                auto path = getDataDir(modInfo) + "/HighSaberRanked.txt";
                bool changed = text.empty() && Take(ReadFile(path));
                if (changed) {
                    SearchAgain();
                }
                auto response = WebUtils::Get<WebUtils::StringResponse>(WebUtils::URLOptions(Linked().address + "/api/ranked", std::nullopt, 30));
                if (response.httpCode != 200 || !response.responseData) {
                    WARNING("The HighSaber server gave no list: HTTP {}, curl {}", response.httpCode, response.curlStatus);
                } else if (Take(*response.responseData)) {
                    std::ofstream(path, std::ios::binary) << text;
                    SearchAgain();
                }
            } catch (std::exception const& e) {
                ERROR("The HighSaber list could not be updated: {}", e.what());
            }
            busy = false;
        }).detach();
    }

    /// What the server says is wrong
    static std::string ErrorIn(std::string const& answer) {
        rapidjson::Document read;
        read.Parse(answer.c_str());
        if (read.HasParseError() || !read.IsObject()) {
            return "";
        }
        auto found = read.FindMember("error");
        return found != read.MemberEnd() && found->value.IsString() ? found->value.GetString() : "";
    }

    static Asked SendRequest(std::string const& hash) {
        auto [address, token] = Linked();
        Asked const notLinked{"Not linked", "Link this headset to your HighSaber account first, in the HighSaber mod", true};
        if (token.empty()) {
            return notLinked;
        }
        std::string body = "{\"hash\":\"" + hash + "\"}";
        WebUtils::URLOptions options(address + "/api/requests", std::nullopt, 20);
        options.headers = {{"Authorization", "Bearer " + token}, {"Content-Type", "application/json"}};
        auto response = WebUtils::Post<WebUtils::StringResponse>(options, std::span(reinterpret_cast<uint8_t const*>(body.data()), body.size()));
        auto why = ErrorIn(response.responseData.value_or(""));
        auto has = [&why](char const* part) { return why.find(part) != std::string::npos; };
        switch (response.httpCode) {
            case 200:
                return {"Requested", "You asked for this map to be ranked. A rank admin decides"};
            case 401:
                return notLinked;
            case 403:
                return {"Not passed", why, true};
            case 404:
                return {"Not found", why};
            case 409:
                return {has("already ranked") ? "Ranked" : has("declined") ? "Declined" : has("breaks") ? "Not allowed" : "Requested", why};
            case 429:
                return {"Not now", why, true};
            default:
                WARNING("The request was not taken: HTTP {}, curl {}", response.httpCode, response.curlStatus);
                return {"Try again", "The HighSaber server gave no answer", true};
        }
    }

    void Request(std::string hash, std::function<void(Asked)> done) {
        std::thread([hash = std::move(hash), done = std::move(done)] {
            Asked answer{"Try again", "The request could not be sent", true};
            try {
                answer = SendRequest(hash);
            } catch (std::exception const& e) {
                ERROR("The request could not be sent: {}", e.what());
            }
            BSML::MainThreadScheduler::Schedule([answer, done] { done(answer); });
        }).detach();
    }

    bool IsRanked(SongDetailsCache::Song const* song) {
        auto hash = Util::toLower(song->hash());
        std::shared_lock lock(mutex);
        return list.contains(hash);
    }

    std::optional<float> Stars(SongDetailsCache::SongDifficulty const* diff) {
        auto hash = Util::toLower(diff->song().hash());
        std::shared_lock lock(mutex);
        auto found = list.find(hash);
        if (found != list.end()) {
            for (auto const& ranked : found->second) {
                if (ranked.mode == diff->characteristic && ranked.difficulty == diff->difficulty) {
                    return ranked.stars;
                }
            }
        }
        return std::nullopt;
    }
}  // namespace BetterSongSearch::HighSaber
