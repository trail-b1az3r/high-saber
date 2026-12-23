#pragma once
#include <cstdint>
#include <string>

#include "HMUI/ImageView.hpp"
#include "TMPro/TextMeshProUGUI.hpp"
#include "UnityEngine/Transform.hpp"

/// Profile pictures, and other pictures from bytes
namespace HighSaber::Pictures {
    /// A square for a player's picture. Without one it has the first letter of their name.
    struct Place {
        UnityW<HMUI::ImageView> image;
        UnityW<TMPro::TextMeshProUGUI> letter;
        bool round = false;
    };
    Place Make(UnityEngine::Transform* parent, UnityEngine::Vector2 at, float size, bool round = false);
    /// One of Draw::Glyph's pictures
    UnityEngine::Sprite* Glyph(std::string const& name);
    /// Loads it from the server once, then keeps it. Main thread only.
    void Show(Place place, int64_t player, int64_t version, std::string const& name);
    /// Shows a PNG and drops the picture that was there. Empty bytes only do the second.
    void Set(HMUI::ImageView* image, std::string const& png);
    /// A picture that isn't a player's, from bytes. Loaded once for each name and kept. Null when it can't be shown.
    UnityEngine::Sprite* Keep(std::string const& name, std::string const& png);
    /// The one from before, or null
    UnityEngine::Sprite* Kept(std::string const& name);
    /// The game restarted: every object is gone
    void Reset();
}
