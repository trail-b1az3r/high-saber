#include "core/client.hpp"

#include <algorithm>
#include <cctype>

#include "beatsaber-hook/shared/rapidjson/include/rapidjson/document.h"
#include "core/bsrp.hpp"
#include "core/draw.hpp"
#include "core/http.hpp"
#include "core/update.hpp"

namespace HighSaber {
    using Json = rapidjson::Value;

    namespace {
        Json const& Child(Json const& object, char const* name) {
            static Json const none;
            if (!object.IsObject()) return none;
            auto found = object.FindMember(name);
            return found == object.MemberEnd() ? none : found->value;
        }
        std::string Text(Json const& o, char const* name) { auto& v = Child(o, name); return v.IsString() ? std::string(v.GetString(), v.GetStringLength()) : ""; }
        double Number(Json const& o, char const* name) { auto& v = Child(o, name); return v.IsNumber() ? v.GetDouble() : 0; }
        int Int(Json const& o, char const* name) { return static_cast<int>(std::clamp(Number(o, name), -2e9, 2e9)); }
        int64_t Long(Json const& o, char const* name) { auto& v = Child(o, name); return v.IsInt64() ? v.GetInt64() : 0; }
        bool Flag(Json const& o, char const* name) { auto& v = Child(o, name); return v.IsBool() && v.GetBool(); }

        std::string Lower(std::string text) {
            std::transform(text.begin(), text.end(), text.begin(), [](unsigned char c) { return std::tolower(c); });
            return text;
        }

        Score ReadScore(Json const& v) {
            Score s;
            s.id = Long(v, "id"); s.playerId = Long(v, "playerId"); s.setAt = Long(v, "setAt");
            s.player = Text(v, "playerName"); s.modifiers = Text(v, "modifiers"); s.headset = Text(v, "hmd"); s.state = Text(v, "state");
            s.rank = Int(v, "rank"); s.baseScore = Int(v, "baseScore");
            s.misses = Int(v, "misses"); s.badCuts = Int(v, "badCuts"); s.bombs = Int(v, "bombs"); s.walls = Int(v, "walls");
            s.pauses = Int(v, "pauses"); s.pausePenalty = Int(v, "pausePenalty"); s.maxCombo = Int(v, "maxCombo");
            s.accuracy = Number(v, "accuracy"); s.pp = Number(v, "pp"); s.passPp = Number(v, "passPp"); s.accPp = Number(v, "accPp"); s.techPp = Number(v, "techPp");
            // An older server doesn't send these
            s.staminaPp = Number(v, "staminaPp"); s.readingPp = Number(v, "readingPp");
            s.failed = Flag(v, "failed"); s.fullCombo = Flag(v, "fullCombo");
            s.ending = Text(v, "ending"); s.reached = Child(v, "reached").IsNumber() ? Number(v, "reached") : 1;
            s.map = Lower(Text(v, "hash") + Text(v, "mode") + Text(v, "difficulty"));
            if (auto& c = Child(v, "change"); c.IsObject())
                s.change = Change{Number(c, "ppBefore"), Number(c, "pp"), Int(c, "rankBefore"), Int(c, "rank"), Int(c, "countryRankBefore"), Int(c, "countryRank"), Text(c, "country")};
            if (auto& e = Child(v, "event"); e.IsObject()) s.event = EventResult{Text(e, "name"), Int(e, "rank"), Flag(e, "beats")};
            return s;
        }

        std::vector<ClanTag> ReadClans(Json const& list) {
            std::vector<ClanTag> clans;
            if (list.IsArray()) for (auto& c : list.GetArray()) {
                ClanTag clan{Text(c, "tag"), Text(c, "color")};
                // It ends up inside of a tag TextMeshPro follows
                bool plain = clan.color.size() == 7 && clan.color[0] == '#' && std::all_of(clan.color.begin() + 1, clan.color.end(), [](unsigned char l) { return std::isxdigit(l); });
                if (!plain) clan.color = "#B0A8D6";
                if (!clan.tag.empty()) clans.push_back(std::move(clan));
            }
            return clans;
        }

        template <size_t N>
        std::array<double, N> Numbers(Json const& list) {
            std::array<double, N> all{};
            if (list.IsArray()) for (size_t i = 0; i < N && i < list.Size(); i++) all[i] = list[static_cast<rapidjson::SizeType>(i)].IsNumber() ? list[static_cast<rapidjson::SizeType>(i)].GetDouble() : 0;
            return all;
        }

