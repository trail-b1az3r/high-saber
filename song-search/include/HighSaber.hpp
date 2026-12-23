#pragma once

#include <functional>
#include <optional>
#include <string>

#include "song-details/shared/Data/Song.hpp"
#include "song-details/shared/Data/SongDifficulty.hpp"

/// What is ranked on the player's HighSaber server. The list is kept on the headset, so the filter also works offline.
namespace BetterSongSearch::HighSaber {
    /// Loads the stored list the first time and asks the server for a new one, at most every few minutes. Doesn't block.
    void Refresh();
    bool IsRanked(SongDetailsCache::Song const* song);
    /// Empty when this difficulty isn't ranked
    std::optional<float> Stars(SongDetailsCache::SongDifficulty const* diff);
    /// What came of a request: one or two words for the button, and the whole of it for pointing at the button
    struct Asked {
        std::string says, why;
        bool again = false;
    };
    /// Asks for the map to be ranked, as the player the HighSaber mod is linked to. Calls back on the main thread.
    void Request(std::string hash, std::function<void(Asked)> done);
}  // namespace BetterSongSearch::HighSaber
