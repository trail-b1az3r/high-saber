#include "ui/levelinfo.hpp"

#include "GlobalNamespace/StandardLevelDetailView.hpp"
#include "HMUI/CurvedTextMeshPro.hpp"
#include "TMPro/TextAlignmentOptions.hpp"
#include "UnityEngine/Object.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/UI/Button.hpp"
#include "UnityEngine/UI/LayoutElement.hpp"
#include "UnityEngine/UI/MaskableGraphic.hpp"
#include "app.hpp"
#include "bsml/shared/BSML-Lite.hpp"
#include "bsml/shared/BSML/MainThreadScheduler.hpp"
#include "main.hpp"
#include "restart.hpp"
#include "metacore/shared/events.hpp"
#include "metacore/shared/songs.hpp"
#include "ui/format.hpp"
#include "ui/modifiers.hpp"
#include "ui/reach.hpp"
#include "ui/signs.hpp"

/// Under the play button in song select: the map's stars and your best run, and whether scores are sent
namespace HighSaber::LevelInfo {
    static UnityW<HMUI::CurvedTextMeshPro> line;
    /// Beside the button, when the map is in an event
    static UnityW<HMUI::CurvedTextMeshPro> event;
    static SignRow signs;
    static UnityW<UnityEngine::UI::Button> sends;
    static int asked;

    static void ShowSends() {
        if (sends) BSML::Lite::SetButtonText(sends, App::Sends() ? "Send scores: <color=#5FD38A>on</color>" : "Send scores: <color=#FF8B7A>off</color>");
    }

    /// The game cuts off everything a little below its buttons, and this stands there
    static void Uncut(UnityEngine::Component* thing) {
        if (!thing) return;
        for (auto graphic : thing->GetComponentsInChildren<UnityEngine::UI::MaskableGraphic*>(true)) {
            graphic->maskable = false;
            // The mask has it on its list since it was made, and only this takes it off
            graphic->RecalculateClipping();
        }
    }

    static void Say(std::string const& text, Stars const& of = {}) {
        line->text = text;
        signs.Show(line.unsafePtr(), of, 4.4f);
        // Letters the font doesn't have are parts of their own, which only come when the text is made
        line->ForceMeshUpdate(false, false);
        Uncut(line.unsafePtr());
    }

    /// The button moves over for the name of the event
    static void ShowEvent(std::string const& name) {
        if (!event || !sends) return;
        event->text = name.empty() ? "" : "<color=#8CFFFF><b>Event map</b></color>\n<size=85%>" + Format::Plain(name, 28) + "</size>";
        auto place = sends->GetComponent<UnityEngine::RectTransform*>();
        place->anchoredPosition = {name.empty() ? 0.0f : -20.0f, place->anchoredPosition.y};
    }

    static bool Build() {
        if (line) return true;
        auto view = UnityEngine::Object::FindObjectOfType<GlobalNamespace::StandardLevelDetailView*>(true);
        if (!view) return false;
        auto buttons = view->actionButton->transform->parent->GetComponent<UnityEngine::RectTransform*>();
        line = BSML::Lite::CreateText(buttons->parent, "", TMPro::FontStyles::Italic, 3.6f);
        line->alignment = TMPro::TextAlignmentOptions::Center;
        line->raycastTarget = false;
        signs.panel.Place(view->transform, true);
        // Only follows the buttons, so no layout may move it
        line->gameObject->AddComponent<UnityEngine::UI::LayoutElement*>()->ignoreLayout = true;
        auto rect = line->rectTransform;
        rect->anchorMin = buttons->anchorMin;
        rect->anchorMax = buttons->anchorMax;
        rect->pivot = {0.5f, 0.5f};
        rect->sizeDelta = {80, 5};
        rect->anchoredPosition = {0, buttons->anchoredPosition.y - 8};
        sends = BSML::Lite::CreateUIButton(buttons->parent, "", [] { App::SetSends(!App::Sends()); });
        sends->name = "HighSaberSends";
        sends->gameObject->AddComponent<UnityEngine::UI::LayoutElement*>()->ignoreLayout = true;
        auto place = sends->GetComponent<UnityEngine::RectTransform*>();
        place->anchorMin = buttons->anchorMin;
        place->anchorMax = buttons->anchorMax;
        place->pivot = {0.5f, 0.5f};
        place->sizeDelta = {38, 6.5f};
        place->anchoredPosition = {0, buttons->anchoredPosition.y - 14};
        BSML::Lite::AddHoverHint(sends, "Whether HighSaber gets your scores and replays. Runs you play while this is off are never sent");
        event = BSML::Lite::CreateText(buttons->parent, "", TMPro::FontStyles::Italic, 2.8f);
        event->alignment = TMPro::TextAlignmentOptions::Center;
        event->raycastTarget = false;
        event->gameObject->AddComponent<UnityEngine::UI::LayoutElement*>()->ignoreLayout = true;
        auto beside = event->rectTransform;
        beside->anchorMin = buttons->anchorMin;
        beside->anchorMax = buttons->anchorMax;
        beside->pivot = {0.5f, 0.5f};
        beside->sizeDelta = {38, 7};
        beside->anchoredPosition = {20, buttons->anchoredPosition.y - 14};
        ShowSends();
        Uncut(sends.unsafePtr());
        Uncut(event.unsafePtr());
        Reach::Add(line->transform);
        Reach::Add(sends->transform);
        return true;
    }

