#pragma once
// Puts a newer mod in the place of this one. The game loads it at its next start.
#include <filesystem>
#include <mutex>

#include "core/client.hpp"
#include "core/http.hpp"

namespace HighSaber {
    struct ModUpdate { std::string version, file; int64_t size = 0; };

    /// Versions are major.minor.build, the last one counting every build: "0.1.27" is newer than "0.1.9", and both are newer than the old "0.0.1-dev.r26"
    bool IsNewer(std::string const& version, std::string const& than);

    /// The newest mod for a version of the game, such as 1.40.8. 404 when there is none.
    Answer<ModUpdate> GetModUpdate(Server const& server, std::string const& game);
    /// The qmod itself
    Http::Response GetModFile(Server const& server, ModUpdate const& update);

    class Updater {
       public:
        /// mod: the library the game loads. packages: where mod managers keep what they installed. own: a folder for this.
        Updater(std::filesystem::path mod, std::filesystem::path packages, std::filesystem::path own, std::string running, std::string game);

        /// Call once when the game starts. After two starts of a new version that never reached the menu, puts the old one back.
        void Starting();
        /// The menu is there, so this version works
        void Works();
        /// This version didn't work here
        bool Refused(std::string const& version) const;
        /// Empty when it is in place, or why not, for the player to read
        std::string Install(std::string const& qmod, ModUpdate const& update);

       private:
        std::filesystem::path const mod, packages, own;
        std::string const running, game;
        mutable std::mutex mutex;
    };
}
