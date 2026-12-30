#include "ui/details.hpp"

#include <algorithm>
#include <filesystem>
#include <fstream>

#include "TMPro/TextAlignmentOptions.hpp"
#include "HMUI/EventSystemListener.hpp"
#include "HMUI/ImageView.hpp"
#include "System/Action_1.hpp"
#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/TextAnchor.hpp"
#include "UnityEngine/UI/Button.hpp"
#include "UnityEngine/UI/HorizontalLayoutGroup.hpp"
#include "UnityEngine/UI/LayoutElement.hpp"
#include "UnityEngine/UI/VerticalLayoutGroup.hpp"
#include "app.hpp"
#include "bsml/shared/BSML-Lite.hpp"
#include "bsml/shared/BSML/MainThreadScheduler.hpp"
#include "bsml/shared/Helpers/utilities.hpp"
#include "core/draw.hpp"
#include "custom-types/shared/delegate.hpp"
#include "main.hpp"
#include "metacore/shared/ui.hpp"
#include "ui/format.hpp"
#include "ui/pictures.hpp"
#include "ui/reach.hpp"
#include "ui/windows.hpp"

using namespace UnityEngine;

namespace HighSaber::Details {
    static UnityW<BSML::ModalView> details, coach;
    static UnityW<TMPro::TextMeshProUGUI> title, standing, when, level, result, accuracy, worth, points, chartNote, hands, counts, hint, coachTitle, coachText;
    static std::array<UnityW<TMPro::TextMeshProUGUI>, 5> skills;
    static std::array<UnityW<TMPro::TextMeshProUGUI>, 3> heights, times;
    static UnityW<HMUI::ImageView> star, chart, chartLine;
    static Pictures::Place portrait;
    static UnityW<UI::Button> replayButton, coachButton, backButton, nextButton, coachReplayButton, statsButton, friendButton;
    /// The second page of a run: a table with both hands, the average cut for each place, and what is left
    static constexpr size_t Lines = 8;
    static std::array<UnityW<TMPro::TextMeshProUGUI>, (Lines + 1) * 3> table;
    static std::array<UnityW<HMUI::ImageView>, 12> cells;
    static std::array<UnityW<TMPro::TextMeshProUGUI>, 12> cellTexts;
    static UnityW<TMPro::TextMeshProUGUI> gridNote, figures;
    static bool inStats, isFriend;
    static Score current;
    /// What this run would have got without mistakes, 0 until it is known
    static double fcAccuracy, fcPp;
    /// The run in the chart
    static PlayedRun charted;
    static Coaching coaching;
    static size_t page;
    /// Tells answers for a window closed meanwhile apart
    static int asked, opened;
    /// The replay mod is there, and so is the replay
    static bool watchable;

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
        coachTitle->text = pages > 1 ? fmt::format("Ayva   <size=75%><color=#B0A8D6>{} of {}</color></size>", page + 1, pages) : "Ayva";
        backButton->interactable = page > 0;
        nextButton->interactable = page + 1 < pages;
        coachReplayButton->interactable = watchable;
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
            replayButton->interactable = watchable;
            coachReplayButton->interactable = watchable;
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
        Windows::Open(coach);
        coaching = {};
        page = 0;
        coachTitle->text = "Ayva";
        coachText->text = "Ayva is looking at your run…\n<size=80%><color=#B0A8D6>The first time can take a minute or two.</color></size>";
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

    static constexpr char const* Dim = "<color=#B9A6CC>";

    static TMPro::TextMeshProUGUI* Label(float size, Vector2 at, Vector2 room, TMPro::TextAlignmentOptions side = TMPro::TextAlignmentOptions::Center) {
        auto text = BSML::Lite::CreateText(details->transform, "", TMPro::FontStyles::Normal, size, at, room);
        text->alignment = side;
        text->richText = true;
        text->raycastTarget = false;
        text->enableWordWrapping = false;
        return text;
    }

    /// Left: who it is and their pentagram. Right: this run.
    static constexpr float Who = -40, This = 27, Wide = 76, ChartY = 5.5f, ChartHigh = 19;

