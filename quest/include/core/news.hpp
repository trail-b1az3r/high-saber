#pragma once
// The parts of the news panel that don't need the game: its words, and where it stands.
#include <cstdint>
#include <string>
#include <vector>

#include "core/client.hpp"

namespace HighSaber::News {
    enum class State { Soon, On, Over };
    State StateOf(NewsItem const& event, int64_t now);
    /// "3 days", "1 hour", at least "1 minute"
    std::string Span(int64_t seconds);
    /// When an event starts and ends in the headset's own time, or the day of a post
    std::string Deadline(NewsItem const& item, int64_t now);
    /// Safe to use as a file name whatever the server calls the event
    std::string PlaylistFile(std::string const& event);

    /// What something covers on the screen on the right, from its middle
    struct Area { float left, right, bottom, top; };
    /// Where a panel of this width, reaching `half` up and down, begins: right of everything in `beside`, and past what it would touch in `others`.
    /// In the middle when nothing is there. When `others` leave no room within reach, they are ignored.
    float LeftEdge(std::vector<Area> const& beside, std::vector<Area> const& others, float width, float half, float gap);
}
