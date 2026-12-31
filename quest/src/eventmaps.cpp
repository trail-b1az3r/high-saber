// An event's playlist and its maps, into the game. SongCore and PlaylistCore, the mods that know the player's maps and playlists, are
// no requirement of this mod, so their functions are looked up.
#include "eventmaps.hpp"

#include <dlfcn.h>

#include <chrono>
#include <filesystem>
#include <fstream>
#include <future>
#include <optional>
#include <string_view>
#include <thread>
#include <unordered_map>
#include <utility>

#include "app.hpp"
#include "conditional-dependencies/shared/main.hpp"
#include "core/news.hpp"
#include "core/playlist.hpp"
#include "main.hpp"
#include "metacore/shared/events.hpp"
#include "metacore/shared/unity.hpp"
#include "restart.hpp"
#include "ui/format.hpp"

namespace HighSaber::EventMaps {
    static std::string busy;
    static std::unordered_map<std::string, std::string> said;
    static std::function<void()> changed;
    static bool playing;

    /// A function of another mod, or nothing
    template <class F>
    static F* Find(char const* mod, char const* library, char const* name) {
        if (!App::HasMod(mod)) return nullptr;
        auto from = dlopen(CondDeps::Internal::find_cond(library).c_str(), RTLD_LOCAL | RTLD_NOW);
        return from ? reinterpret_cast<F*>(dlsym(from, name)) : nullptr;
    }

    /// SongCore::API::Loading, the same in all versions from 1.1.26 to 1.4.1
    struct Songs {
        std::filesystem::path (*folder)();
        bool (*loaded)();
        void* (*byHash)(std::string_view);
        std::shared_future<void> (*refresh)(bool);
        explicit operator bool() const { return folder && loaded && byHash && refresh; }
    };

    static Songs const& SongCore() {
        static Songs const songs{
            Find<std::filesystem::path()>("SongCore", "libsongcore.so", "_ZN8SongCore3API7Loading27GetPreferredCustomLevelPathEv"),
            Find<bool()>("SongCore", "libsongcore.so", "_ZN8SongCore3API7Loading14AreSongsLoadedEv"),
            Find<void*(std::string_view)>("SongCore", "libsongcore.so", "_ZN8SongCore3API7Loading14GetLevelByHashENSt6__ndk117basic_string_viewIcNS2_11char_traitsIcEEEE"),
            Find<std::shared_future<void>(bool)>("SongCore", "libsongcore.so", "_ZN8SongCore3API7Loading12RefreshSongsEb"),
        };
        return songs;
    }

    static void Say(std::string const& event, std::string text) {
        said[event] = std::move(text);
        if (changed) changed();
    }

    struct Saved { std::string error; bool again = false; std::vector<Playlist::Map> maps; };

    /// To where PlaylistManager looks, beside this mod's folder
    static Saved Save(std::string const& event) {
        auto answer = GetEventPlaylist(App::CurrentServer(), event);
        if (!answer.value) return {answer.error};
        auto own = std::filesystem::path(App::Folder()).lexically_normal();
        auto folder = (own.has_filename() ? own.parent_path() : own.parent_path().parent_path()) / "PlaylistManager" / "Playlists";
        auto to = folder / News::PlaylistFile(event), draft = to;
        draft += ".part";
        std::error_code error;
        std::filesystem::create_directories(folder, error);
        bool again = std::filesystem::exists(to, error);
        std::ofstream file(draft, std::ios::binary);
        file.write(answer.value->data(), static_cast<std::streamsize>(answer.value->size()));
        file.close();
        if (file) std::filesystem::rename(draft, to, error);
        if (!file || error) {
            logger.error("The playlist can't be stored as {}: {}", to.string(), error.message());
            std::filesystem::remove(draft, error);
            return {"The playlist could not be stored on the headset."};
        }
        return {"", again, Playlist::Read(*answer.value)};
    }

