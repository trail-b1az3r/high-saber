// The news in the main menu, right of BeatLeader's. Its looks and the way it gets into the menu follow
// BeatLeader's beatleader-qmod, src/UI/MainMenu (MIT, see THIRD_PARTY.md).
#include "ui/news.hpp"

#include <dlfcn.h>

#include <algorithm>
#include <cmath>
#include <ctime>
#include <filesystem>
#include <fstream>
#include <optional>
#include <utility>

#include "GlobalNamespace/MainFlowCoordinator.hpp"
#include "GlobalNamespace/MainMenuViewController.hpp"
#include "HMUI/CurvedCanvasSettings.hpp"
#include "HMUI/ImageView.hpp"
#include "HMUI/Screen.hpp"
#include "HMUI/ScreenSystem.hpp"
#include "HMUI/ScrollView.hpp"
#include "HMUI/Touchable.hpp"
#include "HMUI/ViewController.hpp"
#include "TMPro/TextAlignmentOptions.hpp"
#include "TMPro/TextOverflowModes.hpp"
#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/Object.hpp"
#include "UnityEngine/RectOffset.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/UI/Button.hpp"
#include "UnityEngine/UI/Graphic.hpp"
#include "UnityEngine/UI/LayoutGroup.hpp"
#include "UnityEngine/UI/VerticalLayoutGroup.hpp"
#include "app.hpp"
#include "assets.hpp"
#include "bsml/shared/BSML-Lite.hpp"
#include "bsml/shared/BSML/Components/Backgroundable.hpp"
#include "bsml/shared/BSML/MainThreadScheduler.hpp"
#include "bsml/shared/Helpers/creation.hpp"
#include "conditional-dependencies/shared/main.hpp"
#include "config.hpp"
#include "core/draw.hpp"
#include "core/news.hpp"
#include "main.hpp"
#include "metacore/shared/ui.hpp"
#include "restart.hpp"
#include "ui/format.hpp"
#include "ui/pictures.hpp"
#include "ui/reach.hpp"
#include "ui/windows.hpp"
#include "updates.hpp"

using namespace GlobalNamespace;
using namespace UnityEngine;

// From MetaCore 2.0.7 on, PNG_SPRITE looks for the pictures here
using namespace IncludedAssets;

namespace HighSaber::NewsPanel {
    /// BeatLeader has its posts on the left and its events on the right, each in a box this wide. Here the events stand above
    /// the posts, so that all of it fits beside BeatLeader's. Everything has a fixed place, so nothing can grow out of it.
    static constexpr float Width = 72, Height = 82, Gap = 3, EventsHeight = 34, PostsHeight = Height - EventsHeight - 1;
    static constexpr float RowWidth = 64, RowHeight = 12, PostWidth = 62;
    static constexpr int FreshSeconds = 300;
    static Color const Grey{0.62f, 0.6f, 0.7f, 1}, Row{0, 0, 0, 0.5f}, Hovered{0, 0, 0, 0.9f};

    /// Fills the screen on the right when no other mod does
    static UnityW<HMUI::ViewController> host;
    static UnityW<MainFlowCoordinator> flow;
    static UnityW<RectTransform> panel;
    static UnityW<Transform> events, posts;
    static UnityW<TMPro::TextMeshProUGUI> postsHeader, eventsNotice, postsNotice;
    static UnityW<Sprite> logo;
    static UnityW<HMUI::ImageView> look;
    static UnityW<BSML::ModalView> popup;
    static UnityW<TMPro::TextMeshProUGUI> title, when, about, status;
    static UnityW<UI::Button> download, close;

    static std::vector<NewsItem> news;
    static std::string failure;
    static int64_t loaded;
    static bool loading;
    /// What stands there has to be written again, once it can be seen
    static bool stale;
    /// The one in the popup
    static NewsItem open;
    /// Tells the menu being open now from the times before
    static int visit;

    static RectTransform* Place(Component* thing, Vector2 at, Vector2 size) {
        auto rect = thing->GetComponent<RectTransform*>();
        rect->anchorMin = {0.5f, 0.5f};
        rect->anchorMax = {0.5f, 0.5f};
        rect->pivot = {0.5f, 0.5f};
        rect->sizeDelta = size;
        rect->anchoredPosition = at;
        return rect;
    }

