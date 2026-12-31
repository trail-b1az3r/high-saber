#pragma once
// The maps of an event's playlist: what is in it, and putting those that are missing into the game's custom levels.
#include <filesystem>
#include <functional>
#include <string>
#include <vector>

namespace HighSaber::Playlist {
    /// The hash is in small letters
    struct Map { std::string hash, key, name, mapper; };

    /// The maps of a .bplist, each once. What isn't a map by its hash is left out
    std::vector<Map> Read(std::string const& bplist);
    /// "2c7d6 (Usseewa - AllPoland)", as other mods name them, safe as the name of a folder whatever the playlist says
    std::string FolderOf(Map const& map);

    /// Puts a map's zip into `levels`. What went wrong, or nothing. The game never sees half a map
    std::string Unpack(std::string const& zip, std::filesystem::path const& levels, std::string const& folder);

    struct Result {
        int added = 0, had = 0;
        std::vector<std::string> failed;
        /// The first reason
        std::string error;
    };
    /// A map's zip from BeatSaver
    struct Zip { long status = 0; std::string body; };
    Zip Fetch(Map const& map);
    /// Gets each of these and unpacks it. `before` is told how many are done. Blocks. Not for the main thread.
    Result Install(std::vector<Map> const& maps, std::filesystem::path const& levels, std::function<Zip(Map const&)> const& fetch, std::function<void(int)> const& before);
    /// What the player is told in the end
    std::string Summary(Result const& result);
}