        HandStats ReadHand(Json const& hits, Json const& accuracy, std::string const& hand) {
            auto of = [&](char const* what) { return hand + what; };
            HandStats h;
            h.cut = Numbers<3>(Child(accuracy, of("AverageCut").c_str()));
            h.before = Number(accuracy, of("Preswing").c_str()); h.after = Number(accuracy, of("Postswing").c_str());
            h.timeDependence = Number(accuracy, of("TimeDependence").c_str()); h.timing = Number(hits, of("Timing").c_str());
            h.misses = Int(hits, of("Miss").c_str()); h.badCuts = Int(hits, of("BadCuts").c_str()); h.bombs = Int(hits, of("Bombs").c_str());
            return h;
        }

        /// From a player as the server sends one
        Player ReadPlayer(Json const& v) { return {Long(v, "id"), Text(v, "name"), Number(v, "pp"), Int(v, "rank"), Long(Child(v, "look"), "picture")}; }

        /// Turns an answer into a value, or into what went wrong
        template <class T, class F>
        Answer<T> Read(Http::Response const& response, F&& read) {
            Answer<T> answer;
            answer.status = response.status;
            if (response.status == 0) {
                answer.error = "Your HighSaber server didn't answer.";
                return answer;
            }
            rapidjson::Document document;
            document.Parse(response.body.data(), response.body.size());
            if (!document.HasParseError() && document.IsObject()) {
                if (response.Ok()) answer.value = read(document);
                else answer.error = Text(document, "error");
            }
            if (!answer.value && answer.error.empty()) answer.error = "The server gave an answer HighSaber can't read.";
            return answer;
        }

        std::string Escape(std::string const& part) {
            static char const* hex = "0123456789ABCDEF";
            std::string out;
            for (unsigned char c : part) {
                if (std::isalnum(c) || c == '-' || c == '_' || c == '.') out.push_back(c);
                else { out.push_back('%'); out.push_back(hex[c >> 4]); out.push_back(hex[c & 15]); }
            }
            return out;
        }
    }

    static LinkState ReadLink(Json const& v) { return {Flag(v, "linked"), Text(v, "token"), Text(v, "name")}; }

    std::vector<Gain> GainsOf(Change const& c) {
        auto fixed = [](double value) {
            char text[32];
            std::snprintf(text, sizeof text, "%.2f", value);
            return std::string(text);
        };
        auto place = [](std::string const& of, int before, int now) {
            // A smaller number is a better rank. Without one from before there is nothing to compare
            int up = before > 0 ? before - now : 0;
            return Gain{of + " #" + std::to_string(now), up ? std::to_string(std::abs(up)) : "", up > 0 ? 1 : up < 0 ? -1 : 0};
        };
        double const more = c.pp - c.ppBefore;
        int const way = more >= 0.005 ? 1 : more <= -0.005 ? -1 : 0;
        std::vector<Gain> gains{{fixed(c.pp) + "pp", way ? fixed(std::abs(more)) : "", way}};
        if (c.rank > 0) gains.push_back(place("Global", c.rankBefore, c.rank));
        bool const plain = c.country.size() == 2 && std::all_of(c.country.begin(), c.country.end(), [](unsigned char l) { return std::isalpha(l); });
        if (c.countryRank > 0) gains.push_back(place(plain ? c.country : "Country", c.countryRankBefore, c.countryRank));
        return gains;
    }

    std::string EventNews(EventResult const& event) {
        if (event.rank <= 0) return "Your best in the event stays";
        return "#" + std::to_string(event.rank) + " in the event. " + (event.beats ? "It replaces your best when the event ends" : "Your best outside of it stays");
    }

