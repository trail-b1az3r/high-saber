#pragma once

#include <optional>

#include "song-details/shared/Data/Song.hpp"
#include "song-details/shared/Data/SongDifficulty.hpp"

/// What is ranked on the player's HighSaber server. The list is kept on the headset, so the filter also works offline.
namespace BetterSongSearch::HighSaber {
    /// Loads the stored list the first time and asks the server for a new one, at most every few minutes. Doesn't block.
    void Refresh();
    bool IsRanked(SongDetailsCache::Song const* song);
    /// Empty when this difficulty isn't ranked
    std::optional<float> Stars(SongDetailsCache::SongDifficulty const* diff);
}  // namespace BetterSongSearch::HighSaber
