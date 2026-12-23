#pragma once
// The game's screens are bent around the player. Where a pointer meets one, as numbers alone.
#include <array>
#include <optional>

namespace HighSaber::Curve {
    /// Where on the screen, as if it was flat, and how many times the direction away
    struct Touch { float x, y, times; };
    /// `from` and `along` as seen from the screen: its middle is 0, its right is x and what lies behind it is z. A radius under 1 is a flat one.
    std::optional<Touch> Meet(std::array<float, 3> const& from, std::array<float, 3> const& along, float radius);
    /// The same place in the room of the screen
    std::array<float, 3> Bend(float x, float y, float radius);
}