    static void BuildPlayer() {
        using Side = TMPro::TextAlignmentOptions;
        portrait = Pictures::Make(details->transform, {Who - 20, 32}, 11);
        title = Label(4.6f, {Who + 7, 35}, {40, 6}, Side::Left);
        title->enableAutoSizing = true;
        title->fontSizeMin = 2.4f;
        title->fontSizeMax = 4.6f;
        standing = Label(3.2f, {Who + 7, 29.5f}, {40, 5}, Side::Left);
        // The same places as on the website, where the drawing is 420 × 376
        constexpr float scale = 54.0f / Draw::StarWidth, middleY = -5;
        star = BSML::Lite::CreateImage(details->transform, nullptr, {Who, middleY}, {54, Draw::StarHeight * scale});
        star->raycastTarget = false;
        float const side = 27 - 9, top = middleY + (188 - 92) * scale, bottom = middleY + (188 - 325) * scale;
        std::array<Vector2, 5> const at{{{Who, middleY + 188 * scale + 0.5f}, {Who + side, top}, {Who + side, bottom}, {Who - side, bottom}, {Who - side, top}}};
        for (size_t i = 0; i < skills.size(); i++) {
            skills[i] = Label(2.5f, at[i], i == 0 ? Vector2{54, 4} : Vector2{18, 10}, i == 0 ? Side::Center : i < 3 ? Side::Right : Side::Left);
            skills[i]->lineSpacing = -20;
        }
        level = Label(3, {Who - 14, -33}, {27, 5});
        level->enableAutoSizing = true;
        level->fontSizeMin = 2;
        level->fontSizeMax = 3;
    }

    static bool Clean() { return current.fullCombo || current.failed; }

    static void ShowAccuracy(bool clean) {
        if (accuracy) accuracy->text = clean && fcAccuracy > 0 && !Clean() ? std::string("<size=60%>") + Dim + "FC</color></size> " + Format::Accuracy(fcAccuracy) : Format::Accuracy(current.accuracy);
    }

    static void ShowWorth(bool clean) {
        if (worth) worth->text = clean && fcPp > 0 && !Clean() ? std::string("<size=60%>") + Dim + "FC</color></size> " + Format::Pp(fcPp) : Format::Pp(current.pp);
    }

    /// Shows something else while it is pointed at
    static void Swaps(TMPro::TextMeshProUGUI* text, std::function<void()> on, std::function<void()> off) {
        using Data = EventSystems::PointerEventData*;
        text->raycastTarget = true;
        auto pointer = text->gameObject->AddComponent<HMUI::EventSystemListener*>();
        pointer->add_pointerDidEnterEvent(custom_types::MakeDelegate<System::Action_1<Data>*>(std::function<void(Data)>([on](Data) { on(); })));
        pointer->add_pointerDidExitEvent(custom_types::MakeDelegate<System::Action_1<Data>*>(std::function<void(Data)>([off](Data) { off(); })));
    }

    static void BuildStats();
    static void ShowPageOf(bool stats);
    static void AskFriend();

    static void BuildRun() {
        using Side = TMPro::TextAlignmentOptions;
        result = Label(4.6f, {This - 23, 35}, {24, 6});
        accuracy = Label(4.6f, {This, 35}, {20, 6});
        worth = Label(4.6f, {This + 23, 35}, {24, 6});
        Swaps(accuracy, [] { ShowAccuracy(true); }, [] { ShowAccuracy(false); });
        Swaps(worth, [] { ShowWorth(true); }, [] { ShowWorth(false); });
        when = Label(2.8f, {This, 30}, {Wide, 4});
        points = Label(3, {This, 24}, {Wide, 8});
        chartNote = Label(2.6f, {This + 4, 17.5f}, {Wide - 8, 4}, Side::Left);
        chart = BSML::Lite::CreateImage(details->transform, nullptr, {This + 4, ChartY}, {Wide - 8, ChartHigh});
        chart->raycastTarget = false;
        // Or it would be narrower than its place, and the pointer beside the time it shows
        chart->preserveAspect = false;
        chartLine = BSML::Lite::CreateImage(chart->transform, BSML::Utilities::ImageResources::GetWhitePixel(), {0, 0}, {0.3f, ChartHigh});
        chartLine->raycastTarget = false;
        chartLine->color = {1, 1, 1, 0.6f};
        chartLine->gameObject->active = false;
        for (int i = 0; i < 3; i++) {
            heights[i] = Label(2.3f, {This - Wide / 2 + 1, ChartY + (i - 1) * ChartHigh / 2}, {8, 3}, Side::Right);
            times[i] = Label(2.3f, {This + 4 + (i - 1) * (Wide - 18) / 2, ChartY - ChartHigh / 2 - 2.2f}, {10, 3}, i == 0 ? Side::Left : i == 1 ? Side::Center : Side::Right);
        }
        hands = Label(3.6f, {This, -12.5f}, {Wide, 6});
        counts = Label(3, {This, -20}, {Wide, 9});
        auto button = [](char const* says, float x, float width, std::function<void()> press, float y = -29.5f) {
            auto made = BSML::Lite::CreateUIButton(details->transform, says, press);
            auto rect = made->GetComponent<RectTransform*>();
            rect->anchorMin = {0.5f, 0.5f};
            rect->anchorMax = {0.5f, 0.5f};
            rect->pivot = {0.5f, 0.5f};
            rect->sizeDelta = {width, 8};
            rect->anchoredPosition = {x, y};
            return made;
        };
        replayButton = button("Watch replay", This - 23, 30, [] { WatchReplay(hint); });
        statsButton = button("More", This + 5, 22, [] { ShowPageOf(!inStats); });
        BSML::Lite::AddHoverHint(statsButton, "Both hands, timing, where the cuts were best, and more");
        coachButton = button("Ask Ayva", This + 28, 20, AskCoach);
        friendButton = button("Add friend", Who + 14, 26, AskFriend, -33);
        BuildStats();
        hint = Label(2.6f, {This, -36.5f}, {Wide, 4});
    }

