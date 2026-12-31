#include "core/playlist.hpp"

#include <algorithm>
#include <cctype>
#include <fstream>
#include <unordered_set>

#include "beatsaber-hook/shared/rapidjson/include/rapidjson/document.h"
#include "core/http.hpp"
#include "core/zip.hpp"

namespace HighSaber::Playlist {
    namespace fs = std::filesystem;
    static constexpr size_t MaxFile = 256u << 20, MaxMap = 512u << 20;

    static std::string Lower(std::string text) {
        for (auto& c : text) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
        return text;
    }

    static bool IsHex(std::string const& text, size_t shortest, size_t longest) {
        return text.size() >= shortest && text.size() <= longest && std::all_of(text.begin(), text.end(), [](unsigned char c) { return std::isxdigit(c); });
    }

    /// No storage takes these in a name
    static bool IsForbidden(unsigned char c) { return c < 32 || c == 127 || std::string_view("/\\:*?\"<>|").find(static_cast<char>(c)) != std::string_view::npos; }

    std::vector<Map> Read(std::string const& bplist) {
        rapidjson::Document document;
        document.Parse<rapidjson::kParseIterativeFlag>(bplist.data(), bplist.size());
        std::vector<Map> maps;
        if (document.HasParseError() || !document.IsObject()) return maps;
        auto songs = document.FindMember("songs");
        if (songs == document.MemberEnd() || !songs->value.IsArray()) return maps;
        std::unordered_set<std::string> seen;
        for (auto& song : songs->value.GetArray()) {
            if (!song.IsObject()) continue;
            auto text = [&](char const* name) {
                auto found = song.FindMember(name);
                return found != song.MemberEnd() && found->value.IsString() ? std::string(found->value.GetString(), found->value.GetStringLength()) : "";
            };
            Map map{Lower(text("hash")), Lower(text("key")), text("songName"), text("levelAuthorName")};
            if (!IsHex(map.hash, 40, 40) || !seen.insert(map.hash).second) continue;
            if (!IsHex(map.key, 1, 8)) map.key.clear();
            maps.push_back(std::move(map));
        }
        return maps;
    }

    static std::string Part(std::string const& text, size_t longest) {
        std::string part;
        for (unsigned char c : text) if (!IsForbidden(c)) part.push_back(static_cast<char>(c));
        if (part.size() <= longest) return part;
        // Not in the middle of a letter
        while (longest > 0 && (static_cast<unsigned char>(part[longest]) & 0xC0) == 0x80) longest--;
        return part.substr(0, longest);
    }

    std::string FolderOf(Map const& map) {
        auto name = Part(map.name, 60), mapper = Part(map.mapper, 30);
        return (map.key.empty() ? map.hash : map.key) + " (" + name + " - " + mapper + ")";
    }

    static bool Write(fs::path const& to, std::string const& bytes) {
        std::ofstream file(to, std::ios::binary);
        file.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
        file.close();
        return !file.fail();
    }

    std::string Unpack(std::string const& zip, fs::path const& levels, std::string const& folder) {
        std::string info;
        size_t all = 0;
        // Maps have their files side by side. A name that leads elsewhere is never followed
        std::vector<ZipFile> files;
        for (auto& file : FilesOf(zip)) {
            if (file.name.empty() || file.name.size() > 200 || file.name == "." || file.name == ".." || std::any_of(file.name.begin(), file.name.end(), IsForbidden)) continue;
            if (Lower(file.name) == "info.dat") info = file.name;
            else files.push_back(file);
            all += file.size;
        }
        if (info.empty()) return "The download is no map.";
        if (all > MaxMap) return "The map is too large.";
        // It is the last one: without it, the game doesn't take the folder for a map
        files.push_back({info, 1});

        std::error_code error;
        auto to = levels / folder, draft = to;
        draft += ".part";
        fs::create_directories(levels, error);
        fs::remove_all(draft, error);
        fs::create_directory(draft, error);
        std::string wrong = error ? "The map could not be stored." : "";
        for (auto& file : files) {
            if (!wrong.empty()) break;
            auto bytes = Unzip(zip, file.name, MaxFile);
            if (bytes.empty() && file.size > 0) wrong = "The download is damaged.";
            else if (!Write(draft / file.name, bytes)) wrong = "The map could not be stored. Is there enough room?";
        }
        if (wrong.empty()) {
            fs::rename(draft, to, error);
            if (error) wrong = "The map could not be stored.";
        }
        if (!wrong.empty()) fs::remove_all(draft, error);
        return wrong;
    }

    Zip Fetch(Map const& map) {
        Http::Response answer;
        // The second has them all, the first is faster
        for (auto from : {"https://r2cdn.beatsaver.com/", "https://cdn.beatsaver.com/"}) {
            answer = Http::Download(from + map.hash + ".zip", {20, 60, 600});
            if (answer.Ok()) break;
        }
        return {answer.status, std::move(answer.body)};
    }

    static bool IsMap(fs::path const& folder) {
        std::error_code error;
        for (fs::directory_iterator at(folder, error), end; !error && at != end; at.increment(error)) if (Lower(at->path().filename().string()) == "info.dat") return true;
        return false;
    }

    Result Install(std::vector<Map> const& maps, fs::path const& levels, std::function<Zip(Map const&)> const& fetch, std::function<void(int)> const& before) {
        Result result;
        int silent = 0;
        for (size_t i = 0; i < maps.size(); i++) {
            before(static_cast<int>(i));
            auto& map = maps[i];
            auto folder = FolderOf(map);
            if (IsMap(levels / folder)) {
                result.had++;
                continue;
            }
            std::string wrong = "BeatSaver can't be reached.";
            // Without internet, there is no use in waiting for each of the others
            if (silent < 2) {
                auto zip = fetch(map);
                silent = zip.status == 0 ? silent + 1 : 0;
                if (zip.status == 404) wrong = "The map isn't on BeatSaver anymore.";
                else if (zip.status >= 200 && zip.status < 300) wrong = Unpack(zip.body, levels, folder);
                else if (zip.status != 0) wrong = "BeatSaver answered with " + std::to_string(zip.status) + ".";
            }
            if (wrong.empty()) result.added++;
            else {
                result.failed.push_back(map.name.empty() ? map.hash.substr(0, 8) : map.name);
                if (result.error.empty()) result.error = wrong;
            }
        }
        return result;
    }

    std::string Summary(Result const& result) {
        auto maps = [](int count) { return std::to_string(count) + (count == 1 ? " map" : " maps"); };
        std::string say;
        if (result.added) say = maps(result.added) + " downloaded" + (result.had ? ", you had the other " + std::to_string(result.had) : "") + ".";
        else if (result.had) say = result.failed.empty() ? "You have all of its maps." : "You had " + maps(result.had) + ".";
        if (result.failed.empty()) return say;
        if (!say.empty()) say += " ";
        say += "Missing: ";
        for (size_t i = 0; i < result.failed.size() && i < 3; i++) say += (i ? ", " : "") + Part(result.failed[i], 30);
        if (result.failed.size() > 3) say += " and " + std::to_string(result.failed.size() - 3) + " more";
        return say + ". " + result.error;
    }
}
