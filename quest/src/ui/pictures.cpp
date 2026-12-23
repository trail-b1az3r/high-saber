#include "ui/pictures.hpp"

#include <unordered_map>
#include <vector>

#include "TMPro/TextAlignmentOptions.hpp"
#include "UnityEngine/HideFlags.hpp"
#include "UnityEngine/Object.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Sprite.hpp"
#include "UnityEngine/Texture2D.hpp"
#include "app.hpp"
#include "bsml/shared/BSML-Lite.hpp"
#include "bsml/shared/Helpers/utilities.hpp"
#include "main.hpp"

using namespace UnityEngine;

namespace HighSaber::Pictures {
    static constexpr int Largest = 128;
    static Color const Empty{0.36f, 0.16f, 0.5f, 1};

    /// By server, player and when it was set. One that couldn't be loaded has no sprite until the game restarts.
    static std::unordered_map<std::string, UnityW<Sprite>> known;
    static std::unordered_map<std::string, std::vector<Place>> waiting;
    /// Rows are used again for other players while a picture loads
    static std::unordered_map<HMUI::ImageView*, std::string> wanted;

    static Sprite* Load(std::string const& bytes, int largest) {
        ArrayW<uint8_t> data(static_cast<il2cpp_array_size_t>(bytes.size()));
        std::copy(bytes.begin(), bytes.end(), data.begin());
        auto texture = BSML::Utilities::LoadTextureRaw(data);
        if (!texture) return nullptr;
        if (largest && (texture->width > largest || texture->height > largest)) {
            auto small = BSML::Utilities::DownScaleTexture(texture, {largest, largest, true, true});
            if (small && small != texture) {
                Object::Destroy(texture);
                texture = small;
            }
        }
        auto sprite = BSML::Utilities::LoadSpriteFromTexture(texture);
        // The game clears away what nothing on screen uses when it changes scenes
        texture->hideFlags = HideFlags::DontUnloadUnusedAsset;
        if (sprite) sprite->hideFlags = HideFlags::DontUnloadUnusedAsset;
        return sprite;
    }

    static void Fill(Place place, Sprite* sprite) {
        if (!place.image || !place.letter) return;
        place.image->sprite = sprite ? sprite : BSML::Utilities::ImageResources::GetWhitePixel();
        place.image->color = sprite ? Color{1, 1, 1, 1} : Empty;
        place.letter->gameObject->active = !sprite;
    }

    Place Make(Transform* parent, Vector2 at, float size) {
        auto image = BSML::Lite::CreateImage(parent, BSML::Utilities::ImageResources::GetWhitePixel(), at, {size, size});
        image->preserveAspect = true;
        image->raycastTarget = false;
        auto letter = BSML::Lite::CreateText(image->transform, "", TMPro::FontStyles::Normal, size * 0.7f, {0, 0}, {size, size});
        letter->alignment = TMPro::TextAlignmentOptions::Center;
        letter->raycastTarget = false;
        return {image, letter};
    }

    void Show(Place place, int64_t player, int64_t version, std::string const& name) {
        if (!place.image || !place.letter) return;
        size_t end = name.empty() ? 0 : 1;
        while (end < name.size() && (static_cast<unsigned char>(name[end]) & 0xC0) == 0x80) end++;
        auto first = name.substr(0, end);
        place.letter->text = first == "<" ? "" : first;
        auto server = App::CurrentServer();
        auto key = version ? server.address + " " + std::to_string(player) + " " + std::to_string(version) : "";
        wanted[place.image.ptr()] = key;
        auto found = known.find(key);
        if (key.empty() || found != known.end()) {
            Fill(place, found != known.end() && found->second ? found->second.ptr() : nullptr);
            return;
        }
        Fill(place, nullptr);
        auto& line = waiting[key];
        line.push_back(place);
        if (line.size() > 1) return;
        App::Async<Answer<std::string>>([=] { return GetPicture(server, player, version); }, [key](Answer<std::string>& answer) {
            auto line = std::move(waiting[key]);
            waiting.erase(key);
            Sprite* sprite = answer.value ? Load(*answer.value, Largest) : nullptr;
            // Without an answer from the server the next look asks again
            if (sprite || answer.status) known[key] = sprite;
            for (auto& place : line) if (place.image && wanted[place.image.ptr()] == key) Fill(place, sprite);
        });
    }

    void Set(HMUI::ImageView* image, std::string const& png) {
        UnityW<Sprite> before = image->sprite;
        auto sprite = png.empty() ? nullptr : Load(png, 0);
        image->sprite = sprite;
        image->enabled = sprite != nullptr;
        if (!before) return;
        if (UnityW<Texture2D> texture = before->texture) Object::Destroy(texture);
        Object::Destroy(before);
    }

    // A space at the start, which no address of a server has
    Sprite* Kept(std::string const& name) {
        auto found = known.find(" " + name);
        return found != known.end() && found->second ? found->second.ptr() : nullptr;
    }
    Sprite* Keep(std::string const& name, std::string const& png) {
        if (auto before = Kept(name)) return before;
        auto sprite = Load(png, 0);
        if (sprite) known[" " + name] = sprite;
        return sprite;
    }

    void Reset() {
        known.clear();
        waiting.clear();
        wanted.clear();
    }
}