    std::string NormalizeAddress(std::string typed) {
        std::erase_if(typed, [](unsigned char c) { return std::isspace(c); });
        std::transform(typed.begin(), typed.end(), typed.begin(), [](unsigned char c) { return std::tolower(c); });
        std::string scheme;
        if (auto at = typed.find("://"); at != std::string::npos) {
            scheme = typed.substr(0, at);
            typed = typed.substr(at + 3);
            if (scheme != "http" && scheme != "https") return "";
        }
        typed = typed.substr(0, typed.find_first_of("/?#"));
        if (typed.empty() || typed.size() > 253) return "";
        if (!std::all_of(typed.begin(), typed.end(), [](unsigned char c) { return std::isalnum(c) || c == '.' || c == '-' || c == ':'; })) return "";
        auto colon = typed.find(':');
        std::string host = typed.substr(0, colon), port = colon == std::string::npos ? "" : typed.substr(colon + 1);
        if (host.empty()) return "";
        if (colon != std::string::npos && (port.empty() || port.size() > 5 || !std::all_of(port.begin(), port.end(), [](unsigned char c) { return std::isdigit(c); }) ||
                                           std::stoi(port) == 0 || std::stoi(port) > 65535)) return "";
        // A numeric address or a bare name is a PC at home, anything else is on the internet
        bool home = host.find_first_not_of("0123456789.") == std::string::npos || host.find('.') == std::string::npos || host.ends_with(".local") || host.ends_with(".lan");
        if (scheme.empty()) scheme = home || !port.empty() ? "http" : "https";
        if (port.empty() && scheme == "http" && home) port = "7490";
        return scheme + "://" + host + (port.empty() ? "" : ":" + port);
    }

    std::vector<std::string> Candidates(std::string const& typed) {
        auto address = NormalizeAddress(typed);
        if (address.empty()) return {};
        std::vector<std::string> all{address};
        if (address.starts_with("https://") && address.ends_with(".ts.net") && typed.find("://") == std::string::npos)
            all.push_back("http" + address.substr(5) + ":7490");
        return all;
    }

    bool IsHighSaber(std::string const& address) {
        auto name = Read<std::string>(Http::Get(address + "/api/ping", "", 6), [](Json const& v) { return Text(v, "name"); });
        return name.value == "HighSaber";
    }

    Answer<LinkCode> StartLink(std::string const& address) {
        return Read<LinkCode>(Http::Post(address + "/api/link/start", "", "", 15), [](Json const& v) { return LinkCode{Text(v, "code"), Text(v, "poll")}; });
    }

    Answer<LinkState> PollLink(std::string const& address, std::string const& poll) {
        return Read<LinkState>(Http::Get(address + "/api/link/" + Escape(poll)), ReadLink);
    }

    Answer<LinkState> LinkWithSecret(std::string const& address, std::string const& secret) {
        // Letters and digits only, so nothing in it has to be escaped
        std::string plain;
        for (unsigned char c : secret) if (std::isalnum(c)) plain.push_back(static_cast<char>(c));
        return Read<LinkState>(Http::Post(address + "/api/link/secret", "", "{\"secret\":\"" + plain + "\"}", 15, "application/json"), ReadLink);
    }

    Answer<ModUpdate> GetModUpdate(Server const& server, std::string const& game) {
        return Read<ModUpdate>(Http::Get(server.address + "/api/mod?game=" + Escape(game), server.token), [](Json const& v) { return ModUpdate{Text(v, "version"), Text(v, "file"), Long(v, "size")}; });
    }
    Http::Response GetModFile(Server const& server, ModUpdate const& update) {
        auto response = Http::Get(server.address + "/api/downloads/" + Escape(update.file), server.token, 600);
        // Cut off on the way
        if (response.Ok() && static_cast<int64_t>(response.body.size()) != update.size) response.status = 0;
        return response;
    }

    Answer<Player> GetMe(Server const& server) { return Read<Player>(Http::Get(server.address + "/api/me", server.token), ReadPlayer); }

    std::string Meaning(Sign const& sign) {
        static constexpr std::array<std::pair<std::string_view, char const*>, 12> known{{
            {"rattlesnake", "Tech"}, {"cobra", "Hard tech"}, {"penguin", "Easy acc"}, {"seal", "Hard acc"},
            {"snail", "Low speed"}, {"turtle", "Medium speed"}, {"rabbit", "High speed"}, {"cheetah", "Extreme speed"},
            {"camel", "Stamina"}, {"linear", "Linear"}, {"bombs", "Bomb avoidance"}, {"fitbeat", "Walls to duck"}}};
        for (auto const& [icon, meaning] : known) if (icon == sign.icon) return meaning;
        return sign.name;
    }

    Answer<Profile> GetProfile(Server const& server, int64_t player) {
        return Read<Profile>(Http::Get(server.address + "/api/players/" + std::to_string(player), server.token), [](Json const& v) {
            Profile p{ReadPlayer(v)};
            static constexpr std::array names{"acc", "pass", "stamina", "reading", "tech"};
            for (size_t i = 0; i < names.size(); i++) {
                auto& skill = Child(Child(v, "skills"), names[i]);
                p.skills[i] = {Number(skill, "pp"), Number(skill, "share")};
            }
            auto& level = Child(v, "level");
            p.prestige = Int(level, "prestige"); p.level = Int(level, "level"); p.into = Int(level, "into"); p.needed = Int(level, "needed");
            return p;
        });
    }

