#include "updates.hpp"
#include "core/background.hpp"

#include <atomic>
#include <chrono>
#include <thread>

#include "app.hpp"
#include "config.hpp"
#include "core/http.hpp"
#include "core/update.hpp"
#include "main.hpp"
#include "metacore/shared/unity.hpp"

namespace HighSaber::Updates {
#ifdef BEAT_SABER_1_40_6
    static constexpr char const* Game = "1.40.6";
#elif defined(BEAT_SABER_1_47_0)
    static constexpr char const* Game = "1.47.0";
#elif defined(BEAT_SABER_1_45_3)
    static constexpr char const* Game = "1.45.3";
#else
    static constexpr char const* Game = "1.40.8";
#endif
    static Updater* updater;
    static std::atomic<bool> looking;
    static std::string state, ready;

    /// Versions before 0.1.27 were called r26 and such
    static std::string Short(std::string const& version) {
        auto at = version.rfind(".r");
        return at == std::string::npos ? version : version.substr(at + 1);
    }

    static void Say(std::string now, std::string version = "") {
        MetaCore::Engine::ScheduleMainThread([now = std::move(now), version = std::move(version)] {
            state = now;
            ready = version;
            App::Changed();
        });
    }

    void Install() {
        auto loader = modloader::get_modloader_root_load_path();
        updater = new Updater(loader / "mods" / "libhighsaber.so", loader.parent_path() / "Packages", std::filesystem::path(App::Folder()) / "update", VERSION, Game);
        updater->Starting();
    }

    void Works() { updater->Works(); }

    void Look() {
        if (!getConfig().Updates.GetValue() || !ready.empty() || looking.exchange(true)) return;
        // Only from this address, over https: whoever answers here decides what runs in the game. The key goes only to who gave it.
        Server from{DefaultAddress, ""};
        if (auto linked = App::CurrentServer(); linked.address == from.address) from.token = linked.token;
        InBackground([from] {
            for (int i = 0; i < 3; i++) {
                if (i) std::this_thread::sleep_for(std::chrono::minutes(i));
                auto found = GetModUpdate(from, Game);
                if (found.status == 404) break;
                if (!found.value) continue;
                auto& update = *found.value;
                if (!IsNewer(update.version, VERSION) || updater->Refused(update.version)) break;
                auto file = GetModFile(from, update);
                if (!file.Ok()) continue;
                auto wrong = updater->Install(file.body, update);
                logger.info("Update to {}: {}", update.version, wrong.empty() ? "in place" : wrong);
                if (wrong.empty()) Say("HighSaber " + Short(update.version) + " is installed. Restart Beat Saber to use it.", Short(update.version));
                else Say("HighSaber " + Short(update.version) + " is out. " + wrong);
                break;
            }
            looking = false;
        });
    }

    std::string const& State() { return state; }
    std::string const& Ready() { return ready; }
}
