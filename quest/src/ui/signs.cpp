#include "ui/signs.hpp"

#include <algorithm>
#include <unordered_map>

#include "TMPro/FontStyles.hpp"
#include "TMPro/TextAlignmentOptions.hpp"
#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/HideFlags.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Sprite.hpp"
#include "UnityEngine/Texture2D.hpp"
#include "UnityEngine/Rect.hpp"
#include "UnityEngine/UI/LayoutElement.hpp"
#include "UnityEngine/Vector3.hpp"
#include "UnityEngine/Vector4.hpp"
#include "assets.hpp"
#include "bsml/shared/BSML-Lite.hpp"
#include "bsml/shared/BSML/Components/Backgroundable.hpp"
#include "core/draw.hpp"
#include "main.hpp"
#include "ui/pictures.hpp"

using namespace UnityEngine;

// From MetaCore 2.0.7 on, PNG_SPRITE looks for the pictures here
using namespace IncludedAssets;

namespace HighSaber {
    static Sprite* Load(std::string const& icon) {
        // Null for one that only a newer server knows
        if (icon == "bombs") return PNG_SPRITE(type_bombs);
        if (icon == "camel") return PNG_SPRITE(type_camel);
        if (icon == "cheetah") return PNG_SPRITE(type_cheetah);
        if (icon == "cobra") return PNG_SPRITE(type_cobra);
        if (icon == "fitbeat") return PNG_SPRITE(type_fitbeat);
        if (icon == "linear") return PNG_SPRITE(type_linear);
        if (icon == "penguin") return PNG_SPRITE(type_penguin);
        if (icon == "rabbit") return PNG_SPRITE(type_rabbit);
        if (icon == "rattlesnake") return PNG_SPRITE(type_rattlesnake);
        if (icon == "seal") return PNG_SPRITE(type_seal);
        if (icon == "snail") return PNG_SPRITE(type_snail);
        if (icon == "turtle") return PNG_SPRITE(type_turtle);
        return nullptr;
    }

    static Sprite* Picture(std::string const& icon) {
        static std::unordered_map<std::string, UnityW<Sprite>> known;
        auto& sprite = known[icon];
        if (!sprite) {
            sprite = Load(icon);
            // The game clears away what nothing on screen uses when it changes scenes
            if (sprite) {
                sprite->hideFlags = HideFlags::DontUnloadUnusedAsset;
                sprite->texture->hideFlags = HideFlags::DontUnloadUnusedAsset;
            }
        }
        return sprite.unsafePtr();
    }

    // The website's colours
    static Color ColorOf(std::string const& kind) {
        if (kind == "tech") return {1, 0.36f, 0.54f, 1};
        if (kind == "speed") return {0.55f, 1, 1, 1};
        if (kind == "acc") return {1, 0.3f, 1, 1};
        if (kind == "stamina") return {1, 0.71f, 0.33f, 1};
        return {0.69f, 0.66f, 0.84f, 1};
    }

    static RectTransform* Middle(Component* thing, Vector2 at, Vector2 size) {
        auto rect = thing->GetComponent<RectTransform*>();
        rect->anchorMin = {0.5f, 0.5f};
        rect->anchorMax = {0.5f, 0.5f};
        rect->pivot = {0.5f, 0.5f};
        rect->sizeDelta = size;
        rect->anchoredPosition = at;
        return rect;
    }

    HMUI::ImageView* RoundBox(Transform* parent, Vector2 at, Vector2 size) {
        auto rect = GameObject::New_ctor("HighSaberBox")->AddComponent<RectTransform*>();
        rect->SetParent(parent, false);
        Middle(rect, at, size);
        auto back = rect->gameObject->AddComponent<BSML::Backgroundable*>();
        back->ApplyBackground("round-rect-panel");
        back->background->raycastTarget = false;
        return back->background;
    }

    // ---- the panel under the pointer ----

    void SignPanel::Place(Transform* to, bool over) {
        parent = to;
        above = over;
    }

    void SignPanel::Build() {
        auto back = RoundBox(parent, {0, 0}, {44, 44});
        box = back->rectTransform;
        box->gameObject->AddComponent<UI::LayoutElement*>()->ignoreLayout = true;
        triangle = BSML::Lite::CreateImage(box, nullptr, {0, -2}, {30, 27});
        triangle->raycastTarget = false;
        // Nothing behind it may shine through. The box's own material is always see-through
        back->material = triangle->material;
        back->color = {0.05f, 0.03f, 0.1f, 1};
        auto text = [&](float size, Vector2 at, Vector2 room) {
            auto made = BSML::Lite::CreateText(box, "", TMPro::FontStyles::Italic, size, at, room);
            Middle(made, at, room);
            made->alignment = TMPro::TextAlignmentOptions::Center;
            made->enableWordWrapping = false;
            made->richText = true;
            made->raycastTarget = false;
            return made;
        };
        title = text(4.4f, {0, 0}, {40, 6});
        values[0] = text(3.2f, {-13, 13}, {18, 5});
        values[1] = text(3.2f, {13, 13}, {18, 5});
        values[2] = text(3.2f, {0, -19}, {30, 5});
        drawn = {-1, -1, -1};
    }

