#include "app.hpp"

#include <filesystem>
#include <fstream>
#include <thread>

#include "beatsaber-hook/shared/config/config-utils.hpp"
#include "conditional-dependencies/shared/main.hpp"
#include "config.hpp"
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
        return server;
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
    void RetryPosts() { uploads->Wake(); }
    Uploads::State const& PostState() { return state; }
    void OnChange(std::function<void()> callback) { listeners.push_back(std::move(callback)); }
    void Changed() { for (auto& listener : listeners) listener(); }

    void Async(std::function<void()> work, std::function<void()> done) {
        std::thread([work = std::move(work), done = std::move(done)] {
            work();
            MetaCore::Engine::ScheduleMainThread(done);
        }).detach();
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