    // ---- the second page ----

    static void BuildStats() {
        using Side = TMPro::TextAlignmentOptions;
        constexpr float left = This - Wide / 2, high = 4.1f;
        for (size_t line = 0; line <= Lines; line++) {
            float y = 23.5f - static_cast<float>(line) * high;
            table[line * 3] = Label(2.5f, {left + 11, y}, {22, 4}, Side::Left);
            table[line * 3 + 1] = Label(2.6f, {left + 28, y}, {13, 4});
            table[line * 3 + 2] = Label(2.6f, {left + 41, y}, {13, 4});
        }
        // As the player sees them, the bottom row at the bottom
        for (size_t i = 0; i < cells.size(); i++) {
            Vector2 at{left + 52 + static_cast<float>(i % 4) * 7, -3.5f + static_cast<float>(i / 4) * 7};
            cells[i] = BSML::Lite::CreateImage(details->transform, BSML::Utilities::ImageResources::GetWhitePixel(), at, {6.5f, 6.5f});
            cells[i]->raycastTarget = false;
            cellTexts[i] = Label(2.3f, at, {7, 4});
        }
        gridNote = Label(2.4f, {left + 62.5f, 19.5f}, {30, 8});
        figures = Label(2.7f, {This, -18}, {Wide, 14});
        figures->lineSpacing = 6;
    }

    static void ShowPageOf(bool stats) {
        inStats = stats;
        for (auto text : {points, chartNote, hands, counts}) text->gameObject->active = !stats;
        for (auto& text : heights) text->gameObject->active = !stats;
        for (auto& text : times) text->gameObject->active = !stats;
        // An empty chart has no picture and would be a white box
        chart->gameObject->active = !stats && chart->sprite;
        for (auto& text : table) text->gameObject->active = stats;
        for (auto& text : cellTexts) text->gameObject->active = stats;
        for (auto& cell : cells) cell->gameObject->active = stats;
        for (auto text : {gridNote, figures}) text->gameObject->active = stats;
        BSML::Lite::SetButtonText(statsButton, stats ? "Overview" : "More");
    }

