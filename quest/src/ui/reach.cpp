#include "ui/reach.hpp"

#include <vector>

#include "GlobalNamespace/VRController.hpp"
#include "HMUI/CurvedCanvasSettings.hpp"
#include "System/Collections/Generic/List_1.hpp"
#include "UnityEngine/Canvas.hpp"
#include "UnityEngine/EventSystems/BaseRaycaster.hpp"
#include "UnityEngine/EventSystems/EventSystem.hpp"
#include "UnityEngine/EventSystems/PointerEventData.hpp"
#include "UnityEngine/EventSystems/RaycastResult.hpp"
#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/Rect.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/UI/Graphic.hpp"
#include "UnityEngine/UI/RectMask2D.hpp"
#include "UnityEngine/Vector3.hpp"
#include "VRUIControls/VRInputModule.hpp"
#include "VRUIControls/VRPointer.hpp"
#include "core/curve.hpp"
#include "main.hpp"
#include "restart.hpp"

using namespace UnityEngine;

namespace HighSaber::Reach {
    static std::vector<UnityW<Transform>> roots;

    static bool Within(RectTransform* shape, Vector3 at) {
        auto own = shape->InverseTransformPoint(at);
        auto rect = shape->rect;
        return own.x >= rect.xMin && own.x <= rect.xMax && own.y >= rect.yMin && own.y <= rect.yMax;
    }

    /// The topmost thing under `root` at a place of the flat screen
    static UI::Graphic* Topmost(Transform* root, Vector3 at) {
        auto all = root->GetComponentsInChildren<UI::Graphic*>();
        // They come in the order they are drawn in
        for (int i = static_cast<int>(all.size()) - 1; i >= 0; i--) {
            auto graphic = all[i];
            if (!graphic || !graphic->enabled || !graphic->raycastTarget || !Within(graphic->rectTransform, at)) continue;
            // A row that is scrolled out of its list isn't there. Masks above the root are the game's, and those don't count
            bool shown = true;
            for (auto up = graphic->transform->parent; up && up.unsafePtr() != root && shown; up = up->parent)
                if (auto mask = up->GetComponent<UI::RectMask2D*>()) shown = Within(mask->rectTransform, at);
            if (shown) return graphic;
        }
        return nullptr;
    }

    /// Where the controller that points stands. Null without one
    static Transform* Pointer(EventSystems::EventSystem* system) {
        if (!system || !system->m_CurrentInputModule) return nullptr;
        auto input = il2cpp_utils::try_cast<VRUIControls::VRInputModule>(system->m_CurrentInputModule.unsafePtr()).value_or(nullptr);
        if (!input || !input->_vrPointer) return nullptr;
        auto hand = input->_vrPointer->_lastSelectedVrController;
        return hand && hand->viewAnchorTransform ? hand->viewAnchorTransform.unsafePtr() : nullptr;
    }

    /// Where a line meets the screen that `part` belongs to
    static std::optional<Curve::Touch> Meet(Transform* part, Transform* screen, Vector3 from, Vector3 along) {
        auto bent = part->GetComponentInParent<HMUI::CurvedCanvasSettings*>();
        auto a = screen->InverseTransformPoint(from), b = screen->InverseTransformVector(along);
        return Curve::Meet({a.x, a.y, a.z}, {b.x, b.y, b.z}, bent ? bent->radius : 0);
    }

    std::optional<Vector2> On(RectTransform* shape) {
        auto pointer = Pointer(EventSystems::EventSystem::get_current());
        auto canvas = shape->GetComponentInParent<Canvas*>();
        if (!pointer || !canvas) return std::nullopt;
        auto screen = canvas->rootCanvas->transform;
        auto touch = Meet(shape, screen.unsafePtr(), pointer->position, pointer->forward);
        if (!touch) return std::nullopt;
        auto at = screen->TransformPoint({touch->x, touch->y, 0});
        if (!Within(shape, at)) return std::nullopt;
        auto own = shape->InverseTransformPoint(at);
        auto rect = shape->rect;
        return Vector2{(own.x - rect.xMin) / rect.width, (own.y - rect.yMin) / rect.height};
    }

    static void Look(EventSystems::EventSystem* system, EventSystems::PointerEventData* data, System::Collections::Generic::List_1<EventSystems::RaycastResult>* found) {
        auto pointer = Pointer(system);
        if (!pointer) return;
        auto from = pointer->position, along = pointer->forward;
        for (size_t i = roots.size(); i-- > 0;) {
            auto root = roots[i];
            if (!root || !root->gameObject->activeInHierarchy) continue;
            auto canvas = root->GetComponentInParent<Canvas*>();
            auto by = root->GetComponentInParent<EventSystems::BaseRaycaster*>();
            if (!canvas || !by || !by->isActiveAndEnabled) continue;
            auto bent = root->GetComponentInParent<HMUI::CurvedCanvasSettings*>();
            float radius = bent ? bent->radius : 0;
            auto screen = canvas->rootCanvas->transform;
            auto touch = Meet(root.unsafePtr(), screen.unsafePtr(), from, along);
            if (!touch) continue;
            auto graphic = Topmost(root.unsafePtr(), screen->TransformPoint({touch->x, touch->y, 0}));
            if (!graphic) continue;
            auto [x, y, z] = Curve::Bend(touch->x, touch->y, radius);
            // The direction is one unit long, so the times are the distance
            EventSystems::RaycastResult hit;
            hit.m_GameObject = graphic->gameObject;
            hit._cordl_module = by;
            hit.distance = touch->times;
            hit.index = 0;
            hit.depth = graphic->depth;
            hit.sortingGroupID = hit.sortingGroupOrder = 0;
            hit.sortingLayer = canvas->cachedSortingLayerValue;
            hit.sortingOrder = canvas->sortingOrder;
            hit.worldPosition = screen->TransformPoint({x, y, z});
            hit.worldNormal = {0, 0, 0};
            hit.screenPosition = {touch->x, touch->y};
            hit.displayIndex = 0;
#ifdef BEAT_SABER_1_45_3
            hit.origin = from;
            hit.document = nullptr;
            hit.element = nullptr;
#endif
            found->Add(hit);
            return;
        }
    }

    MAKE_HOOK_MATCH(Looks, &EventSystems::EventSystem::RaycastAll, void, EventSystems::EventSystem* self, EventSystems::PointerEventData* data, System::Collections::Generic::List_1<EventSystems::RaycastResult>* found) {
        Looks(self, data, found);
        if (found && found->Count == 0 && !roots.empty()) Look(self, data, found);
    }

    void Add(Transform* root) {
        std::erase_if(roots, [](UnityW<Transform>& old) { return !old; });
        roots.emplace_back(root);
    }

    void Install() {
        INSTALL_HOOK(logger, Looks);
        Restart::OnRestart([] { roots.clear(); });
    }
}
