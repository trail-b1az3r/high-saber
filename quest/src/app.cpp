#include "app.hpp"

#include <algorithm>
#include <filesystem>
#include <fstream>

#include "conditional-dependencies/shared/main.hpp"
#include "config.hpp"
#include "core/background.hpp"
#include "core/http.hpp"
#include "main.hpp"
#include "metacore/shared/unity.hpp"

namespace HighSaber::App {
    static std::mutex serverMutex;
    static Server server;
    static bool serverFound = true;
    static Uploads* uploads;
    static Uploads::State state;
    static std::vector<std::function<void()>> listeners;

    std::string Folder() {
        static std::string const folder = getDataDir(modInfo);
        return folder;
    }

    /// Android keeps its certificates one per file; curl wants them in one
    static void CollectCertificates(std::string const& into) {
        std::error_code error;
        for (std::filesystem::path from : {"/apex/com.android.conscrypt/cacerts", "/system/etc/security/cacerts"}) {
            std::string all;
            for (auto& entry : std::filesystem::directory_iterator(from, error)) {
                std::ifstream file(entry.path(), std::ios::binary);
                all.append(std::istreambuf_iterator<char>(file), {});
                all += '\n';
            }
            if (all.find("BEGIN CERTIFICATE") == std::string::npos) continue;
            std::ofstream(into, std::ios::binary) << all;
            return;
        }
        logger.warn("No certificates found: https addresses won't work");
    }

    void Init() {
        // Without the error code a headset that refuses the folder would close the game
        std::error_code error;
        std::filesystem::create_directories(Folder(), error);
        if (error) logger.error("The folder {} can't be made: {}", Folder(), error.message());
        auto certificates = Folder() + "/certificates.pem";
        CollectCertificates(certificates);
        Http::Init(certificates);
        // The key stays: it is the same server
        if (getConfig().Address.GetValue().starts_with(FormerAddress)) getConfig().Address.SetValue(DefaultAddress);
        server = {getConfig().Address.GetValue(), getConfig().Token.GetValue()};
        serverFound = getConfig().Found.GetValue();
        uploads = new Uploads(Folder() + "/scores", [] {
            auto to = CurrentServer();
            bool found;
            { std::lock_guard lock(serverMutex); found = serverFound; }
            // A PC at home can come back with another address. One the player typed is left alone.
            if (to.Linked() && found && !IsHighSaber(to.address)) {
                if (auto address = Discover(); !address.empty() && address != to.address) {
                    MetaCore::Engine::ScheduleMainThread([=] { SetServer(address, true); });
                    to.address = address;
                }
            }
            return to;
        }, [](Uploads::State const& now) {
            MetaCore::Engine::ScheduleMainThread([now] {
                state = now;
                Changed();
            });
        });
        uploads->Start();
    }

    Server CurrentServer() {
        std::lock_guard lock(serverMutex);
        auto now = server;
        if (now.address.empty()) now.address = DefaultAddress;
        return now;
    }

    void SetServer(std::string address, bool found) {
        {
            std::lock_guard lock(serverMutex);
            server.address = address;
            serverFound = found;
        }
        getConfig().Address.SetValue(address);
        getConfig().Found.SetValue(found);
    }

    void SetLink(std::string token, std::string name) {
        {
            std::lock_guard lock(serverMutex);
            server.token = token;
        }
        getConfig().Token.SetValue(token);
        getConfig().Name.SetValue(name);
        Changed();
        RetryPosts();
    }

    void Post(std::string const& bsrp) {
        if (!uploads->Add(bsrp)) logger.error("The recording could not be stored");
    }
    void PostAttempt(std::string const& bsrp, std::string const& ending) {
        if (!uploads->AddAttempt(bsrp, ending)) logger.error("The attempt could not be stored");
    }
    bool Sends() { return getConfig().Submit.GetValue(); }
    void SetSends(bool on) {
        getConfig().Submit.SetValue(on);
        Changed();
    }
    void RetryPosts() { uploads->Wake(); }

    /// Where every mod has its folder
    static std::filesystem::path ModsFolder() {
        std::filesystem::path const data = std::filesystem::path(Folder()).lexically_normal().parent_path();
        return data.has_filename() && data.filename() == "highsaber" ? data.parent_path() : data;
    }

