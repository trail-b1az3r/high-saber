#include "core/update.hpp"

#include <array>
#include <cctype>
#include <charconv>
#include <fstream>
#include <map>
#include <vector>

#include "beatsaber-hook/shared/rapidjson/include/rapidjson/document.h"
#include "core/zip.hpp"

namespace fs = std::filesystem;

namespace HighSaber {
    static constexpr size_t MaxLibrary = 64 << 20, MaxManifest = 1 << 20;
    static constexpr char const* Library = "libhighsaber.so";
    static constexpr char const* ByHand = "Get it from the HighSaber website and install it with your mod manager.";

    /// The numbers of a version. One without anything after the first three comes after its early versions.
    static std::vector<int64_t> Numbers(std::string const& version) {
        std::vector<int64_t> numbers;
        bool early = false;
        for (size_t i = 0; i < version.size() && version[i] != '+';) {
            if (version[i] == '-') early = true;
            if (!std::isdigit(static_cast<unsigned char>(version[i]))) { i++; continue; }
            int64_t number = 0;
            auto [end, error] = std::from_chars(version.data() + i, version.data() + version.size(), number);
            if (error != std::errc{}) return {};
            numbers.push_back(number);
            i = end - version.data();
        }
        if (!early) numbers.push_back(INT64_MAX);
        return numbers;
    }

    bool IsNewer(std::string const& version, std::string const& than) { return Numbers(version) > Numbers(than); }

    static std::string ReadAll(fs::path const& path) {
        std::ifstream file(path, std::ios::binary);
        return {std::istreambuf_iterator<char>(file), {}};
    }

    /// All of it or nothing: it is written beside `spare` and then moved
    static bool Replace(fs::path const& path, std::string const& bytes, fs::path const& spare) {
        std::error_code error;
        {
            std::ofstream file(spare, std::ios::binary | std::ios::trunc);
            file.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
            file.close();
            if (!file) return fs::remove(spare, error), false;
        }
        if (ReadAll(spare) != bytes) return fs::remove(spare, error), false;
        fs::rename(spare, path, error);
        if (!error) return true;
        std::error_code ignored;
        return fs::remove(spare, ignored), false;
    }

    struct Manifest {
        std::string id, version, game;
        std::vector<std::pair<std::string, std::string>> needs;
        /// Only the library, so that nothing else has to be put anywhere
        bool simple = false;
    };

    static Manifest ReadManifest(std::string const& json) {
        Manifest m;
        rapidjson::Document document;
        document.Parse<rapidjson::kParseIterativeFlag>(json.data(), json.size());
        if (document.HasParseError() || !document.IsObject()) return m;
        auto text = [](rapidjson::Value const& from, char const* name) -> std::string {
            auto found = from.FindMember(name);
            return found != from.MemberEnd() && found->value.IsString() ? found->value.GetString() : "";
        };
        auto count = [&](char const* name) -> size_t {
            auto found = document.FindMember(name);
            return found != document.MemberEnd() && found->value.IsArray() ? found->value.Size() : 0;
        };
        m.id = text(document, "id"); m.version = text(document, "version"); m.game = text(document, "packageVersion");
        m.simple = count("modFiles") + count("libraryFiles") + count("fileCopies") == 0 && count("lateModFiles") == 1 && document["lateModFiles"][0].IsString() && std::string(document["lateModFiles"][0].GetString()) == Library;
        if (count("dependencies")) for (auto& need : document["dependencies"].GetArray()) if (need.IsObject()) m.needs.emplace_back(text(need, "id"), text(need, "version"));
        return m;
    }

    /// Whether a version is in a range such as ^1.3.2, the only kind this mod asks for
    static bool Fits(std::string const& version, std::string const& range) {
        if (!range.starts_with('^')) return version == range;
        auto have = Numbers(version), need = Numbers(range.substr(1));
        if (have.size() < 3 || need.size() < 3 || have < need) return false;
        // The first number that isn't 0 has to stay
        for (int i = 0; i < 3; i++) {
            if (have[i] != need[i]) return false;
            if (need[i] != 0) return true;
        }
        return true;
    }

    Updater::Updater(fs::path mod, fs::path packages, fs::path own, std::string running, std::string game)
        : mod(std::move(mod)), packages(std::move(packages)), own(std::move(own)), running(std::move(running)), game(std::move(game)) {
        std::error_code error;
        fs::create_directories(this->own, error);
    }

    // trying: the version that was put in place, and how often it has started

    void Updater::Starting() {
        std::lock_guard lock(mutex);
        std::ifstream file(own / "trying");
        std::string version;
        int starts = 0;
        if (!(file >> version >> starts) || version != running) return;
        file.close();
        if (starts < 2) { Replace(own / "trying", version + " " + std::to_string(starts + 1), own / "new"); return; }
        std::error_code error;
        fs::rename(own / "previous.so", mod, error);
        if (!error) Replace(own / "refused", version, own / "new");
        fs::remove(own / "trying", error);
    }

    void Updater::Works() {
        std::lock_guard lock(mutex);
        std::string version;
        std::ifstream(own / "trying") >> version;
        // A newer one may be in place already, and still has to show that it works
        if (version != running) return;
        std::error_code error;
        fs::remove(own / "trying", error);
        fs::remove(own / "previous.so", error);
    }

    bool Updater::Refused(std::string const& version) const {
        std::lock_guard lock(mutex);
        return ReadAll(own / "refused") == version;
    }

    std::string Updater::Install(std::string const& qmod, ModUpdate const& update) {
        std::lock_guard lock(mutex);
        auto json = Unzip(qmod, "mod.json", MaxManifest), library = Unzip(qmod, Library, MaxLibrary);
        auto manifest = ReadManifest(json);
        if (library.size() < 4096 || !library.starts_with("\x7F" "ELF") || manifest.id != "highsaber" || manifest.version != update.version || !manifest.game.starts_with(game + "_")) return "The update arrived damaged. It is tried again at the next start.";
        std::error_code error;
        if (!manifest.simple || !fs::is_regular_file(mod, error)) return ByHand;

        // What is installed, by the mod managers' own notes
        std::map<std::string, std::string> installed;
        std::vector<fs::path> mine;
        for (auto& package : fs::directory_iterator(packages / manifest.game, error)) {
            auto other = ReadManifest(ReadAll(package.path() / "mod.json"));
            if (other.id == manifest.id) mine.push_back(package.path());
            else if (!other.id.empty()) installed[other.id] = other.version;
        }
        for (auto& [id, range] : manifest.needs) if (auto found = installed.find(id); found == installed.end() || !Fits(found->second, range)) return "It needs a newer " + id + ". " + ByHand;

        auto old = ReadAll(mod);
        if (old.empty() || !Replace(own / "previous.so", old, own / "new") || !Replace(own / "trying", update.version + " 0", own / "new")) return "There is no room for the update.";
        if (!Replace(mod, library, own / "new")) return fs::remove(own / "trying", error), "The update could not be stored.";
        // So that a mod manager shows this version, and puts it back when it installs again
        for (auto& package : mine) if (Replace(package / Library, library, own / "new")) Replace(package / "mod.json", json, own / "new");
        return "";
    }
}
