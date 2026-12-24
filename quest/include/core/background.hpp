#pragma once

#include <functional>

namespace HighSaber {
    /// Puts this thread behind the game. A new thread begins with what the one that made it has: on a headset that is the game's own thread,
    /// with its place before all others and its processor core, so packing a recording could hold the menus up until it was done.
    void StepBack();

    /// Work on a thread of its own, behind the game
    void InBackground(std::function<void()> work);
}