    static void ShowStats(PlayedRun const& run) {
        statsButton->interactable = run.stats.has_value();
        if (!run.stats) {
            ShowPageOf(false);
            return;
        }
        auto const& s = *run.stats;
        auto line = [](size_t at, std::string const& what, std::string const& l, std::string const& r) {
            table[at * 3]->text = Dim + what + "</color>";
            table[at * 3 + 1]->text = l;
            table[at * 3 + 2]->text = r;
        };
        auto parts = [](std::array<double, 3> const& c) { return fmt::format("{:.1f} {:.1f} {:.1f}", c[0], c[1], c[2]); };
        auto share = [](double v) { return fmt::format("{:.0f}%", v * 100); };
        line(0, "", "<color=#FF5C8A><b>Left</b></color>", "<color=#7FD4FF><b>Right</b></color>");
        line(1, "Average cut", fmt::format("{:.2f}", run.left), fmt::format("{:.2f}", run.right));
        line(2, "Before, centre, after", "<size=80%>" + parts(s.left.cut) + "</size>", "<size=80%>" + parts(s.right.cut) + "</size>");
        line(3, "Swing before", share(s.left.before), share(s.right.before));
        line(4, "Swing after", share(s.left.after), share(s.right.after));
        line(5, "Time dependence", fmt::format("{:.3f}", s.left.timeDependence), fmt::format("{:.3f}", s.right.timeDependence));
        line(6, "Timing", fmt::format("{:.0f} ms", s.left.timing * 1000), fmt::format("{:.0f} ms", s.right.timing * 1000));
        line(7, "Missed", std::to_string(s.left.misses), std::to_string(s.right.misses));
        line(8, "Bad cuts, bombs hit", fmt::format("{}, {}", s.left.badCuts, s.left.bombs), fmt::format("{}, {}", s.right.badCuts, s.right.bombs));
        double low = 108;
        for (double v : s.grid) if (v > 0) low = std::min(low, v);
        for (size_t i = 0; i < cells.size(); i++) {
            double v = s.grid[i];
            // From the window's violet to the website's, the better the brighter
            auto t = v > 0 ? static_cast<float>(std::clamp((v - low) / (115 - low), 0.0, 1.0) * 0.8 + 0.2) : 0;
            cells[i]->color = Color{0.16f + t * 0.4f, 0.11f + t * 0.06f, 0.24f + t * 0.6f, 1};
            cellTexts[i]->text = v > 0 ? fmt::format("{:.1f}", v) : std::string(Dim) + "–</color>";
        }
        gridNote->text = std::string(Dim) + "Best cuts</color>";
        auto figure = [](char const* what, std::string const& value) { return fmt::format("{}{}</color> {}     ", Dim, what, value); };
        std::string text;
        if (run.bonus > 0) text += figure("Modifiers", fmt::format("<color=#5FD38A>+{:.0f}% pp</color>", run.bonus * 100));
        text += figure("115 streak", std::to_string(s.streak));
        if (run.watched > 0) text += figure("Replay watched", run.watched == 1 ? "Once" : fmt::format("{} times", run.watched));
        if (s.pausedSeconds > 0) text += figure("Paused", Format::Clock(s.pausedSeconds));
        text += "\n";
        if (s.jumpDistance > 0) text += figure("Jump distance", fmt::format("{:.2f} m", s.jumpDistance));
        if (s.height > 0) text += figure("Player height", fmt::format("{:.2f} m", s.height));
        text += figure("Head", fmt::format("{:+.2f}, {:.2f}, {:+.2f} m", s.head[0], s.head[1], s.head[2]));
        figures->text = text;
    }

    // ---- friends ----

    static void ShowFriend() { BSML::Lite::SetButtonText(friendButton, isFriend ? "Remove friend" : "Add friend"); }

    static void AskFriend() {
        friendButton->interactable = false;
        App::Async<Answer<bool>>([server = App::CurrentServer(), id = current.playerId, on = !isFriend] { return SetFriend(server, id, on); }, [open = opened](Answer<bool>& answer) {
            if (open != opened || !details) return;
            friendButton->interactable = true;
            if (answer.value) isFriend = *answer.value;
            else hint->text = "<color=#FF8B7A>" + Format::Plain(answer.error, 80) + "</color>";
            ShowFriend();
        });
    }

    static void ShowPlayer(Profile const& profile, std::string const& picture) {
        standing->text = fmt::format("{}#</color>{}   {}", Dim, profile.rank, Format::Pp(profile.pp));
        level->text = profile.prestige > 0 ? fmt::format("Level {}   {}Prestige</color> {}", profile.level, Dim, profile.prestige) : fmt::format("Level {}", profile.level);
        Pictures::Show(portrait, profile.id, profile.picture, profile.name);
        Pictures::Set(star, picture);
        for (size_t i = 0; i < skills.size(); i++) {
            auto [r, g, b] = SkillColors[i];
            auto named = fmt::format("<color=#{:02X}{:02X}{:02X}>{}</color>", static_cast<int>(r * 255), static_cast<int>(g * 255), static_cast<int>(b * 255), SkillNames[i]);
            skills[i]->text = i == 0 ? fmt::format("{}  {:.0f}pp  {}{:.0f}%</color>", named, profile.skills[i].pp, Dim, profile.skills[i].share * 100)
                : fmt::format("{}\n{:.0f}pp\n{}{:.0f}%</color>", named, profile.skills[i].pp, Dim, profile.skills[i].share * 100);
        }
    }

    static std::string ChartTitle() { return std::string(Dim) + "Acc over time</color>"; }