    /// With the maps in the game, so that the playlist finds them
    static void Finish(NewsItem const& event, bool again, Playlist::Result const& result) {
        auto maps = Format::Plain(Playlist::Summary(result), 220);
        std::string say;
        // void PlaylistCore::ReloadPlaylists(bool)
        if (auto reload = Find<void(bool)>("PlaylistCore", "libplaylistcore.so", "_ZN12PlaylistCore15ReloadPlaylistsEb")) {
            reload(again);
            say = "<color=#88FF88>It's in your playlists.</color> " + maps;
        } else if (App::HasMod("PlaylistCore")) say = maps + " Restart the game to see the playlist.";
        else say = maps + " Only the PlaylistManager mod can show the playlist.";
        if (!SongCore()) say = "The playlist is stored. Its maps need the SongCore mod.";
        busy.clear();
        Say(event.id, say);
    }

    /// The game must not look for maps while one is played: this waits for the menu
    static void Load(NewsItem const& event, bool again, Playlist::Result const& result) {
        if (playing) {
            App::Async([] { std::this_thread::sleep_for(std::chrono::seconds(2)); }, [=] { Load(event, again, result); });
            return;
        }
        if (result.added == 0) return Finish(event, again, result);
        Say(event.id, "Adding the maps to the game…");
        auto done = SongCore().refresh(false);
        // Many maps take a while. The playlist gets those that are there by then
        App::Async([done] { if (done.valid()) done.wait_for(std::chrono::minutes(3)); }, [=] { Finish(event, again, result); });
    }

    static void GetMaps(NewsItem const& event, Saved const& saved) {
        std::vector<Playlist::Map> missing;
        for (auto& map : saved.maps) if (!SongCore().byHash(map.hash)) missing.push_back(map);
        int had = static_cast<int>(saved.maps.size() - missing.size()), all = static_cast<int>(saved.maps.size());
        auto levels = SongCore().folder();
        logger.info("Event {}: {} maps, {} of them missing, into {}", event.id, all, missing.size(), levels.string());
        App::Async<Playlist::Result>([=, id = event.id] {
            return Playlist::Install(missing, levels, Playlist::Fetch, [=](int done) {
                MetaCore::Engine::ScheduleMainThread([=] { Say(id, "Downloading map " + std::to_string(had + done + 1) + " of " + std::to_string(all) + "…"); });
            });
        }, [=, again = saved.again](Playlist::Result& result) {
            result.had += had;
            for (auto& name : result.failed) logger.warn("Not installed: {}", name);
            Load(event, again, result);
        });
    }

    void Start(NewsItem const& event) {
        if (Busy()) return;
        busy = event.id;
        Say(event.id, "Downloading the playlist…");
        // Found here, on the main thread
        bool songs = static_cast<bool>(SongCore());
        App::Async<Saved>([id = event.id, songs] {
            auto saved = Save(id);
            // Right after the start, SongCore doesn't know yet which maps are there
            for (int i = 0; songs && i < 240 && !SongCore().loaded(); i++) std::this_thread::sleep_for(std::chrono::milliseconds(500));
            return saved;
        }, [event](Saved& saved) {
            if (!saved.error.empty()) {
                busy.clear();
                return Say(event.id, "<color=#FF8888>" + Format::Plain(saved.error, 200));
            }
            if (SongCore()) GetMaps(event, saved);
            else Finish(event, saved.again, {});
        });
    }

    bool Busy() { return !busy.empty(); }

    std::string Said(std::string const& event) {
        auto found = said.find(event);
        return found == said.end() ? "" : found->second;
    }

    void OnChange(std::function<void()> callback) { changed = std::move(callback); }

    void Install() {
        MetaCore::Events::AddCallback(MetaCore::Events::GameplaySceneStarted, [] { playing = true; });
        MetaCore::Events::AddCallback(MetaCore::Events::GameplaySceneEnded, [] { playing = false; });
        Restart::OnRestart([] { playing = false; });
    }
}