    static RectTransform* Box(Transform* parent, char const* name, Vector2 at, Vector2 size) {
        auto box = GameObject::New_ctor(name)->AddComponent<RectTransform*>();
        box->SetParent(parent, false);
        return Place(box, at, size);
    }

    /// The game sizes a button after its text or its own wish, whatever its rectangle says
    static void PlaceButton(UI::Button* button, Vector2 at, Vector2 size) {
        MetaCore::UI::SetLayoutSize(button, size.x, size.y);
        Place(button, at, size);
    }

    /// As dark as BeatLeader's boxes, which keep the colour of the original
    static HMUI::ImageView* Back(RectTransform* box) {
        auto back = box->gameObject->AddComponent<BSML::Backgroundable*>();
        back->ApplyBackground("round-rect-panel");
        return back->background;
    }

    static HMUI::ImageView* Back(RectTransform* box, Color color) {
        auto back = box->gameObject->AddComponent<BSML::Backgroundable*>();
        back->ApplyBackground("round-rect-panel");
        back->ApplyColor(color);
        // It keeps how see-through the original is
        back->background->color = color;
        return back->background;
    }

    /// With an ellipsis, a line that is even a little higher than its room isn't shown at all. So a single line gets room to spare.
    static TMPro::TextMeshProUGUI* Text(Transform* parent, float size, Vector2 at, Vector2 room, bool wraps) {
        if (!wraps) room.y = std::max(room.y, size * 2);
        auto text = BSML::Lite::CreateText(parent, "", TMPro::FontStyles::Italic, size, at, room);
        Place(text, at, room);
        text->alignment = TMPro::TextAlignmentOptions::Center;
        text->color = {1, 1, 1, 1};
        text->enableWordWrapping = wraps;
        text->overflowMode = TMPro::TextOverflowModes::Ellipsis;
        // Smaller letters before letters are left out
        text->fontSizeMax = size;
        text->fontSizeMin = size * 0.6f;
        text->enableAutoSizing = wraps;
        text->raycastTarget = false;
        return text;
    }

    static void Skew(HMUI::ImageView* image) {
        image->_skew = 0.18f;
        image->__Refresh();
    }

    // ---- the popup ----

    /// PlaylistCore reads the playlists again. It is no requirement of this mod, so its function is looked up.
    static bool ReloadPlaylists(bool all) {
        if (!App::HasMod("PlaylistCore")) return false;
        auto library = dlopen(CondDeps::Internal::find_cond("libplaylistcore.so").c_str(), RTLD_LOCAL | RTLD_NOW);
        // void PlaylistCore::ReloadPlaylists(bool)
        auto reload = library ? reinterpret_cast<void (*)(bool)>(dlsym(library, "_ZN12PlaylistCore15ReloadPlaylistsEb")) : nullptr;
        if (!reload) return false;
        reload(all);
        return true;
    }

    struct Saved { std::string error; bool again = false; };

    /// To where PlaylistManager looks, beside this mod's folder
    static Saved Save(std::string const& event) {
        auto server = App::CurrentServer();
        if (server.address.empty()) server.address = DefaultAddress;
        auto answer = GetEventPlaylist(server, event);
        if (!answer.value) return {answer.error};
        auto own = std::filesystem::path(App::Folder()).lexically_normal();
        auto folder = (own.has_filename() ? own.parent_path() : own.parent_path().parent_path()) / "PlaylistManager" / "Playlists";
        auto to = folder / News::PlaylistFile(event), draft = to;
        draft += ".part";
        std::error_code error;
        std::filesystem::create_directories(folder, error);
        bool again = std::filesystem::exists(to, error);
        std::ofstream file(draft, std::ios::binary);
        file.write(answer.value->data(), static_cast<std::streamsize>(answer.value->size()));
        file.close();
        if (file) std::filesystem::rename(draft, to, error);
        if (!file || error) {
            logger.error("The playlist can't be stored as {}: {}", to.string(), error.message());
            std::filesystem::remove(draft, error);
            return {"The playlist could not be stored on the headset."};
        }
        return {"", again};
    }