    /// The map on show, to give its stars again when a modifier is switched
    struct Shown { Server server; std::string hash, mode, difficulty; Board board; };
    static std::optional<Shown> shown;

    static void Show(Stars const& stars) {
        auto const& board = shown->board;
        auto text = board.state == "ranked" ? Format::StarRating(stars) : "<color=#B0A8D6>Not ranked</color>";
        if (board.mine) text += fmt::format("   <color=#B0A8D6>Best</color> {} {}", Format::Accuracy(board.mine->accuracy), board.mine->pp > 0 ? Format::Pp(board.mine->pp) : "");
        Say(text, stars);
    }

    static void ShowModified() {
        if (!line || !shown || shown->board.state != "ranked") return;
        int ask = ++asked;
        App::Async<Stars>([of = *shown, modifiers = Modifiers::Chosen()] { return StarsWith(of.server, of.hash, of.mode, of.difficulty, modifiers, of.board.stars); }, [=](Stars& stars) {
            if (ask == asked && line && shown) Show(stars);
        });
    }

    static void Refresh(int tries = 0) {
        int ask = ++asked;
        shown.reset();
        if (!Build()) return;
        if (tries == 0) {
            Say("");
            ShowEvent("");
        }
        auto key = MetaCore::Songs::GetSelectedKey(false);
        auto server = App::CurrentServer();
        if (!key.IsValid() || MapHash(key).empty() || !server.Linked()) return;
        // Waits until the player stays on a map
        BSML::MainThreadScheduler::ScheduleAfterTime(tries == 0 ? 0.3f : 3, [=, hash = MapHash(key), mode = ModeName(key), difficulty = DifficultyName(key.difficulty)] {
            if (ask != asked) return;
            auto modifiers = Modifiers::Chosen();
            App::Async<Answer<Board>>([=] { return GetBoard(server, hash, mode, difficulty, 1, 1, {}, modifiers); }, [=](Answer<Board>& answer) {
                if (ask != asked || !line || !answer.value) return;
                auto const& board = *answer.value;
                ShowEvent(board.event);
                if (board.state == "pending") {
                    Say("<color=#B0A8D6>Rating this map…</color>");
                    if (tries < 10) Refresh(tries + 1);
                    return;
                }
                shown = Shown{server, hash, mode, difficulty, board};
                Show(board.played);
                // Switched while this was on its way
                if (Modifiers::Chosen() != modifiers) ShowModified();
            });
        });
    }

    void Install() {
        using namespace MetaCore::Events;
        AddCallback(MapSelected, [] { Refresh(); });
        AddCallback(MapDeselected, [] {
            asked++;
            shown.reset();
            if (!line) return;
            Say("");
            ShowEvent("");
        });
        Modifiers::OnChange(ShowModified);
        Restart::OnRestart([] { asked++; shown.reset(); line = event = nullptr; sends = nullptr; signs.Forget(); });
        App::OnChange(ShowSends);
        App::OnChange([] { if (App::PostState().kind == Uploads::State::Sent && line) Refresh(); });
    }
}
