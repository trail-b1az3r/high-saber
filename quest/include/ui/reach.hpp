#pragma once

#include "UnityEngine/Transform.hpp"

/// The game doesn't notice the pointer far around the bent screens, or on what a mask of the game would cut off. This does, for the
/// parts of this mod that stand there: whenever the game finds nothing under the pointer, it looks at them itself.
namespace HighSaber::Reach {
    void Install();
    /// Everything that can be pointed at under `root`. What was added last comes first
    void Add(UnityEngine::Transform* root);
}