    void SignPanel::Open(HMUI::ImageView* at, Sign const& sign, Stars const* stars) {
        if (!parent) return;
        if (!box) Build();
        title->text = Meaning(sign);
        // Its text is as wide as it needs, so a panel without a triangle is too
        Vector2 size = stars ? Vector2{44, 46} : Vector2{std::max(16.0f, title->preferredWidth + 6), 8};
        box->sizeDelta = size;
        title->rectTransform->anchoredPosition = {0, stars ? 19.0f : 0.0f};
        triangle->gameObject->active = stars != nullptr;
        for (auto text : values) text->gameObject->active = stars != nullptr;
        if (stars) {
            std::array<double, 3> now{stars->tech, stars->acc, stars->pass};
            if (now != drawn) {
                Pictures::Set(triangle, Draw::MapTriangle(*stars));
                drawn = now;
            }
            values[0]->text = fmt::format("<color=#FF5C8A>Tech {:.2f}★</color>", stars->tech);
            values[1]->text = fmt::format("<color=#FF4DFF>Acc {:.2f}★</color>", stars->acc);
            values[2]->text = fmt::format("<color=#8CFFFF>Pass {:.2f}★</color>", stars->pass);
        }
        box->gameObject->active = true;
        box->SetAsLastSibling();
        auto point = parent->InverseTransformPoint(at->transform->position);
        float away = size.y / 2 + 4.5f;
        box->localPosition = Vector3{point.x, point.y + (above ? away : -away), 0};
    }

    void SignPanel::Close() { if (box) box->gameObject->active = false; }

    void SignPanel::Forget() {
        parent = nullptr;
        box = nullptr;
        title = nullptr;
        triangle = nullptr;
        values = {};
    }

    // ---- the pictures ----

    void SignRow::Show(TMPro::TextMeshProUGUI* text, Stars const& of, float size, bool boxes) {
        // What it was open for may be gone
        panel.Close();
        stars = of;
        float const gap = boxes ? 1 : 0.6f, tall = size + (boxes ? 1.2f : 0), step = tall + gap, sides = boxes ? 1.5f : 0;
        size_t shown = 0;
        for (size_t i = 0; i < stars.signs.size() && shown < places.size(); i++) if (Picture(stars.signs[i].icon)) which[shown++] = i;
        float room = shown ? shown * step + (boxes ? sides : 1 - gap) : 0;
        text->margin = boxes ? Vector4{0, 0, room, 0} : Vector4{room, 0, 0, 0};
        float wide = std::min(text->preferredWidth, text->rectTransform->rect.width - room);
        // The text's middle, now that it has made room
        float middle = (boxes ? -room : room) / 2;
        if (boxes) {
            if (!textBox) {
                textBox = RoundBox(text->transform->parent, {0, 0}, {0, 0});
                // Behind the text, which has its place already
                textBox->transform->SetSiblingIndex(text->transform->GetSiblingIndex());
            }
            textBox->gameObject->active = text->gameObject->activeSelf && wide > 0.5f;
            Middle(textBox, {middle, 0}, {wide + sides * 2, tall});
        }
        for (size_t i = 0; i < places.size(); i++) {
            auto& [image, box] = places[i];
            if (i >= shown) {
                if (image) image->gameObject->active = false;
                if (box) box->gameObject->active = false;
                continue;
            }
            auto const& sign = stars.signs[which[i]];
            float x = boxes ? middle + wide / 2 + sides + gap + tall / 2 + i * step : -(wide + room) / 2 + size / 2 + i * step;
            if (!image) {
                if (boxes) box = RoundBox(text->transform, {0, 0}, {tall, tall});
                image = BSML::Lite::CreateClickableImage(text->transform, nullptr, nullptr, {0, 0}, {size, size});
                image->preserveAspect = true;
                image->onEnter = [this, i] {
                    if (!places[i].image || which[i] >= stars.signs.size()) return;
                    panel.Open(places[i].image, stars.signs[which[i]], which[i] == 0 ? &stars : nullptr);
                };
                image->onExit = [this] { panel.Close(); };
            }
            image->gameObject->active = true;
            image->sprite = Picture(sign.icon);
            image->set_defaultColor(ColorOf(sign.kind));
            image->set_highlightColor({1, 1, 1, 1});
            image->set_isHighlighted(false);
            Middle(image, {x, 0}, {size, size});
            if (box) {
                box->gameObject->active = true;
                Middle(box, {x, 0}, {tall, tall});
            }
        }
    }

    void SignRow::Forget() {
        places = {};
        textBox = nullptr;
        stars = {};
        panel.Forget();
    }
}
