#pragma once
#include <string>

/// Newer versions of the mod, from HighSaber's own address
namespace HighSaber::Updates {
    /// First of all, so that a version that breaks something can be taken back
    void Install();
    /// Looks for one in the background, if the player wants that
    void Look();
    /// The main menu is there
    void Works();
    /// For the player to read. Empty: nothing new. Main thread only.
    std::string const& State();
    /// The version that comes with the next start of the game, such as r20. Empty: none. Main thread only.
    std::string const& Ready();
}