    static void Download() {
        download->interactable = false;
        status->text = "Downloading…";
        App::Async<Saved>([event = open.id] { return Save(event); }, [event = open.id, name = open.title](Saved& saved) {
            std::string say = Format::Plain(saved.error, 200);
            if (say.empty()) {
                if (ReloadPlaylists(saved.again)) say = fmt::format("<color=#88FF88>\"{}\" is in your playlists.</color> Songs you don't have can be downloaded there.", Format::Plain(name, 40));
                else if (App::HasMod("PlaylistCore")) say = "The playlist is stored. Restart the game to see it.";
                else say = "The playlist is stored, but only the PlaylistManager mod can show it.";
            }
            if (!popup || open.id != event) return;
            status->text = say;
            download->interactable = true;
        });
    }

    static void Open(NewsItem const& item) {
        if (!popup) return;
        open = item;
        auto now = std::time(nullptr);
        title->text = Format::Plain(item.title, 80);
        when->text = News::Deadline(item, now);
        when->color = item.IsEvent() && News::StateOf(item, now) == News::State::On ? Color{0.53f, 1, 0.53f, 1} : Color{0.79f, 0.72f, 1, 1};
        about->text = Format::Plain(item.text, 500);
        status->text = item.IsEvent() && item.maps == 0 ? "Its maps aren't known yet." : "";
        download->gameObject->active = item.IsEvent();
        download->interactable = item.maps > 0;
        PlaceButton(close, {item.IsEvent() ? 20.f : 0.f, -21}, {20, 8});
        Windows::Open(popup);
    }

    static void BuildPopup() {
        popup = BSML::Lite::CreateModal(panel, {0, 0}, {70, 54}, nullptr);
        // It opens over this panel, not over BeatLeader's
        popup->moveToCenter = false;
        auto inside = popup->transform;
        title = Text(inside, 5, {0, 20.5f}, {64, 9}, true);
        when = Text(inside, 3.4f, {0, 12}, {64, 9}, true);
        about = Text(inside, 3.2f, {0, -1}, {64, 15}, true);
        status = Text(inside, 2.8f, {0, -12.5f}, {64, 7}, true);
        download = BSML::Lite::CreateUIButton(inside, "Download playlist", Download);
        PlaceButton(download, {-12, -21}, {40, 8});
        close = BSML::Lite::CreateUIButton(inside, "Close", [] { if (popup) popup->Hide(); });
        PlaceButton(close, {20, -21}, {20, 8});
    }

    // ---- the list ----

    static std::string Line(NewsItem const& item) {
        auto now = std::time(nullptr);
        if (!item.IsEvent()) return Format::Ago(item.at);
        switch (News::StateOf(item, now)) {
            case News::State::Soon: return "Starts in " + News::Span(item.starts - now);
            case News::State::On: return "<color=#88FF88>Ends in " + News::Span(item.ends - now);
            default: return "<color=#C46A6A>Ended " + Format::Ago(item.ends);
        }
    }

    /// Puts what the server has in place of what stands there, once it is here
    static void ShowPicture(HMUI::ImageView* image, std::string const& name, Answer<std::string> (*get)(Server const&, std::string const&), std::string const& of) {
        if (auto kept = Pictures::Kept(name)) {
            image->sprite = kept;
            return;
        }
        auto server = App::CurrentServer();
        if (server.address.empty()) server.address = DefaultAddress;
        App::Async<Answer<std::string>>([=] { return get(server, of); }, [name, image = UnityW<HMUI::ImageView>(image)](Answer<std::string>& answer) mutable {
            if (!answer.value) return;
            auto sprite = Pictures::Keep(name, *answer.value);
            if (sprite && image) image->sprite = sprite;
        });
    }

