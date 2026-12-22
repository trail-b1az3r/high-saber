#include "ui/details.hpp"

#include <filesystem>
#include <fstream>

#include "TMPro/TextAlignmentOptions.hpp"
#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/TextAnchor.hpp"
#include "UnityEngine/UI/Button.hpp"
#include "UnityEngine/UI/HorizontalLayoutGroup.hpp"
#include "UnityEngine/UI/LayoutElement.hpp"
#include "UnityEngine/UI/VerticalLayoutGroup.hpp"
#include "app.hpp"
#include "bsml/shared/BSML-Lite.hpp"
#include "main.hpp"
#include "metacore/shared/ui.hpp"
#include "ui/format.hpp"

using namespace UnityEngine;

namespace HighSaber::Details {
    static UnityW<BSML::ModalView> details, coach;
    static UnityW<TMPro::TextMeshProUGUI> title, when, result, points, counts, hint, coachTitle, coachText;
    static UnityW<UI::Button> replayButton, coachButton, backButton, nextButton, coachReplayButton;
    static Score current;
    static Coaching coaching;
    static size_t page;
    /// Tells answers for a window closed meanwhile apart
    static int asked;

    static TMPro::TextMeshProUGUI* Text(UI::VerticalLayoutGroup* parent, float size, float width, float height) {
        auto text = BSML::Lite::CreateText(parent, "", TMPro::FontStyles::Normal, size);
        text->alignment = TMPro::TextAlignmentOptions::Center;
        text->richText = true;
        MetaCore::UI::SetLayoutSize(text, width, height);
        return text;
    }

    static UI::VerticalLayoutGroup* Column(BSML::ModalView* modal, float spacing) {
        auto column = BSML::Lite::CreateVerticalLayoutGroup(modal);
        column->spacing = spacing;
        column->childAlignment = TextAnchor::MiddleCenter;
        column->childForceExpandHeight = false;
        return column;
    }

    static UI::HorizontalLayoutGroup* Row(UI::VerticalLayoutGroup* parent) {
        auto row = BSML::Lite::CreateHorizontalLayoutGroup(parent);
        row->spacing = 3;
        row->childAlignment = TextAnchor::MiddleCenter;
        row->childForceExpandWidth = false;
        MetaCore::UI::SetLayoutSize(row, -1, 9);
        return row;
    }

    static size_t Pages() { return coaching.findings.size() + (coaching.advice.empty() ? 0 : 1); }

    static void ShowPage() {
        size_t pages = Pages();
        bool advice = page == 0 && !coaching.advice.empty();
        if (pages == 0) coachText->text = "Nothing stands out in this run. Play it again and push for accuracy.";
        else if (advice) coachText->text = Format::Plain(coaching.advice, 900);
        else {
            auto const& f = coaching.findings[page - (coaching.advice.empty() ? 0 : 1)];
            coachText->text = fmt::format("<size=125%><b>{}</b></size>{}\n{}\n\n<color=#C9B8FF>{}</color>", Format::Plain(f.title, 120),
                f.time ? fmt::format("   <color=#B0A8D6>at {}</color>", Format::Clock(*f.time)) : "", Format::Plain(f.detail, 400), Format::Plain(f.advice, 400));
        }
        coachTitle->text = pages > 1 ? fmt::format("Coach   <size=75%><color=#B0A8D6>{} of {}</color></size>", page + 1, pages) : "Coach";
        backButton->interactable = page > 0;
        nextButton->interactable = page + 1 < pages;
        coachReplayButton->interactable = true;
    }

    static void WatchReplay(TMPro::TextMeshProUGUI* status) {
        int ask = ++asked;
        status->text = "Fetching the replay…";
        replayButton->interactable = false;
        coachReplayButton->interactable = false;
        App::Async<Answer<std::string>>([server = App::CurrentServer(), id = current.id] {
            auto answer = GetReplay(server, id);
            if (!answer.value) return answer;
            std::error_code error;
            auto folder = App::Folder() + "/replays";
            std::filesystem::create_directories(folder, error);
            auto path = folder + "/" + std::to_string(id) + ".bsor";
            std::ofstream file(path, std::ios::binary);
            file.write(answer.value->data(), static_cast<std::streamsize>(answer.value->size()));
            file.close();
            if (file) answer.value = path;
            else answer = {{}, "The replay could not be stored on the headset."};
            return answer;
        }, [ask, status = UnityW(status)](Answer<std::string>& answer) mutable {
            if (ask != asked || !status) return;
            replayButton->interactable = true;
            coachReplayButton->interactable = true;
            if (!answer.value) status->text = Format::Plain(answer.error, 200);
            else {
                Hide();
                if (!App::OpenReplay(*answer.value)) logger.error("The Replay mod could not open {}", *answer.value);
            }
        });
    }

