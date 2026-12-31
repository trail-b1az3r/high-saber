#pragma once
// What the parts of the mod share: the server, the upload queue, and moving work between threads.
#include <functional>
#include <string>

#include "core/avatar.hpp"
#include "core/client.hpp"
#include "core/sabers.hpp"
#include "core/uploads.hpp"

namespace HighSaber::App {
    void Init();
    /// The mod's own folder on the headset
    std::string Folder();

    /// highsaber.ing before the headset is linked: scores, replays and news are there for everyone
    Server CurrentServer();
    void SetServer(std::string address, bool found);
    void SetLink(std::string token, std::string name);

    /// Queues a recording. Any thread.
    void Post(std::string const& bsrp);
    void PostAttempt(std::string const& bsrp, std::string const& ending);

    struct Sabers {
        std::vector<SaberPreset> presets;
        SaberChoice choice;
        std::string section;
        /// How many files of the saber mod were searched for the preset in use
        size_t settings = 0;
    };
    /// The ReeSabers presets on this headset, and the ones the player uses as the REES section. Reads files.
    Sabers FindSabers(std::string const& setting);
    /// The custom avatar the player wears, if any. Reads files.
    std::optional<WornAvatar> FindAvatar();
    /// Whether runs are sent at all. The player's choice, kept when the game closes. Main thread only.
    bool Sends();
    void SetSends(bool on);
    void RetryPosts();
    /// Main thread only
    Uploads::State const& PostState();
    /// Called on the main thread when a post moves on or the link changes. Stays registered.
    void OnChange(std::function<void()> callback);
    void Changed();

    /// Runs `work` in the background, then `done` with its result on the main thread
    void Async(std::function<void()> work, std::function<void()> done);
    template <class T>
    void Async(std::function<T()> work, std::function<void(T&)> done) {
        auto result = std::make_shared<T>();
        Async([=] { *result = work(); }, [=] { done(*result); });
    }

    bool HasMod(std::string_view id);
    /// A Replay mod (Metalit's or the Vivify fork) is playing something back
    bool InReplay();
    bool HasReplay();
    /// The coach needs both, to show the player what it means
    bool CanCoach();
    /// Opens a recording in the Replay mod. False when that failed.
    bool OpenReplay(std::string const& path);
}