    /// As BeatLeader's FeaturedPreviewPanel
    static void AddEvent(NewsItem const& item) {
        auto show = [item] { Open(item); };
        auto row = BSML::Lite::CreateClickableImage(events, look->sprite, show, {0, 0}, {RowWidth, RowHeight});
        row->material = look->material;
        row->type = UI::Image::Type::Sliced;
        row->pixelsPerUnitMultiplier = look->pixelsPerUnitMultiplier;
        row->set_defaultColor(Row);
        row->set_highlightColor(Hovered);
        Skew(row);
        MetaCore::UI::SetLayoutSize(row, RowWidth, RowHeight);
        auto picture = BSML::Lite::CreateImage(row->transform, logo, {-26, 0}, {10, 10});
        picture->preserveAspect = true;
        picture->raycastTarget = false;
        Skew(picture);
        // The one its maker chose, or the covers of its hardest maps
        ShowPicture(picture, "event " + item.id, GetEventPicture, item.id);
        auto name = Text(row->transform, 4, {-0.5f, 2.2f}, {37, 8}, false);
        name->alignment = TMPro::TextAlignmentOptions::Left;
        name->text = Format::Plain(item.title, 60);
        auto line = Text(row->transform, 3, {-0.5f, -2.6f}, {37, 6}, false);
        line->alignment = TMPro::TextAlignmentOptions::Left;
        line->color = Grey;
        line->text = Line(item);
        auto button = BSML::Lite::CreateUIButton(row->transform, "Details", show);
        PlaceButton(button, {24.5f, 0}, {13, 8});
        BSML::Lite::SetButtonTextSize(button, 3);
        if (auto inside = button->GetComponentInChildren<UI::LayoutGroup*>()) inside->padding = RectOffset::New_ctor(0, 0, 0, 0);
    }

    /// As BeatLeader's TextNewsPostPanel: a bar with the picture, the title and when it was, and all of the text under it
    static void AddPost(NewsItem const& item) {
        constexpr float bar = 6, between = 2;
        auto post = Box(posts, "Post", {0, 0}, {PostWidth, bar});
        auto body = Text(post, 3, {0, 0}, {PostWidth - 2, 10}, true);
        body->enableAutoSizing = false;
        body->overflowMode = TMPro::TextOverflowModes::Overflow;
        body->alignment = TMPro::TextAlignmentOptions::TopLeft;
        auto words = Format::Plain(item.text, 1500);
        body->text = words;
        float high = item.text.empty() ? 0 : body->GetPreferredValues(words, PostWidth - 2, 1000).y + 0.5f;
        float all = bar + (high > 0 ? between + high : 0);
        // The list puts posts under each other by the size they have, not by the one they ask for
        Place(post, {0, 0}, {PostWidth, all});
        MetaCore::UI::SetLayoutSize(post, PostWidth, all);
        Place(body, {0, all / 2 - bar - between - high / 2}, {PostWidth - 2, high});
        auto header = Box(post, "Header", {0, (all - bar) / 2}, {PostWidth, bar});
        Skew(Back(header, {0, 0, 0, 0.5f}));
        auto name = "post " + std::to_string(item.number);
        auto shape = item.number > 0 ? Pictures::Kept(name) : logo.unsafePtr();
        if (!shape) shape = Pictures::Keep(name, Draw::PostShape(item.number));
        auto picture = BSML::Lite::CreateImage(header, shape, {-27.5f, 0}, {5.5f, 5.5f});
        picture->preserveAspect = true;
        picture->raycastTarget = false;
        Skew(picture);
        if (!item.picture.empty()) ShowPicture(picture, "picture " + item.picture, GetPostPicture, item.picture);
        auto called = Text(header, 3.6f, {-4, 0}, {40, bar}, false);
        called->alignment = TMPro::TextAlignmentOptions::Left;
        called->text = Format::Plain(item.title, 80);
        // Long titles get smaller before letters are left out
        called->enableAutoSizing = true;
        called->fontSizeMin = 2.6f;
        auto when = Text(header, 2.6f, {23, 0}, {14, bar}, false);
        when->alignment = TMPro::TextAlignmentOptions::Right;
        when->color = Grey;
        when->text = Format::Ago(item.at);
    }

    static void Fill() {
        if (!panel) return;
        // Hidden texts don't know how high they are, and each post would only get room for one line
        stale = !panel->gameObject->activeInHierarchy;
        if (stale) return;
        for (auto list : {events, posts}) for (int i = list->childCount - 1; i >= 0; i--) {
            auto old = list->GetChild(i);
            // It is only gone at the end of the frame, and would take up room until then
            old->gameObject->active = false;
            Object::Destroy(old->gameObject);
        }
        bool anyEvent = false, anyPost = false;
        for (auto const& item : news) {
            (item.IsEvent() ? anyEvent : anyPost) = true;
            item.IsEvent() ? AddEvent(item) : AddPost(item);
        }
        std::string missing = loading ? "Loading…" : !failure.empty() ? "<color=#FF8888>" + Format::Plain(failure, 120) : "";
        eventsNotice->text = anyEvent ? "" : !missing.empty() ? missing : "There are no events";
        postsNotice->text = anyPost ? "" : !missing.empty() ? missing : "There is no news";
    }