    static std::string Describe(Draw::Moment const& m) {
        auto text = fmt::format("<b>{}</b>   {}", Format::Clock(m.time), m.accuracy > 0 ? Format::Accuracy(m.accuracy) : std::string(Dim) + "Before the first note</color>");
        if (m.mistakes) text += fmt::format("   {}{} so far</color>", Dim, m.mistakes == 1 ? "1 mistake" : fmt::format("{} mistakes", m.mistakes));
        // In the colours of the marks
        auto here = [&text](int count, char const* color, char const* name) {
            if (count) text += fmt::format("   <color={}>{}{}</color>", color, name, count > 1 ? fmt::format(" ×{}", count) : "");
        };
        here(m.misses, "#FF8B7A", "Missed");
        here(m.badCuts, "#FFD76A", "Bad cut");
        here(m.bombs, "#8FC7FF", "Bomb");
        return text;
    }

    /// Every frame while the window is open: what the chart shows where it is pointed at
    static void Follow(int open) {
        if (open != opened || !details || !chart || !details->gameObject->activeInHierarchy) return;
        static int shown = -1;
        auto at = chart->gameObject->activeInHierarchy ? Reach::On(chart->rectTransform) : std::nullopt;
        auto moment = at ? Draw::MomentAt(charted, at->x) : std::nullopt;
        if (moment) {
            // On the second that is shown, so the line stands on the graph's own points
            float const part = static_cast<float>(Draw::PartOf(charted, moment->time));
            chartLine->rectTransform->anchoredPosition = {(part - 0.5f) * chart->rectTransform->rect.width, 0};
        }
        // Text is only laid out again when it changes
        if (int const now = moment ? moment->time : -1; std::exchange(shown, now) != now || chartLine->gameObject->active != moment.has_value()) {
            chartNote->text = moment ? Describe(*moment) : ChartTitle();
            chartLine->gameObject->active = moment.has_value();
        }
        BSML::MainThreadScheduler::ScheduleNextFrame([open] { Follow(open); });
    }

    static void ShowRun(PlayedRun const& run, std::optional<Draw::Chart> const& drawn) {
        if (!run.clans.empty() && current.clans.empty()) title->text = std::string(title->text) + "   <size=70%>" + Format::Clans(run.clans) + "</size>";
        friendButton->gameObject->active = run.isFriend.has_value();
        isFriend = run.isFriend.value_or(false);
        ShowFriend();
        fcPp = run.fcPp;
        fcAccuracy = run.stats ? run.stats->fcAccuracy : 0;
        ShowStats(run);
        if (!run.replay) {
            watchable = false;
            replayButton->interactable = false;
            chartNote->text = std::string(Dim) + "This score has no replay, so there is no accuracy over the song.</color>";
            return;
        }
        chartNote->text = ChartTitle();
        auto average = [](double cut) { return cut > 0 ? fmt::format("{:.2f}", cut) : std::string("no cuts"); };
        hands->text = fmt::format("<color=#FF5C8A>Left hand</color> {}    <color=#7FD4FF>Right hand</color> {}   <size=75%>{}out of 115</color></size>", average(run.left), average(run.right), Dim);
        if (!drawn) return;
        Pictures::Set(chart, drawn->png);
        chart->gameObject->active = !inStats;
        for (int i = 0; i < 3; i++) {
            heights[i]->text = fmt::format("{}{:.0f}%</color>", Dim, (drawn->low + (1 - drawn->low) * i / 2) * 100);
            times[i]->text = fmt::format("{}{}</color>", Dim, Format::Clock(drawn->end * i / 2));
        }
        charted = run;
        Follow(opened);
    }

