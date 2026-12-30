#pragma once

#include "bsml/shared/BSML/Components/ModalView.hpp"

namespace HighSaber::Windows {
    /// Shows a window that a click anywhere outside of it closes, also above and below the screen it belongs to. Nothing behind it shines through
    void Open(BSML::ModalView* window);
}