    Answer<std::string> GetPicture(Server const& server, int64_t player, int64_t version) {
        auto response = Http::Get(server.address + "/api/players/" + std::to_string(player) + "/picture?v=" + std::to_string(version), server.token, 30);
        if (!response.Ok()) return {{}, "There is no picture.", response.status};
        if (response.body.starts_with("GIF8")) response.body = Draw::StillOfGif(response.body);
        if (!response.body.starts_with("\x89PNG") && !response.body.starts_with("\xFF\xD8")) return {{}, "This picture can't be shown.", response.status};
        return {std::move(response.body), "", response.status};
    }

    Answer<std::vector<NewsItem>> GetNews(Server const& server) {
        return Read<std::vector<NewsItem>>(Http::Get(server.address + "/api/news", server.token), [](Json const& v) {
            std::vector<NewsItem> news;
            if (auto& list = Child(v, "news"); list.IsArray()) for (auto& n : list.GetArray()) {
                NewsItem item{Text(n, "id"), Text(n, "title"), Text(n, "text"), Long(n, "at"), Long(n, "starts"), Long(n, "ends"), Int(n, "maps"), Int(n, "number"), Text(n, "picture")};
                if (!item.title.empty()) news.push_back(std::move(item));
            }
            return news;
        });
    }

    Answer<std::string> GetEventPicture(Server const& server, std::string const& event) {
        // The first time, the server gets the covers
        auto response = Http::Get(server.address + "/api/events/" + Escape(event) + "/picture", server.token, 60);
        if (!response.Ok() || !response.body.starts_with("\x89PNG")) return {{}, "There is no picture.", response.status};
        return {std::move(response.body), "", response.status};
    }

    Answer<std::string> GetPostPicture(Server const& server, std::string const& picture) {
        // Only an address on the same server, which begins like all of its own
        if (!picture.starts_with("/api/")) return {{}, "There is no picture.", 0};
        auto response = Http::Get(server.address + picture, server.token, 30);
        if (!response.Ok() || !response.body.starts_with("\x89PNG")) return {{}, "There is no picture.", response.status};
        return {std::move(response.body), "", response.status};
    }

    Answer<std::string> GetEventPlaylist(Server const& server, std::string const& event) {
        auto response = Http::Get(server.address + "/api/events/" + Escape(event) + "/file", server.token, 30);
        auto songs = Read<bool>(response, [](Json const& v) { auto& list = Child(v, "songs"); return list.IsArray() && !list.Empty(); });
        if (!songs.value) return {{}, songs.error, songs.status};
        if (!*songs.value) return {{}, "This event has no maps yet.", songs.status};
        return {std::move(response.body), "", songs.status};
    }

    Answer<PlayedRun> GetRun(Server const& server, int64_t score) {
        // The replay of an imported score is fetched from BeatLeader first
        return Read<PlayedRun>(Http::Get(server.address + "/api/scores/" + std::to_string(score), server.token, 60), [](Json const& v) {
            PlayedRun run;
            run.replay = Flag(v, "replay");
            if (auto& graph = Child(v, "graph"); graph.IsArray()) for (auto& a : graph.GetArray()) run.graph.push_back(a.IsNumber() ? a.GetDouble() : 0);
            if (auto& list = Child(v, "mistakes"); list.IsArray()) for (auto& m : list.GetArray()) run.mistakes.push_back({Number(m, "time"), Text(m, "kind")});
            if (auto& accuracy = Child(v, "accuracy"); run.replay && accuracy.IsObject()) {
                auto& hits = Child(v, "hits"); auto& win = Child(v, "win"); auto& head = Child(win, "averageHeadPosition");
                run.stats = RunStats{ReadHand(hits, accuracy, "left"), ReadHand(hits, accuracy, "right"), Numbers<12>(Child(accuracy, "gridAcc")), Int(hits, "maxStreak"),
                    Number(accuracy, "fcAcc"), Number(win, "jumpDistance"), Number(win, "averageHeight"), Number(win, "totalPauseDuration"), {Number(head, "x"), Number(head, "y"), Number(head, "z")}};
            }
            auto& more = Child(v, "more");
            run.fcPp = Number(more, "fcPp"); run.bonus = Number(more, "bonus"); run.watched = Int(more, "watched");
            run.clans = ReadClans(Child(more, "clans"));
            if (auto& known = Child(more, "friend"); known.IsBool()) run.isFriend = known.GetBool();
            run.left = Number(Child(v, "accuracy"), "accLeft"); run.right = Number(Child(v, "accuracy"), "accRight");
            return run;
        });
    }