    static void Load() {
        if (loading || (loaded && std::time(nullptr) - loaded < FreshSeconds)) return;
        loading = true;
        // The news are there for everyone, also before a headset is linked
        auto server = App::CurrentServer();
        if (server.address.empty()) server.address = DefaultAddress;
        App::Async<Answer<std::vector<NewsItem>>>([server] { return GetNews(server); }, [](Answer<std::vector<NewsItem>>& answer) {
            loading = false;
            failure = answer.error;
            // Without an answer the news from before stay
            if (answer.value) {
                news = std::move(*answer.value);
                loaded = std::time(nullptr);
            }
            Fill();
        });
    }

    /// A box with rows to scroll through, and the words that stand there without any
    static std::pair<Transform*, TMPro::TextMeshProUGUI*> List(RectTransform* parent, Vector2 at, Vector2 size, float spacing) {
        auto room = Box(parent, "Room", at, size);
        Back(room);
        auto notice = Text(room, 4, {0, 0}, {size.x - 10, 16}, true);
        auto list = BSML::Lite::CreateScrollView(room)->transform;
        auto scroll = list->GetComponentInParent(csTypeOf(HMUI::ScrollView*), true).cast<HMUI::ScrollView>();
        scroll->_pageStepNormalizedSize = 0.5f;
        auto outer = scroll->GetComponent<RectTransform*>();
        outer->offsetMin = {0, 1};
        outer->offsetMax = {0, -1};
        // The bar beside the rows, inside of the box
        auto bar = scroll->transform->GetChild(0).cast<RectTransform>();
        bar->anchorMin = {1, 0};
        bar->anchorMax = {1, 1};
        bar->pivot = {1, 0.5f};
        bar->sizeDelta = {4, 0};
        bar->anchoredPosition = {0, 0};
        bar->GetChild(0)->GetChild(0).cast<RectTransform>()->anchoredPosition = {-2, -4};
        bar->GetChild(1)->GetChild(0).cast<RectTransform>()->anchoredPosition = {-2, 4};
        auto view = scroll->_viewport;
        view->offsetMin = {0, 0};
        view->offsetMax = {-4, 0};
        // A list only scrolls while something in it is pointed at. Texts, pictures and the room between rows don't count, so this
        // lies behind all of them.
        auto sheet = Box(scroll->transform, "Hover", {0, 0}, {0, 0});
        sheet->anchorMin = {0, 0};
        sheet->anchorMax = {1, 1};
        sheet->gameObject->AddComponent<HMUI::Touchable*>();
        sheet->SetAsFirstSibling();
        list->GetComponent<UI::VerticalLayoutGroup*>()->spacing = spacing;
        return {list, notice};
    }

    static void ShowUpdate() {
        if (postsHeader && !Updates::Ready().empty()) postsHeader->text = "Restart the game for " + Updates::Ready();
    }

    static void Build(Transform* parent) {
        panel = Box(parent, "HighSaberNews", {0, 0}, {Width, Height});
        // Until its place is known
        panel->gameObject->active = false;
        // BeatLeader's boxes: 1 of room around, a skewed header, then the rows
        auto upper = Box(panel, "Events", {0, (Height - EventsHeight) / 2}, {Width, EventsHeight});
        look = Back(upper);
        auto lower = Box(panel, "Posts", {0, (PostsHeight - Height) / 2}, {Width, PostsHeight});
        // Without this, a click between the rows would go to what is behind
        look->raycastTarget = true;
        Back(lower)->raycastTarget = true;
        auto header = [](RectTransform* box, float height, char const* says) {
            auto bar = Box(box, "Header", {0, height / 2 - 3.5f}, {Width - 2, 5});
            Skew(Back(bar, {0, 0, 0, 0.5f}));
            auto text = Text(bar, 4, {0, 0}, {Width - 4, 5}, false);
            text->text = says;
            return text;
        };
        header(upper, EventsHeight, "HighSaber Events");
        postsHeader = header(lower, PostsHeight, "HighSaber News");
        ShowUpdate();
        auto [eventRows, noEvents] = List(upper, {0, -3}, {Width - 2, EventsHeight - 8}, 1);
        auto [postRows, noPosts] = List(lower, {0, -3}, {Width - 2, PostsHeight - 8}, 3);
        events = eventRows;
        posts = postRows;
        eventsNotice = noEvents;
        postsNotice = noPosts;

        logo = PNG_SPRITE(logo);
        BuildPopup();
        Reach::Add(panel);
        Reach::Add(popup->transform);
        stale = true;
    }

