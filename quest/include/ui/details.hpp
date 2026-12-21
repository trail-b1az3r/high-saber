#pragma once
#include "UnityEngine/Transform.hpp"
#include "core/client.hpp"

/// The window of one score, with its replay and the coach
namespace HighSaber::Details {
    void Show(UnityEngine::Transform* parent, Score const& score, bool mine);
    void Hide();
    /// The game restarted: every object is gone
    void Reset();
}