    Answer<Board> GetBoard(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, int page, int count, BoardView const& view, std::string const& modifiers) {
        auto url = server.address + "/api/leaderboard/" + Escape(hash) + "/" + Escape(mode) + "/" + Escape(difficulty) + "?page=" + std::to_string(page) + "&count=" + std::to_string(count) + "&kind=" + Escape(view.kind) + "&scope=" + Escape(view.scope);
        auto answer = Read<Board>(Http::Get(url, server.token), [](Json const& v) {
            Board b;
            auto& map = Child(v, "map");
            auto& rating = Child(Child(map, "ratings"), "none");
            b.state = Text(map, "state");
            b.stars = {Number(rating, "stars"), Number(rating, "pass"), Number(rating, "acc"), Number(rating, "tech"), Text(map, "type"), {}, ""};
            if (auto& signs = Child(map, "signs"); signs.IsArray()) for (auto& s : signs.GetArray()) b.stars.signs.push_back({Text(s, "icon"), Text(s, "kind"), Text(s, "name")});
            b.event = Text(Child(v, "event"), "name");
            auto& request = Child(v, "request");
            b.request = Text(request, "state"); b.requested = Flag(request, "mine"); b.requestAgain = Long(request, "until");
            b.passed = !v.HasMember("passed") || Flag(v, "passed");
            b.total = Int(v, "total"); b.page = Int(v, "page"); b.pageSize = std::max(1, Int(v, "pageSize"));
            if (auto& scores = Child(v, "scores"); scores.IsArray()) for (auto& s : scores.GetArray()) b.scores.push_back(ReadScore(s));
            if (auto& mine = Child(v, "mine"); mine.IsObject()) b.mine = ReadScore(mine);
            auto& looks = Child(v, "looks");
            auto& clans = Child(v, "clans");
            auto dress = [&](Score& s) {
                auto id = std::to_string(s.playerId);
                s.picture = Long(Child(looks, id.c_str()), "picture");
                s.clans = ReadClans(Child(clans, id.c_str()));
            };
            for (auto& s : b.scores) dress(s);
            if (b.mine) dress(*b.mine);
            // The first one holds the map
            if (auto& standing = Child(Child(v, "standing"), "clans"); standing.IsArray() && !standing.Empty()) {
                if (auto tags = ReadClans(standing); !tags.empty()) b.captor = Captor{Text(standing[0], "name"), tags.front(), Number(standing[0], "pp")};
            }
            if (auto& worth = Child(map, "modifiers"); worth.IsObject()) for (auto& m : worth.GetObject())
                if (m.value.IsNumber()) b.modifiers.emplace_back(m.name.GetString(), m.value.GetDouble());
            return b;
        });
        if (answer.value) answer.value->played = answer.value->state == "ranked" || answer.value->state == "rated" ? StarsWith(server, hash, mode, difficulty, modifiers, answer.value->stars) : answer.value->stars;
        return answer;
    }

    Answer<Board> GetAttempts(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, int page, int count) {
        auto url = server.address + "/api/attempts/" + Escape(hash) + "/" + Escape(mode) + "/" + Escape(difficulty) + "?page=" + std::to_string(page) + "&count=" + std::to_string(count);
        return Read<Board>(Http::Get(url, server.token), [&](Json const& v) {
            Board b;
            b.page = page; b.pageSize = count;
            if (auto& scores = Child(v, "scores"); scores.IsArray()) for (auto& s : scores.GetArray()) b.scores.push_back(ReadScore(s));
            // It only says whether there are more
            b.total = (page - 1) * count + static_cast<int>(b.scores.size()) + (Flag(v, "more") ? 1 : 0);
            return b;
        });
    }

    double PpCurve::At(double accuracy) const {
        if (pp.empty()) return 0;
        double at = std::clamp(accuracy, 0.0, 1.0) * static_cast<double>(pp.size() - 1);
        auto below = static_cast<size_t>(at);
        return below + 1 < pp.size() ? pp[below] + (pp[below + 1] - pp[below]) * (at - static_cast<double>(below)) : pp.back();
    }

