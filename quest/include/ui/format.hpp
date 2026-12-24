#pragma once
#include <string>

#include "GlobalNamespace/BeatmapDifficulty.hpp"
#include "GlobalNamespace/BeatmapKey.hpp"
#include "core/client.hpp"

namespace HighSaber {
    /// The hash of a custom map, empty for the game's own songs and maps in the making
    /// Whether a map has stars. "rated" ones, songs from the game, have them without giving pp
    inline bool HasStars(std::string const& state) { return state == "ranked" || state == "rated"; }
    std::string MapHash(GlobalNamespace::BeatmapKey const& key);
    std::string DifficultyName(GlobalNamespace::BeatmapDifficulty difficulty);
    std::string ModeName(GlobalNamespace::BeatmapKey const& key);

    namespace Format {
        /// Text of others, without the tags TextMeshPro would follow
        std::string Plain(std::string const& text, size_t longest = 60);
        std::string Accuracy(double accuracy);
        std::string Pp(double pp);
        /// With the modifiers it is for, such as 9.81★ SF DA
        std::string StarRating(Stars const& stars);
        /// Their tags in their colours, with a space after them. At most `most` of them
        std::string Clans(std::vector<HighSaber::ClanTag> const& clans, size_t most = 3);
        /// "GN +35%   PM +32%"
        std::string Modifiers(std::vector<std::pair<std::string, double>> const& modifiers);
        std::string Number(int value);
        std::string Ago(int64_t unixSeconds);
        /// Such as June 23, 2027
        std::string Date(int64_t unixSeconds);
        std::string Clock(double seconds);
        /// What follows the accuracy in a row: FC and modifiers
        std::string Marks(Score const& score);
        /// "Failed at 42%", or empty for a clear
        std::string Ending(Score const& score);
    }
}
