#include "ui/signs.hpp"

#include <algorithm>
#include <unordered_map>

#include "HMUI/HoverHint.hpp"
#include "UnityEngine/HideFlags.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Sprite.hpp"
#include "UnityEngine/Texture2D.hpp"
#include "UnityEngine/Vector4.hpp"
#include "assets.hpp"
#include "bsml/shared/BSML-Lite.hpp"

using namespace UnityEngine;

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

    void SignRow::Show(TMPro::TextMeshProUGUI* text, std::vector<Sign> const& signs, float size) {
        float step = size + 0.6f;
        std::vector<std::pair<Sign const*, Sprite*>> shown;
        for (auto const& sign : signs) if (auto picture = Picture(sign.icon); picture && shown.size() < images.size()) shown.emplace_back(&sign, picture);
        float room = shown.empty() ? 0 : shown.size() * step + 1;
        text->margin = Vector4{room, 0, 0, 0};
        float wide = std::min(text->preferredWidth, text->rectTransform->rect.width - room);
        for (size_t i = 0; i < images.size(); i++) {
            auto& image = images[i];
            if (i >= shown.size()) {
                if (image) image->gameObject->active = false;
                continue;
            }
            auto [sign, picture] = shown[i];
            if (!image) {
                image = BSML::Lite::CreateImage(text->transform, picture, {0, 0}, {size, size});
                image->preserveAspect = true;
                auto rect = image->rectTransform;
                rect->anchorMin = {0.5f, 0.5f};
                rect->anchorMax = {0.5f, 0.5f};
                rect->pivot = {0.5f, 0.5f};
                rect->sizeDelta = {size, size};
                BSML::Lite::AddHoverHint(image, "");
            }
            image->gameObject->active = true;
            image->sprite = picture;
            image->color = ColorOf(sign->kind);
            image->rectTransform->anchoredPosition = {-(wide + room) / 2 + size / 2 + i * step, 0};
            if (auto hint = image->GetComponent<HMUI::HoverHint*>()) hint->text = sign->name;
        }
    }
}