    // ---- its place ----

    /// What can be seen under `root`, on the flat screen of `space`
    static std::optional<News::Area> Covered(Transform* root, Transform* space, std::vector<News::Area>* each = nullptr) {
        std::optional<News::Area> all;
        for (auto graphic : root->GetComponentsInChildren<UI::Graphic*>()) {
            if (!graphic->enabled || graphic->color.a < 0.02f || graphic->transform.unsafePtr() == root || graphic->transform->IsChildOf(panel) || il2cpp_utils::try_cast<HMUI::Touchable>(graphic)) continue;
            auto shape = graphic->rectTransform;
            auto rect = shape->rect;
            auto a = space->InverseTransformPoint(shape->TransformPoint({rect.xMin, rect.yMin, 0}));
            auto b = space->InverseTransformPoint(shape->TransformPoint({rect.xMax, rect.yMax, 0}));
            News::Area area{std::min(a.x, b.x), std::max(a.x, b.x), std::min(a.y, b.y), std::max(a.y, b.y)};
            // Nothing, or a sheet that covers the whole screen
            if (area.right - area.left < 0.1f || area.top - area.bottom < 0.1f || area.right - area.left > 240) continue;
            if (each) each->push_back(area);
            if (!all) all = area;
            else all = News::Area{std::min(all->left, area.left), std::max(all->right, area.right), std::min(all->bottom, area.bottom), std::max(all->top, area.top)};
        }
        return all;
    }

    static float Radius(Component* on) {
        auto settings = on->GetComponentInParent<HMUI::CurvedCanvasSettings*>();
        return settings ? settings->radius : 0;
    }

    /// The windows other mods hang up in the room, as if they were on the screen of `space`, seen from the middle of its curve
    static std::vector<News::Area> Windows(Transform* space, float radius) {
        std::vector<News::Area> areas;
        auto system = Object::FindObjectOfType<HMUI::ScreenSystem*>();
        if (!system || radius < 1) return areas;
        for (auto window : Object::FindObjectsOfType<HMUI::Screen*>()) {
            bool own = false;
            for (auto screen : {system->mainScreen, system->leftScreen, system->rightScreen, system->topScreen, system->bottomScreen}) own |= screen.unsafePtr() == window;
            if (own) continue;
            auto at = window->transform;
            auto covered = Covered(at, at);
            if (!covered) continue;
            float curve = Radius(window);
            News::Area area{1e9f, -1e9f, 1e9f, -1e9f};
            for (int i = 0; i <= 8; i++) for (float y : {covered->bottom, covered->top}) {
                float x = covered->left + (covered->right - covered->left) * i / 8;
                Vector3 point = curve < 1 ? Vector3{x, y, 0} : Vector3{std::sin(x / curve) * curve, y, std::cos(x / curve) * curve - curve};
                point = space->InverseTransformPoint(at->TransformPoint(point));
                float forward = point.z + radius, away = std::max(1.f, std::hypot(point.x, forward));
                float across = std::atan2(point.x, forward) * radius, up = point.y * radius / away;
                area = {std::min(area.left, across), std::max(area.right, across), std::min(area.bottom, up), std::max(area.top, up)};
            }
            // Half around the player: it reaches over the back, where left and right meet
            if (area.right - area.left < radius * 3) areas.push_back(area);
        }
        return areas;
    }