    static void AskCoach() {
        int ask = ++asked;
        details->Hide();
        coach->Show();
        coaching = {};
        page = 0;
        coachTitle->text = "Coach";
        coachText->text = "Looking at your run…\n<size=80%><color=#B0A8D6>The first time can take a minute or two.</color></size>";
        for (auto button : {backButton, nextButton, coachReplayButton}) button->interactable = false;
        App::Async<Answer<Coaching>>([server = App::CurrentServer(), id = current.id] { return GetCoaching(server, id); }, [ask](Answer<Coaching>& answer) {
            if (ask != asked || !coach) return;
            if (!answer.value) {
                coachText->text = Format::Plain(answer.error, 200);
                return;
            }
            coaching = std::move(*answer.value);
            ShowPage();
        });
    }

    static void Build(Transform* parent) {
        details = BSML::Lite::CreateModal(parent, {76, 62}, nullptr);
        auto column = Column(details, 0.5f);
        title = Text(column, 5, 70, 7);
        when = Text(column, 3, 70, 4);
        result = Text(column, 4.6f, 70, 8);
        points = Text(column, 3.2f, 70, 9);
        counts = Text(column, 3.2f, 70, 11);
        auto buttons = Row(column);
        replayButton = BSML::Lite::CreateUIButton(buttons, "Watch replay", [] { WatchReplay(hint); });
        coachButton = BSML::Lite::CreateUIButton(buttons, "Coach", "PlayButton", AskCoach);
        hint = Text(column, 2.8f, 70, 7);

        coach = BSML::Lite::CreateModal(parent, {96, 68}, [] { asked++; });
        auto page = Column(coach, 1);
        coachTitle = Text(page, 5, 88, 7);
        coachText = Text(page, 3.6f, 86, 44);
        coachText->enableWordWrapping = true;
        coachText->enableAutoSizing = true;
        coachText->fontSizeMin = 2.4f;
        coachText->fontSizeMax = 3.6f;
        auto turn = Row(page);
        backButton = BSML::Lite::CreateUIButton(turn, "Back", [] { Details::page--; ShowPage(); });
        coachReplayButton = BSML::Lite::CreateUIButton(turn, "Watch replay", [] { WatchReplay(coachTitle); });
        nextButton = BSML::Lite::CreateUIButton(turn, "Next", [] { Details::page++; ShowPage(); });
    }

    void Show(Transform* parent, Score const& score, bool mine) {
        if (!details || !coach) Build(parent);
        asked++;
        current = score;
        title->text = fmt::format("<color=#B0A8D6>#{}</color>  {}", score.rank, Format::Plain(score.player, 30));
        when->text = fmt::format("{}{}", Format::Ago(score.setAt), score.headset.empty() ? "" : "   <color=#B0A8D6>on</color>   " + Format::Plain(score.headset, 30));
        result->text = fmt::format("{}      {}      {}", Format::Number(score.baseScore), Format::Accuracy(score.accuracy), Format::Pp(score.pp));
        // The website's colours. The second line only when the server knows these two
        points->text = score.pp <= 0 ? "" : fmt::format("<color=#8CFFFF>Pass {:.1f}pp</color>    <color=#FF4DFF>Acc {:.1f}pp</color>    <color=#FF5C8A>Tech {:.1f}pp</color>", score.passPp, score.accPp, score.techPp)
            + (score.staminaPp > 0 || score.lengthPp > 0 ? fmt::format("\n<color=#FFB454>Stamina {:.1f}pp</color>    <color=#6FE39A>Song length {:.1f}pp</color>", score.staminaPp, score.lengthPp) : "");
        auto count = [](int value, char const* name) { return value ? fmt::format("<color=#B0A8D6>{}</color> <color=#FF8B7A>{}</color>    ", name, value) : std::string(); };
        auto mistakes = score.fullCombo ? "<color=#5FD38A>Full combo</color>" : count(score.misses, "Misses") + count(score.badCuts, "Bad cuts") + count(score.bombs, "Bombs") + count(score.walls, "Walls");
        counts->text = fmt::format("{}\n<color=#B0A8D6>Best combo</color> {}    <color=#B0A8D6>Pauses</color> {}{}", mistakes, score.maxCombo, score.pauses,
            score.modifiers.empty() ? "" : "    <color=#B0A8D6>Modifiers</color> " + Format::Plain(score.modifiers));
        bool replays = App::HasReplay(), coachable = mine && App::CanCoach();
        replayButton->interactable = replays;
        coachReplayButton->interactable = replays;
        coachButton->gameObject->active = mine;
        coachButton->interactable = coachable;
        hint->text = !replays ? "<color=#B0A8D6>Install the Replay mod to watch replays.</color>"
            : mine && !coachable ? "<color=#B0A8D6>Install Camera Utils to use the coach.</color>" : "";
        details->Show();
    }

    void Hide() {
        asked++;
        if (details) details->Hide();
        if (coach) coach->Hide();
    }

    void Reset() {
        asked++;
        details = nullptr;
        coach = nullptr;
    }
}
