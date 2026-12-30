#include "ui/windows.hpp"

#include "HMUI/ImageView.hpp"
#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/Object.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Vector2.hpp"
#include "bsml/shared/BSML-Lite.hpp"

using namespace UnityEngine;

namespace HighSaber::Windows {
    /// How far past the screen clicks count, about as much as a screen is high
    static constexpr float Beyond = 80;

    /// The game's own back is always see-through, so the scores behind a window ran into its text. As with the panel of signs
    static void MakeSolid(BSML::ModalView* window) {
        auto place = window->transform->Find("BG");
        if (!place) return;
        auto back = place->GetComponent<HMUI::ImageView*>();
        if (!back) return;
        auto plain = BSML::Lite::CreateImage(window->transform, nullptr, {0, 0}, {0, 0});
        back->material = plain->material;
        Object::Destroy(plain->gameObject);
        back->_gradient = false;
        back->color = {0.05f, 0.03f, 0.1f, 1};
    }

    void Open(BSML::ModalView* window) {
        MakeSolid(window);
        window->Show();
        // The game catches clicks with an invisible sheet as large as the screen. These windows are as high as that screen,
        // and the header stands even higher, so there would be nothing to click on above them.
        if (!window->_blockerGO) return;
        auto sheet = window->_blockerGO->GetComponent<RectTransform*>();
        if (!sheet) return;
        auto lower = sheet->offsetMin, upper = sheet->offsetMax;
        sheet->offsetMin = {lower.x, -Beyond};
        sheet->offsetMax = {upper.x, Beyond};
    }
}
