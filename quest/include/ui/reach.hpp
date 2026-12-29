#pragma once

#include <optional>

#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Transform.hpp"
#include "UnityEngine/Vector2.hpp"

/// The game doesn't notice the pointer far around the bent screens, or on what a mask of the game would cut off. This does, for the
/// parts of this mod that stand there: whenever the game finds nothing under the pointer, it looks at them itself.
namespace HighSaber::Reach {
    void Install();
    /// Everything that can be pointed at under `root`. What was added last comes first
    void Add(UnityEngine::Transform* root);
    /// Where the pointer is on `shape`: 0, 0 is its lower left corner and 1, 1 the upper right one. Empty when it points elsewhere
    std::optional<UnityEngine::Vector2> On(UnityEngine::RectTransform* shape);
}
