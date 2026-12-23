#pragma once
#include <array>
#include <vector>

#include "HMUI/ImageView.hpp"
#include "TMPro/TextMeshProUGUI.hpp"
#include "core/client.hpp"

namespace HighSaber {
    /// The pictures of what a map asks for, in front of a centred line of text
    class SignRow {
    public:
        /// Shows them. The text is already set, and makes room. None: the text is on its own
        void Show(TMPro::TextMeshProUGUI* text, std::vector<Sign> const& signs, float size);
        /// Its text is gone
        void Forget() { images = {}; }

    private:
        std::array<UnityW<HMUI::ImageView>, 4> images;
    };
}