    Answer<PpCurve> GetPpCurve(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, std::string const& modifiers) {
        auto url = server.address + "/api/pp/" + Escape(hash) + "/" + Escape(mode) + "/" + Escape(difficulty) + "?modifiers=" + Escape(modifiers);
        return Read<PpCurve>(Http::Get(url, server.token), [](Json const& v) {
            PpCurve curve{Text(v, "state"), {}};
            if (auto& list = Child(v, "pp"); list.IsArray()) for (auto& p : list.GetArray()) curve.pp.push_back(p.IsNumber() ? p.GetDouble() : 0);
            if (auto& rating = Child(v, "rating"); rating.IsObject()) curve.rating = Stars{Number(rating, "stars"), Number(rating, "pass"), Number(rating, "acc"), Number(rating, "tech"), "", {}, ""};
            return curve;
        });
    }

    Answer<int> RequestRanking(Server const& server, std::string const& hash) {
        // Letters and digits only, so nothing in it has to be escaped
        std::string plain;
        for (unsigned char c : hash) if (std::isalnum(c)) plain.push_back(static_cast<char>(c));
        return Read<int>(Http::Post(server.address + "/api/requests", server.token, "{\"hash\":\"" + plain + "\"}", 20, "application/json"), [](Json const& v) { return Int(v, "count"); });
    }

    Stars StarsWith(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, std::string const& modifiers, Stars const& plain) {
        if (modifiers.empty()) return plain;
        auto answer = GetPpCurve(server, hash, mode, difficulty, modifiers);
        if (!answer.value || !answer.value->rating) return plain;
        auto stars = *answer.value->rating;
        stars.type = plain.type;
        stars.signs = plain.signs;
        stars.modifiers = modifiers;
        return stars;
    }

    Answer<Worth> GetWorth(Server const& server, std::string const& bsrp) {
        rapidjson::Document info;
        auto text = ReadSection(bsrp, "INFO");
        info.Parse(text.data(), text.size());
        if (info.HasParseError() || !info.IsObject() || !info.HasMember("score") || Text(info, "hash").empty()) return {};
        auto url = server.address + "/api/worth/" + Escape(Text(info, "hash")) + "/" + Escape(Text(info, "mode")) + "/" + Escape(Text(info, "difficulty"))
            + "?score=" + std::to_string(Int(info, "score")) + "&pauses=" + std::to_string(Int(info, "pauses")) + "&modifiers=" + Escape(Text(info, "modifiers"));
        return Read<Worth>(Http::Get(url, server.token), [](Json const& v) {
            auto& best = Child(v, "best");
            return Worth{!v.HasMember("send") || Flag(v, "send"), Number(best, "pp"), Number(best, "accuracy"), Flag(v, "all")};
        });
    }

    Answer<Score> SendScore(Server const& server, std::string const& bsrp) {
        return Read<Score>(Http::Upload(server.address + "/api/scores", server.token, bsrp), ReadScore);
    }

    Answer<Score> SendAttempt(Server const& server, std::string const& file, std::string const& ending) {
        return Read<Score>(Http::Upload(server.address + "/api/attempts?ending=" + Escape(ending), server.token, file), ReadScore);
    }

    Answer<bool> SetFriend(Server const& server, int64_t player, bool on) {
        return Read<bool>(Http::Do(on ? "PUT" : "DELETE", server.address + "/api/players/" + std::to_string(player) + "/friend", server.token), [](Json const& v) { return Flag(v, "friend"); });
    }

    Answer<std::string> GetReplay(Server const& server, int64_t score) {
        auto response = Http::Get(server.address + "/api/scores/" + std::to_string(score) + "/replay.bsor", server.token, 120);
        if (response.Ok() && !response.body.empty()) return {std::move(response.body), "", response.status};
        return Read<std::string>(response.Ok() ? Http::Response{response.status, ""} : response, [](Json const&) { return std::string(); });
    }

    Answer<Coaching> GetCoaching(Server const& server, int64_t score) {
        // The first time a language model writes it, which can take minutes on a slow PC
        return Read<Coaching>(Http::Post(server.address + "/api/scores/" + std::to_string(score) + "/coach", server.token, "", 600), [](Json const& v) {
            Coaching c;
            c.advice = Text(v, "advice");
            if (auto& list = Child(v, "findings"); list.IsArray()) {
                for (auto& f : list.GetArray()) {
                    auto& time = Child(f, "time");
                    c.findings.push_back({Text(f, "title"), Text(f, "detail"), Text(f, "advice"), time.IsNumber() ? std::optional(time.GetDouble()) : std::nullopt});
                }
            }
            return c;
        });
    }
}
