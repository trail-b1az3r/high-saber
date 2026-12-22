#pragma once

#include <functional>

/// The game throws its menus away and builds them again, for example after a change of settings
namespace HighSaber::Restart {
    /// Runs right before that, so that nothing old is touched afterwards
    void OnRestart(std::function<void()> callback);
    void Install();
}
