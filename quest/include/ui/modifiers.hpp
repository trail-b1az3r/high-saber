#pragma once
#include <functional>
#include <string>

/// The modifiers chosen in song select
namespace HighSaber::Modifiers {
    /// Those that change what a map is worth, such as SF,DA. On the main thread
    std::string Chosen();
    /// Called a moment after the player switched one
    void OnChange(std::function<void()> callback);
    void Install();
}
