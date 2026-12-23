#include "ui/windows.hpp"

#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Vector2.hpp"

using namespace UnityEngine;

namespace HighSaber::Windows {
    /// How far past the screen clicks count, about as much as a screen is high
    static constexpr float Beyond = 80;

    void Open(BSML::ModalView* window) {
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