    /// Both come from the server, each as soon as it is there
    static void LoadBoth() {
        int open = ++opened;
        Pictures::Set(star, "");
        Pictures::Set(chart, "");
        chartLine->gameObject->active = false;
        for (auto const& list : {std::span<UnityW<TMPro::TextMeshProUGUI>>(skills), std::span<UnityW<TMPro::TextMeshProUGUI>>(heights), std::span<UnityW<TMPro::TextMeshProUGUI>>(times)}) for (auto& text : list) text->text = "";
        for (auto text : {standing, hands}) text->text = "";
        statsButton->interactable = false;
        friendButton->gameObject->active = false;
        friendButton->interactable = true;
        ShowPageOf(false);
        level->text = std::string(Dim) + "Loading…</color>";
        chartNote->text = std::string(Dim) + "Loading…</color>";
        struct Who { Answer<Profile> profile; std::string star; };
        App::Async<Who>([server = App::CurrentServer(), id = current.playerId] {
            Who who{GetProfile(server, id), ""};
            if (who.profile.value) who.star = Draw::SkillStar(*who.profile.value);
            return who;
        }, [open](Who& who) {
            if (open != opened || !details) return;
            if (who.profile.value) ShowPlayer(*who.profile.value, who.star);
            else level->text = Format::Plain(who.profile.error, 60);
        });
        struct What { Answer<PlayedRun> run; std::optional<Draw::Chart> chart; };
        App::Async<What>([server = App::CurrentServer(), id = current.id] {
            What what{GetRun(server, id), {}};
            if (what.run.value) what.chart = Draw::AccuracyChart(*what.run.value);
            return what;
        }, [open](What& what) {
            if (open != opened || !details) return;
            if (what.run.value) ShowRun(*what.run.value, what.chart);
            else chartNote->text = Format::Plain(what.run.error, 80);
        });
    }

    static void Build(Transform* parent) {
        details = BSML::Lite::CreateModal(parent, {140, 80}, nullptr);
        BuildPlayer();
        BuildRun();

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
        // Only a player's best run has a rank
        title->text = score.failed ? (score.ending == "lower" ? "<color=#5FD38A>" : "<color=#FF8B7A>") + Format::Ending(score) + "</color>" : score.rank > 0 ? fmt::format("<color=#B0A8D6>#{}</color>  {}", score.rank, Format::Plain(score.player, 24)) : Format::Plain(score.player, 24);
        if (!score.failed && !score.clans.empty()) title->text = std::string(title->text) + "   <size=70%>" + Format::Clans(score.clans) + "</size>";
        Pictures::Show(portrait, score.playerId, score.picture, score.player);
        when->text = fmt::format("{}{}", Format::Ago(score.setAt), score.headset.empty() ? "" : "   <color=#B0A8D6>on</color>   " + Format::Plain(score.headset, 30));
        result->text = Format::Number(score.baseScore);
        fcAccuracy = fcPp = 0;
        ShowAccuracy(false);
        ShowWorth(false);
        // The website's colours. The second line only when the server knows these two
        points->text = score.pp <= 0 ? "" : fmt::format("<color=#B0A8D6>{}</color>    <color=#8CFFFF>Pass {:.1f}pp</color>    <color=#FF4DFF>Acc {:.1f}pp</color>    <color=#FF5C8A>Tech {:.1f}pp</color>", PpName, score.passPp, score.accPp, score.techPp)
            + (score.staminaPp > 0 || score.readingPp > 0 ? fmt::format("\n<color=#FFB454>Stamina {:.1f}pp</color>    <color=#6FE39A>Reading {:.1f}pp</color>", score.staminaPp, score.readingPp) : "");
        auto count = [](int value, char const* name) { return value ? fmt::format("<color=#B0A8D6>{}</color> <color=#FF8B7A>{}</color>    ", name, value) : std::string(); };
        auto mistakes = score.fullCombo ? "<color=#5FD38A>Full combo</color>" : count(score.misses, "Missed") + count(score.badCuts, "Bad cuts") + count(score.bombs, "Bombs hit") + count(score.walls, "Walls hit");
        counts->text = fmt::format("{}\n<color=#B0A8D6>Max combo</color> {}    <color=#B0A8D6>Pauses</color> {}{}{}", mistakes, score.maxCombo, score.pauses,
            score.pausePenalty > 0 ? fmt::format(" <color=#FF8B7A>(-{}% score)</color>", score.pausePenalty) : "",
            score.modifiers.empty() ? "" : "    <color=#B0A8D6>Modifiers</color> " + Format::Plain(score.modifiers));
        bool const replays = watchable = App::HasReplay(), coachable = mine && App::CanCoach();
        replayButton->interactable = replays;
        coachReplayButton->interactable = replays;
        coachButton->gameObject->active = mine;
        coachButton->interactable = coachable;
        hint->text = !replays ? "<color=#B0A8D6>Install the Replay mod to watch replays.</color>"
            : mine && !coachable ? "<color=#B0A8D6>Install Camera Utils to ask Ayva.</color>" : "";
        Windows::Open(details);
        LoadBoth();
    }

    void Hide() {
        asked++;
        if (details) details->Hide();
        if (coach) coach->Hide();
    }

    void Reset() {
        asked++;
        opened++;
        details = nullptr;
        coach = nullptr;
    }
}
