#pragma once
#include <array>
#include <vector>

#include "HMUI/ImageView.hpp"
#include "TMPro/TextMeshProUGUI.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Transform.hpp"
#include "bsml/shared/BSML/Components/ClickableImage.hpp"
#include "core/client.hpp"

namespace HighSaber {
    /// The panel under the pointer. For the type of a map it says what it means and has the map's triangle, for the rest only the meaning
    class SignPanel {
    public:
        /// Where it goes, on top of what is there, and whether it opens above or below the picture
        void Place(UnityEngine::Transform* parent, bool above);
        void Open(HMUI::ImageView* at, Sign const& sign, Stars const* stars);
        void Close();
        void Forget();

    private:
        void Build();
        UnityW<UnityEngine::Transform> parent;
        bool above = false;
        UnityW<UnityEngine::RectTransform> box;
        UnityW<TMPro::TextMeshProUGUI> title;
        UnityW<HMUI::ImageView> triangle;
        /// Tech, accuracy and pass
        std::array<UnityW<TMPro::TextMeshProUGUI>, 3> values;
        std::array<double, 3> drawn{-1, -1, -1};
    };

    /// The pictures of what a map asks for, next to a centred line of text
    class SignRow {
    public:
        /// Shows the signs of `stars`. The text is already set, and makes room. With `boxes`, the text and each picture
        /// stand in a box of their own and the pictures come last, like in BeatLeader's header. Otherwise they come first.
        void Show(TMPro::TextMeshProUGUI* text, Stars const& stars, float size, bool boxes = false);
        /// Its text is gone
        void Forget();
        SignPanel panel;

    private:
        struct Place { UnityW<BSML::ClickableImage> image; UnityW<HMUI::ImageView> box; };
        std::array<Place, 4> places;
        UnityW<HMUI::ImageView> textBox;
        /// What the pictures show now
        Stars stars;
        std::array<size_t, 4> which{};
    };

    /// BeatLeader's box with round corners, behind what is added later
    HMUI::ImageView* RoundBox(UnityEngine::Transform* parent, UnityEngine::Vector2 at, UnityEngine::Vector2 size);
}
