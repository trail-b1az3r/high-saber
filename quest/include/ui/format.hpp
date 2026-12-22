#pragma once
#include <string>

#include "GlobalNamespace/BeatmapDifficulty.hpp"
#include "GlobalNamespace/BeatmapKey.hpp"
#include "core/client.hpp"

namespace HighSaber {
    /// The hash of a custom map, empty for the game's own songs and maps in the making
    std::string MapHash(GlobalNamespace::BeatmapKey const& key);
    std::string DifficultyName(GlobalNamespace::BeatmapDifficulty difficulty);
    std::string ModeName(GlobalNamespace::BeatmapKey const& key);

    namespace Format {
        /// Text of others, without the tags TextMeshPro would follow
        std::string Plain(std::string const& text, size_t longest = 60);
        std::string Accuracy(double accuracy);
        std::string Pp(double pp);
        std::string StarRating(double stars);
        /// "Tech map", "Speed map" or "Acc map", with room after it. Empty when unknown
        std::string MapType(HighSaber::Stars const& stars);
        /// Pass, accuracy and tech in their colours
        std::string Triangle(HighSaber::Stars const& stars);
        std::string Number(int value);
        std::string Ago(int64_t unixSeconds);
        std::string Clock(double seconds);
        /// What follows the accuracy in a row: FC and modifiers
        std::string Marks(Score const& score);
        /// "Failed at 42%", or empty for a clear
        std::string Ending(Score const& score);
    }
}