    static void Settle() {
        auto parent = panel->parent;
        std::vector<News::Area> beside;
        Covered(parent, parent, &beside);
        float left = News::LeftEdge(beside, Windows(parent, Radius(parent)), Width, Height / 2, Gap);
        auto at = panel->anchoredPosition;
        if (std::abs(at.x - (left + Width / 2)) > 0.5f) panel->anchoredPosition = {left + Width / 2, 0};
        panel->gameObject->active = true;
        // In front of the invisible sheets other mods may have laid over this screen since
        panel->SetAsLastSibling();
        if (stale) Fill();
    }

    /// The game only turns off what stood on a screen once it has faded out, and not at all when something else comes there
    /// before that. Solo does so with a song selected, which left the panel in front of the leaderboard.
    static void Leave() {
        visit++;
        if (panel) panel->gameObject->active = false;
    }

    /// BeatLeader builds its panels later and swaps them during its events, so this looks again as long as the menu is open
    static void Follow(int mine, int step) {
        BSML::MainThreadScheduler::ScheduleAfterTime(step == 0 ? 0.05f : step < 4 ? 0.5f : 2, [=] {
            if (mine != visit || !flow || !flow->_mainMenuViewController || !flow->_mainMenuViewController->isInViewControllerHierarchy) return;
            if (auto beside = flow->_rightScreenViewController; beside && beside->isActivated && beside->gameObject->activeInHierarchy) {
                if (!panel || panel->parent != beside->transform) {
                    if (panel) Object::Destroy(panel->gameObject);
                    Build(beside->transform);
                }
                // An open popup would be left behind
                if (!popup || !popup->gameObject->activeInHierarchy) Settle();
            }
            Follow(mine, step + 1);
        });
    }

    // ---- the menu ----

    static HMUI::ViewController* Host() {
        if (!host) {
            host = BSML::Helpers::CreateViewController();
            host->name = "HighSaberNewsHost";
        }
        return host;
    }

    MAKE_HOOK_MATCH(MenuChanges, &MainFlowCoordinator::TopViewControllerWillChange, void, MainFlowCoordinator* self, HMUI::ViewController* from, HMUI::ViewController* to, HMUI::ViewController::AnimationType animation) {
        MenuChanges(self, from, to, animation);
        bool menu = to == self->_mainMenuViewController.unsafePtr();
        if (!menu) Leave();
        auto beside = self->_rightScreenViewController;
        if (menu && !beside) self->SetRightScreenViewController(Host(), animation);
        else if (!menu && host && beside == host) self->SetRightScreenViewController(nullptr, animation);
    }

    MAKE_HOOK_MATCH(MenuStarts, &MainFlowCoordinator::DidActivate, void, MainFlowCoordinator* self, bool first, bool added, bool enabling) {
        // The last hook acts last, after BeatLeader has put its own news there. Its hooks are in place by now.
        static bool hooked;
        if (!std::exchange(hooked, true)) INSTALL_HOOK(logger, MenuChanges);
        MenuStarts(self, first, added, enabling);
        flow = self;
        // If BeatLeader's turn comes after this, it takes the place, and the panel goes beside it
        if (added && !self->_providedRightScreenViewController) self->_providedRightScreenViewController = Host();
    }

    MAKE_HOOK_MATCH(MenuLeaves, &MainFlowCoordinator::DidDeactivate, void, MainFlowCoordinator* self, bool removed, bool disabling) {
        MenuLeaves(self, removed, disabling);
        Leave();
    }

    MAKE_HOOK_MATCH(MenuShows, &MainMenuViewController::DidActivate, void, MainMenuViewController* self, bool first, bool added, bool enabling) {
        MenuShows(self, first, added, enabling);
        Updates::Works();
        if (popup) popup->Hide();
        Load();
        // "In 3 days" changes with time
        Fill();
        Follow(++visit, 0);
    }

    void Install() {
        INSTALL_HOOK(logger, MenuStarts);
        INSTALL_HOOK(logger, MenuShows);
        INSTALL_HOOK(logger, MenuLeaves);
        App::OnChange(ShowUpdate);
        Restart::OnRestart([] {
            visit++;
            host = nullptr;
            flow = nullptr;
            panel = nullptr;
            events = posts = nullptr;
            look = nullptr;
            postsHeader = eventsNotice = postsNotice = title = when = about = status = nullptr;
            logo = nullptr;
            popup = nullptr;
            download = close = nullptr;
        });
    }
}