    std::optional<WornAvatar> FindAvatar() {
        if (!HasMod("CustomAvatars")) return std::nullopt;
        auto worn = HighSaber::FindAvatar(ModsFolder() / "CustomAvatars");
        if (worn) logger.info("Avatar for the replay: \"{}\", {} bytes", worn->name, worn->bytes);
        else logger.info("No avatar is worn");
        return worn;
    }

    Sabers FindSabers(std::string const& setting) {
        // FreeSabers reads the same presets. A mod that is there but off dresses nothing
        bool used = false;
        for (auto& mod : modloader::get_all()) {
            auto loaded = std::get_if<modloader::ModData>(&mod);
            if (!loaded) continue;
            std::string id = loaded->info.id;
            std::transform(id.begin(), id.end(), id.begin(), [](unsigned char c) { return std::tolower(c); });
            used |= id.find("reesaber") != std::string::npos;
        }
        if (!used) return {};
        auto const mods = ModsFolder();
        std::vector<std::filesystem::path> folders, settings;
        for (auto name : {"ReeSabers", "FreeSabers", "reesabers", "freesabers"}) {
            auto folder = mods / name;
            std::error_code error;
            if (!std::filesystem::is_directory(folder, error)) continue;
            // The headset's storage doesn't tell capitals apart
            if (std::any_of(folders.begin(), folders.end(), [&](auto& other) { std::error_code e; return std::filesystem::equivalent(other, folder, e); })) continue;
            folders.push_back(folder);
            settings.push_back(mods.parent_path() / "Configs" / (std::string(name) + ".json"));
        }
        for (auto& file : FindSaberSettings(folders)) settings.push_back(file);
        Sabers sabers{FindSaberPresets(folders)};
        if (setting == SabersOff) return sabers;
        sabers.settings = settings.size();
        auto& choice = sabers.choice = ChosenSabers(settings, sabers.presets);
        if (!setting.empty()) choice.left = choice.right = setting;
        sabers.section = SaberSection(choice, sabers.presets);
        logger.info("Sabers for the replay: \"{}\" and \"{}\", notes \"{}\", bombs \"{}\", of {} presets, {} bytes", choice.left, choice.right, choice.notes, choice.bombs, sabers.presets.size(), sabers.section.size());
        return sabers;
    }
    Uploads::State const& PostState() { return state; }
    void OnChange(std::function<void()> callback) { listeners.push_back(std::move(callback)); }
    void Changed() { for (auto& listener : listeners) listener(); }

    void Async(std::function<void()> work, std::function<void()> done) {
        InBackground([work = std::move(work), done = std::move(done)] {
            work();
            MetaCore::Engine::ScheduleMainThread(done);
        });
    }

    bool HasMod(std::string_view id) {
        for (auto& mod : modloader::get_all()) {
            auto loaded = std::get_if<modloader::ModData>(&mod);
            if (loaded && std::equal(id.begin(), id.end(), loaded->info.id.begin(), loaded->info.id.end(), [](char a, char b) { return std::tolower(a) == std::tolower(b); })) return true;
        }
        return false;
    }

    static constexpr std::array ReplayMods{"replay4vivify", "replay"};

    bool InReplay() {
        static auto const checks = [] {
            std::vector<bool (*)()> found;
            for (auto mod : ReplayMods) if (auto check = CondDeps::Find<bool>(mod, "IsInReplay")) found.push_back(*check);
            return found;
        }();
        return std::any_of(checks.begin(), checks.end(), [](auto check) { return check(); });
    }

    static auto const& Player() {
        static auto const play = [] {
            std::optional<bool (*)(std::string)> found;
            for (auto mod : ReplayMods) if (!found && HasMod(mod)) found = CondDeps::Find<bool, std::string>(mod, "PlayBSORFromFile");
            return found;
        }();
        return play;
    }

    bool HasReplay() { return Player().has_value(); }
    bool CanCoach() { return HasReplay() && HasMod("camera-utils"); }
    bool OpenReplay(std::string const& path) { return HasReplay() && (*Player())(path); }
}
