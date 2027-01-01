// The leaderboard beside song select. Its layout and the way it takes over the game's table follow
// BeatLeader's beatleader-qmod, src/UI/LeaderboardUI.cpp (MIT, see THIRD_PARTY.md).
#include "ui/leaderboard.hpp"

#include <array>
#include <cmath>
#include <unordered_map>

#include "GlobalNamespace/LeaderboardTableCell.hpp"
#include "GlobalNamespace/LeaderboardTableView.hpp"
#include "GlobalNamespace/LoadingControl.hpp"
#include "GlobalNamespace/MainFlowCoordinator.hpp"
#include "GlobalNamespace/PlatformLeaderboardViewController.hpp"
#include "HMUI/HoverHint.hpp"
#include "HMUI/IconSegmentedControl.hpp"
#include "HMUI/ImageView.hpp"
#include "HMUI/Screen.hpp"
#include "HMUI/TableView.hpp"
#include "HMUI/ViewController.hpp"
#include "System/Collections/Generic/List_1.hpp"
#include "TMPro/FontStyles.hpp"
#include "TMPro/TextAlignmentOptions.hpp"
#include "UnityEngine/Application.hpp"
#include "UnityEngine/Object.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Time.hpp"
#include "UnityEngine/Vector3.hpp"
#include "UnityEngine/UI/Button.hpp"
#include "UnityEngine/UI/Toggle.hpp"
#include "app.hpp"
#include "assets.hpp"
#include "bsml/shared/BSML-Lite.hpp"
#include "bsml/shared/BSML/MainThreadScheduler.hpp"
#include "bsml/shared/Helpers/utilities.hpp"
#include "config.hpp"
#include "core/draw.hpp"
#include "main.hpp"
#include "restart.hpp"
#include "metacore/shared/events.hpp"
#include "metacore/shared/ui.hpp"
#include "ui/details.hpp"
#include "ui/format.hpp"
#include "ui/modifiers.hpp"
#include "ui/pictures.hpp"
#include "ui/windows.hpp"
#include "ui/signs.hpp"

using namespace GlobalNamespace;
using namespace UnityEngine;

// From MetaCore 2.0.7 on, PNG_SPRITE looks for the pictures here
using namespace IncludedAssets;

namespace HighSaber::Leaderboard {
    static constexpr int PageSize = 10;
    /// While HighSaber shows, everything stands where BeatLeader has it: the icons beside the rows, and the logo, the player
    /// and their picture above the header.
    static constexpr float Left = 100, Middle = 139, Picture = 180;
    /// The middle of the column to the right of that, which stays free for HighSaber's button while BeatLeader shows.
    /// BeatLeader's picture ends at 188 and ScoreSaber's banner before that; the screen ends at 240.
    static constexpr float Right = 215;
    static constexpr float BarWidth = 39, BarHeight = 3.6f, BarY = 43.5f;
    static Color const Own{0.7f, 0, 0.7f, 0.3f}, Others{0.07f, 0, 0.14f, 0.05f}, Clear{1, 1, 1, 0};
    /// The line under a row, and while it is pointed at
    static Color const Line{0.36f, 0.25f, 0.85f, 0.8f}, HoveredLine{1, 0.6f, 0.2f, 1};
    /// BeatLeader's colours for the icons at the side
    static Color const Chosen{0, 0.75f, 1, 1}, Faded{0.8f, 0.8f, 0.8f, 0.45f}, Pointed{1, 1, 1, 1};

    static UnityW<PlatformLeaderboardViewController> board;
    static UnityW<GameObject> screen;
    /// What only shows with HighSaber: around the rows, and in the header
    static UnityW<RectTransform> around, bar;
    static SignRow signs;
    static UnityW<TMPro::TextMeshProUGUI> header, name, rank, status, captor, worth, level, nextLevel;
    /// What the last play did to the pp and the ranks: the number, an arrow, and by how much
    struct GainLine { UnityW<TMPro::TextMeshProUGUI> now, by; UnityW<HMUI::ImageView> arrow; };
    static std::array<GainLine, 3> gains;
    static UnityW<UI::Button> toggle;
    /// Asks for the map to be ranked, and shows how that stands
    static UnityW<BSML::ClickableImage> ask;
    static UnityW<HMUI::ImageView> askBox;
    static bool askable;
    static UnityW<HMUI::ImageView> logo, spinner, prestige, rankIcon, track, progress;
    static UnityW<BSML::ClickableImage> up, me, down, own, kind, link;
    static std::array<UnityW<BSML::ClickableImage>, 3> scopes;
    static UnityW<BSML::ModalView> kinds;
    static Pictures::Place portrait;
    /// What other leaderboard mods put here, hidden while HighSaber shows
    static std::vector<UnityW<GameObject>> hidden;
    static std::vector<UnityW<Behaviour>> hiddenTexts;

    struct Cell { UnityW<HMUI::ImageView> background, line; Pictures::Place picture; Score score; bool mine; };
    static std::unordered_map<LeaderboardTableCell*, Cell> cells;
    static std::vector<Score> rows;
    static std::optional<Score> mine;
    static std::optional<Player> player;
    /// Their level and prestige, which take a second question
    static std::optional<Profile> profile;
    static int page = 1, asked;
    /// The board shows the player's own runs instead of everybody's best
    static bool attempts;
    /// The map in the header when it has stars, to give its stars again when a modifier is switched
    struct Rated { Server server; std::string hash, mode, difficulty, state; Stars stars; };
    static std::optional<Rated> rated;

    /// What the icons at the side choose from. They stay as they are from map to map
    struct Choice { char const* value; char const* says; };
    static constexpr std::array<Choice, 3> Scopes{{{"", "Everyone"}, {"friends", "Friends"}, {"clan", "My clans"}}};
    static constexpr std::array<Choice, 5> Kinds{{{"", "All runs"}, {"nomods", "No modifiers"}, {"nopause", "No pauses"}, {"scpm", "Small notes + pro"}, {"event", "Event"}}};
    /// The button for the event's leaderboard, and whether the map is in an event
    static UnityW<UI::Button> eventKind;
    static bool hasEvent;
    static size_t chosenScope, chosenKind;

    static bool Others_Installed() {
        static bool const installed = App::HasMod("bl") || App::HasMod("BeatLeader") || App::HasMod("ScoreSaber");
        return installed;
    }
    /// Maps HighSaber has a leaderboard for
    static bool HasBoard() { return board && !MapHash(board->_beatmapKey).empty(); }
    static bool Shown() { return HasBoard() && (getConfig().ShowPanel.GetValue() || !Others_Installed()); }

    static void Clean() {
        rows.clear();
        board->_scores->Clear();
        auto table = board->_leaderboardTableView;
        table->_scores = board->_scores;
        table->_tableView->SetDataSource(il2cpp_utils::try_cast<HMUI::TableView::IDataSource>(table.unsafePtr()).value(), true);
    }

    static void Say(std::string const& text) {
        board->_loadingControl->Hide();
        board->_hasScoresData = false;
        board->_loadingControl->ShowText(text, false);
    }

    static void Load(int wanted, float wait);

    // ---- the logo, which is a loading circle while something is sent ----

    /// 0 is the logo, 1 the circle
    static float turned;
    static bool turning;

    static bool Sending() { return App::PostState().kind == Uploads::State::Sending; }

    static void Spin() {
        turning = false;
        if (!logo || !spinner) return;
        float to = Sending() ? 1 : 0, step = Time::get_deltaTime() * 5;
        // Nobody sees it: jump to the end, so nothing runs during a song
        if (!screen || !screen->activeInHierarchy) turned = to;
        else turned = turned < to ? std::min(to, turned + step) : std::max(to, turned - step);
        // Whatever is touched has its whole panel drawn anew, so nothing is that stays as it is
        static float drawn = -1;
        if (std::exchange(drawn, turned) != turned || spinner->gameObject->active != (turned > 0)) {
            logo->transform->localScale = {1 - turned, 1 - turned, 1};
            spinner->transform->localScale = {turned, turned, 1};
            spinner->gameObject->active = turned > 0;
        }
        if (turned > 0) {
            static float angle;
            angle = std::fmod(angle + Time::get_deltaTime() * 300, 360.0f);
            spinner->transform->localEulerAngles = {0, 0, -angle};
        }
        if (turned == to && (to == 0 || !screen || !screen->activeInHierarchy)) return;
        turning = true;
        BSML::MainThreadScheduler::ScheduleNextFrame(Spin);
    }
    static void Animate() { if (!turning) Spin(); }

    static void SetHeader(std::string const& text, Stars const& of = {}) {
        header->text = text;
        signs.Show(header.unsafePtr(), of, 4.6f, true);
    }

    static void SetStars(std::string const& state, Stars const& stars) {
        SetHeader((state == "ranked" ? "Ranked: " : "") + Format::StarRating(stars), stars);
    }

    static std::string Unranked(Board const& data) {
        // A song from the game that isn't in the server's list
        if (data.state == "unrated") return "Rated after the first clear";
        if (data.state == "pending") return "Rating this map…";
        if (data.state == "unranked") return "This map can't be ranked";
        if (data.request == "approved") return "Approved: ranked with the next monthly batch";
        if (data.request == "declined") return data.requestAgain ? "Not ranked: a rank admin declined it" : "Not ranked: it breaks the ranking rules";
        return "Not ranked yet";
    }

    static void SetRequest(char const* picture, Color color, std::string const& says, bool open) {
        askable = open;
        for (auto part : {ask->gameObject, askBox->gameObject}) part->active = true;
        ask->sprite = Pictures::Glyph(picture);
        ask->set_defaultColor(color);
        ask->set_highlightColor(open ? Pointed : color);
        if (auto hint = ask->GetComponent<HMUI::HoverHint*>()) hint->text = says;
    }

    static void HideRequest() {
        askable = false;
        for (auto part : {ask->gameObject, askBox->gameObject}) part->active = false;
    }

    /// What the square icon says about ranking this map, like BeatLeader's
    static void ShowRequest(Board const& data) {
        static constexpr char const* How = "Rank admins decide, and approved maps are ranked once a month.";
        Color const green{0.37f, 0.83f, 0.54f, 0.9f}, red{1, 1, 1, 0.9f};
        // A light show has nothing to play, so it can't be asked for
#ifdef BEAT_SABER_1_45_3
        bool lights = board && ModeName(board->_beatmapKey) == "Lightshow";
#else
        bool lights = board && board->_beatmapKey.beatmapCharacteristic && ModeName(board->_beatmapKey) == "Lightshow";
#endif
        if (lights || HasStars(data.state) || data.state == "unrated") HideRequest();
        else if (data.state == "pending") SetRequest("done", Faded, "This map is being rated right now.", false);
        else if (data.state == "unranked") SetRequest("lock", Faded, "This map can't be ranked: it breaks the ranking rules.", false);
        else if (data.request == "declined" && data.requestAgain) SetRequest("chains", red, fmt::format("A rank admin declined this map. It can be requested again from {}.", Format::Date(data.requestAgain)), false);
        else if (data.request == "declined") SetRequest("lock", Faded, "This map can't be ranked: it breaks the ranking rules.", false);
        else if (data.request == "approved") SetRequest("done", green, "Approved: this map is ranked with the next monthly batch.", false);
        else if (data.requested) SetRequest("done", green, fmt::format("You asked for this map to be ranked. {}", How), false);
        else if (!data.passed) SetRequest("lock", Faded, "Pass this map to vote it for ranked", false);
        else SetRequest("ask", {1, 1, 1, 0.8f}, fmt::format("Ask for this map to be ranked. {}", How), true);
    }

    static void SendRequest() {
        if (!board || !ask || !askable) return;
        SetRequest("ask", Faded, "Asking for it…", false);
        App::Async<Answer<int>>([server = App::CurrentServer(), hash = MapHash(board->_beatmapKey)] { return RequestRanking(server, hash); }, [then = asked](Answer<int>& answer) {
            if (then != asked || !ask || !Shown()) return;
            Board now;
            now.state = "unrequested";
            if (answer.value) {
                now.request = "open";
                now.requested = true;
                SetHeader(Unranked(now));
            } else status->text = "<color=#FF8B7A>" + Format::Plain(answer.error, 120) + "</color>";
            ShowRequest(now);
        });
    }

    /// Lights up what is chosen at the side
    static void ShowChoices() {
        if (!kind || !own) return;
        for (size_t i = 0; i < scopes.size(); i++) scopes[i]->set_defaultColor(!attempts && i == chosenScope ? Chosen : Faded);
        me->set_defaultColor(mine && !attempts ? Color{1, 1, 1, 0.8f} : Color{0.8f, 0.8f, 0.8f, 0.2f});
        kind->set_defaultColor(!attempts && chosenKind ? Chosen : Faded);
        own->set_defaultColor(attempts ? Chosen : Faded);
        if (auto hint = kind->GetComponent<HMUI::HoverHint*>()) hint->text = fmt::format("Runs shown: {}", Kinds[chosenKind].says);
    }
    static bool Filtered() { return chosenScope || chosenKind; }

    static void ShowRows(bool more) {
        up->gameObject->active = page > 1;
        down->gameObject->active = more;
        ShowChoices();
        if (rows.empty()) Say(attempts ? "You haven't played this yet." : Filtered() ? "No scores like that here." : "Nobody has played this yet. Be the first.");
        else {
            board->_loadingControl->Hide();
            board->_hasScoresData = true;
        }
        auto table = board->_leaderboardTableView;
        table->_rowHeight = rows.size() > PageSize ? 5.5f : 6;
        table->_specialScorePos = -1;
        table->_scores = board->_scores;
        table->_tableView->SetDataSource(il2cpp_utils::try_cast<HMUI::TableView::IDataSource>(table.unsafePtr()).value(), true);
    }

    static void FillAttempts(Board const& data) {
        SetHeader("Attempts");
        HideRequest();
        captor->text = "";
        worth->text = "";
        page = data.page;
        mine.reset();
        rows = data.scores;
        board->_scores->Clear();
        for (size_t i = 0; i < rows.size(); i++) {
            auto& s = rows[i];
            if (player && player->id == s.playerId) s.picture = player->picture;
            auto text = fmt::format("{}<pos=40%>{}   {}   <size=80%><color=#B0A8D6>{}</color></size>", s.failed && s.ending != "lower" ? "<color=#FF8B7A>" + Format::Ending(s) + "</color>" : "<color=#5FD38A>Cleared</color>", Format::Accuracy(s.accuracy), Format::Marks(s), Format::Ago(s.setAt));
            board->_scores->Add(LeaderboardTableView::ScoreData::New_ctor(s.baseScore, text, (page - 1) * data.pageSize + static_cast<int>(i) + 1, false));
        }
        ShowRows(page * data.pageSize < data.total);
    }

    /// FC or how many mistakes, then the modifiers
    static std::string Results(Score const& s) {
        int mistakes = s.misses + s.badCuts + s.bombs;
        auto marks = Format::Marks(s);
        if (s.fullCombo || !mistakes) return marks;
        return fmt::format("<color=#FF8B7A>{}x</color>{}{}", mistakes, marks.empty() ? "" : " ", marks);
    }

    static void Fill(Board const& data, int tries) {
        if (HasStars(data.state)) SetStars(data.state, data.played);
        else SetHeader(Unranked(data));
        ShowRequest(data);
        captor->text = data.captor ? fmt::format("<size=80%><color=#B0A8D6>Captured by</color></size>\n{}{}", Format::Clans({data.captor->tag}), Format::Plain(data.captor->name, 22)) : "";
        worth->text = data.state == "ranked" ? Format::Modifiers(data.modifiers) : "";
        page = data.page;
        mine = data.mine;
        rows = data.scores;
        board->_scores->Clear();
        // Your own score stays in sight on every page, above or below the others
        if (mine && !rows.empty() && std::none_of(rows.begin(), rows.end(), [](Score const& s) { return s.id == mine->id; })) {
            if (mine->rank < rows.front().rank) rows.insert(rows.begin(), *mine);
            else rows.push_back(*mine);
        }
        for (auto const& s : rows) {
            // As BeatLeader's FormatPlayerScore
            size_t clans = std::min<size_t>(2, s.clans.size());
            auto text = fmt::format("{}{}<pos=40%>{}   {} {} <size=60%>{}</size>", Format::Plain(s.player, 22 - clans * 3), clans ? fmt::format("  <size={}%>{}</size>", 100 - clans * 10, Format::Clans(s.clans, clans)) : "",
                s.pp > 0 ? Format::Pp(s.pp) : data.state == "rated" ? "" : "<color=#B0A8D6>no pp</color>", Format::Accuracy(s.accuracy), Results(s), Format::Ago(s.setAt));
            board->_scores->Add(LeaderboardTableView::ScoreData::New_ctor(s.baseScore, text, s.rank, false));
        }
        ShowRows(page * data.pageSize < data.total);
        if (data.state == "pending" && tries < 10) {
            int ask = asked;
            BSML::MainThreadScheduler::ScheduleAfterTime(3, [=] { if (ask == asked && Shown()) Load(page, 0); });
        }
    }

    static void ShowModified() {
        if (!rated || attempts || !Shown() || !screen) return;
        static int changes;
        App::Async<Stars>([of = *rated, modifiers = Modifiers::Chosen()] { return StarsWith(of.server, of.hash, of.mode, of.difficulty, modifiers, of.stars); }, [ask = asked, change = ++changes](Stars& stars) {
            if (ask == asked && change == changes && rated && Shown() && screen) SetStars(rated->state, stars);
        });
    }

    static void Load(int wanted, float wait) {
        rated.reset();
        // Tells answers for a map or page left meanwhile apart
        static int tries;
        static std::string last;
        int ask = ++asked;
        auto key = board->_beatmapKey;
        auto hash = MapHash(key), mode = ModeName(key), difficulty = DifficultyName(key.difficulty);
        auto here = hash + mode + difficulty;
        tries = here == last ? tries + 1 : 0;
        last = here;
        auto server = App::CurrentServer();
        // Everybody's scores and replays are open to all. These are the player's own.
        if (!server.Linked() && (attempts || chosenScope)) {
            rows.clear();
            mine.reset();
            page = 1;
            HideRequest();
            captor->text = "";
            worth->text = "";
            for (auto turn : {up, down}) turn->gameObject->active = false;
            ShowChoices();
            SetHeader("HighSaber");
            Say(fmt::format("To see {}, go back to the main menu, press HighSaber on the left, and link this headset.", attempts ? "your attempts" : chosenScope == 1 ? "your friends' scores" : "your clans' scores"));
            return;
        }
        BSML::MainThreadScheduler::ScheduleAfterTime(wait, [=, tries = tries] {
            if (ask != asked) return;
            auto modifiers = Modifiers::Chosen();
            App::Async<Answer<Board>>([=, attempts = attempts, view = BoardView{Kinds[chosenKind].value, Scopes[chosenScope].value}] { return attempts ? GetAttempts(server, hash, mode, difficulty, wanted, PageSize) : GetBoard(server, hash, mode, difficulty, wanted, PageSize, view, modifiers); }, [=](Answer<Board>& answer) {
                if (ask != asked || !Shown() || !screen) return;
                if (answer.value && attempts) FillAttempts(*answer.value);
                else if (answer.value) {
                    // Without an event, the server gives everybody's best
                    hasEvent = !answer.value->event.empty();
                    if (!hasEvent && Kinds[chosenKind].value == std::string_view("event")) chosenKind = 0;
                    Fill(*answer.value, tries);
                    if (!HasStars(answer.value->state)) return;
                    rated = Rated{server, hash, mode, difficulty, answer.value->state, answer.value->stars};
                    // Switched while this was on its way
                    if (Modifiers::Chosen() != modifiers) ShowModified();
                }
                else {
                    SetHeader("HighSaber");
                    Say(answer.status == 401 ? "This headset is no longer linked." : answer.error);
                }
            });
        });
    }

    static void Turn(int to) {
        Clean();
        Say("Loading");
        Load(std::max(1, to), 0);
    }

    /// The arrows stay until the player picks another map. Returns whether there are any
    static bool ShowGains() {
        auto const& post = App::PostState();
        std::vector<Gain> all;
        if (post.kind == Uploads::State::Sent && post.score && post.score->change && board) {
            auto key = board->_beatmapKey;
            auto here = MapHash(key) + ModeName(key) + DifficultyName(key.difficulty);
            std::transform(here.begin(), here.end(), here.begin(), [](unsigned char c) { return std::tolower(c); });
            if (here == post.score->map) all = GainsOf(*post.score->change);
        }
        // Beside each other, with the whole line in the middle
        constexpr float Gap = 0.8f, Between = 5, Arrow = 2.6f, Y = 63;
        float wide = 0;
        for (size_t i = 0; i < gains.size(); i++) {
            auto& line = gains[i];
            bool shown = i < all.size(), moved = shown && all[i].way;
            line.now->gameObject->active = shown;
            line.by->gameObject->active = moved;
            line.arrow->gameObject->active = moved;
            if (!shown) continue;
            line.now->text = all[i].now;
            wide += line.now->preferredWidth + (i ? Between : 0);
            if (!moved) continue;
            auto color = all[i].way > 0 ? Color{0.373f, 0.827f, 0.541f, 1} : Color{1, 0.545f, 0.478f, 1};
            line.by->text = all[i].by;
            line.by->color = color;
            line.arrow->sprite = Pictures::Glyph(all[i].way > 0 ? "rise" : "fall");
            line.arrow->color = color;
            wide += 2 * Gap + Arrow + line.by->preferredWidth;
        }
        float x = Middle - wide / 2;
        auto put = [&](RectTransform* part, float width) {
            part->anchoredPosition = {x + width / 2, Y};
            x += width;
        };
        for (size_t i = 0; i < all.size() && i < gains.size(); i++) {
            auto& line = gains[i];
            put(line.now->rectTransform, line.now->preferredWidth);
            if (all[i].way) {
                x += Gap;
                put(line.arrow->rectTransform, Arrow);
                x += Gap;
                put(line.by->rectTransform, line.by->preferredWidth);
            }
            x += Between;
        }
        return !all.empty();
    }

    static void ShowPlayer() {
        if (!name) return;
        name->text = player ? Format::Plain(player->name, 24) : "";
        rank->text = player ? fmt::format("#{}     {}", player->rank, Format::Pp(player->pp)) : "";
        portrait.image->transform->parent->gameObject->active = player.has_value();
        if (player) Pictures::Show(portrait, player->id, player->picture, player->name);
        bool leveled = player && profile && profile->id == player->id;
        for (auto text : {level, nextLevel}) text->gameObject->active = leveled;
        for (auto image : {prestige, track, progress}) image->gameObject->active = leveled;
        rankIcon->gameObject->active = player.has_value();
        // Each icon stands in front of its centred text
        rankIcon->rectTransform->anchoredPosition = {Middle - rank->preferredWidth / 2 - 3, leveled ? 50.0f : 47.0f};
        rank->rectTransform->anchoredPosition = {Middle, leveled ? 50.0f : 47.0f};
        name->rectTransform->anchoredPosition = {Middle + (leveled ? 3 : 0), leveled ? 56.0f : 54.0f};
        if (leveled) {
            auto shape = "prestige " + std::to_string(profile->prestige);
            auto kept = Pictures::Kept(shape);
            prestige->sprite = kept ? kept : Pictures::Keep(shape, Draw::PrestigeShape(profile->prestige));
            prestige->rectTransform->anchoredPosition = {Middle - std::min(name->preferredWidth, name->rectTransform->rect.width) / 2 - 1, 56};
            level->text = std::to_string(profile->level);
            nextLevel->text = std::to_string(profile->level + 1);
            float share = profile->needed > 0 ? std::clamp(static_cast<float>(profile->into) / profile->needed, 0.0f, 1.0f) : 1;
            auto full = progress->rectTransform;
            full->sizeDelta = {BarWidth * share, BarHeight};
            full->anchoredPosition = {Middle - BarWidth * (1 - share) / 2, BarY};
        }
        Animate();
        auto const& post = App::PostState();
        using Kind = Uploads::State::Kind;
        // The line about posting makes room for the arrows
        status->rectTransform->anchoredPosition = {Middle, ShowGains() ? 68.5f : 63.5f};
        switch (post.kind) {
            case Kind::Idle: status->text = !App::CurrentServer().Linked() ? "<color=#B0A8D6>To post your scores, link this headset in the main menu</color>" : App::Sends() ? "" : "<color=#FFB454>Your scores aren't sent. Turn that on under the play button</color>"; break;
            case Kind::Sending: status->text = "<color=#C08BFF>" + post.message + "…</color>"; break;
            case Kind::Sent: status->text = post.score->failed ? "<color=#5FD38A>Attempt saved</color>" : post.score->event ? "<color=#5FD38A>Event score posted</color>   " + (post.score->pp > 0 ? Format::Pp(post.score->pp) + "   " : "") + EventNews(*post.score->event) : post.score->pp > 0 ? fmt::format("<color=#5FD38A>Score posted</color>   {}", Format::Pp(post.score->pp)) : "<color=#5FD38A>Score posted</color>"; break;
            case Kind::Refused: status->text = "<color=#FF8B7A>Not posted: " + Format::Plain(post.message, 120) + "</color>"; break;
            case Kind::Lower: status->text = "<color=#B0A8D6>Not sent: your best here is " + (post.best.pp > 0 ? Format::Pp(post.best.pp) : Format::Accuracy(post.best.accuracy)) + "</color>"; break;
            case Kind::Waiting: status->text = "<color=#FFB454>" + Format::Plain(post.message, 140) + "</color>"; break;
        }
    }

    static void LoadPlayer() {
        static std::string whose;
        auto server = App::CurrentServer();
        if (std::exchange(whose, server.token) != server.token) {
            player.reset();
            profile.reset();
        }
        ShowPlayer();
        if (!server.Linked()) return;
        App::Async<Answer<Player>>([=] { return GetMe(server); }, [token = server.token](Answer<Player>& answer) {
            if (token != App::CurrentServer().token) return;
            if (answer.value) player = answer.value;
            ShowPlayer();
            if (!player) return;
            App::Async<Answer<Profile>>([server = App::CurrentServer(), id = player->id] { return GetProfile(server, id); }, [token](Answer<Profile>& answer) {
                if (token != App::CurrentServer().token || !answer.value) return;
                profile = answer.value;
                ShowPlayer();
            });
        });
    }

    static TMPro::TextMeshProUGUI* Label(Transform* parent, float size, Vector2 at, Vector2 room) {
        auto text = BSML::Lite::CreateText(parent, "", TMPro::FontStyles::Italic, size, at, room);
        text->alignment = TMPro::TextAlignmentOptions::Center;
        text->richText = true;
        text->raycastTarget = false;
        return text;
    }

    static RectTransform* Place(Component* thing, Vector2 at, Vector2 size) {
        auto rect = thing->GetComponent<RectTransform*>();
        rect->anchorMin = {0.5f, 0.5f};
        rect->anchorMax = {0.5f, 0.5f};
        rect->pivot = {0.5f, 0.5f};
        rect->sizeDelta = size;
        rect->anchoredPosition = at;
        return rect;
    }

    static BSML::ClickableImage* Icon(Sprite* sprite, char const* says, float y, float size, std::function<void()> press) {
        auto icon = BSML::Lite::CreateClickableImage(around, sprite, press, {Left, y}, {size, size});
        icon->preserveAspect = true;
        icon->set_defaultColor(Faded);
        icon->set_highlightColor(Pointed);
        BSML::Lite::AddHoverHint(icon, says);
        return icon;
    }

    static UI::Button* Button(Transform* parent, char const* called, Vector2 at, Vector2 size, std::function<void()> press) {
        auto button = BSML::Lite::CreateUIButton(parent, "", press);
        button->name = called;
        // The game sizes a button after its own wish, whatever its rectangle says
        MetaCore::UI::SetLayoutSize(button, size.x, size.y);
        Place(button, at, size);
        return button;
    }

    /// Leaves the attempts, or goes through whose scores to show
    static void Choose(size_t to) {
        if (!attempts && chosenScope == to) return;
        attempts = false;
        chosenScope = to;
        Turn(1);
    }

    /// Like BeatLeader's list of contexts
    static void BuildKinds() {
        kinds = BSML::Lite::CreateModal(board->transform, {0, 0}, {44, 12 + 9 * static_cast<float>(Kinds.size())}, nullptr, true);
        float top = (12 + 9 * static_cast<float>(Kinds.size())) / 2;
        Label(kinds->transform, 4.5f, {0, top - 5}, {40, 6})->text = "Runs to show";
        for (size_t i = 0; i < Kinds.size(); i++) {
            auto button = Button(kinds->transform, "HighSaberKind", {0, top - 14 - 9 * static_cast<float>(i)}, {36, 8}, [i] {
                if (kinds) kinds->Hide();
                attempts = false;
                chosenKind = i;
                Turn(1);
            });
            BSML::Lite::SetButtonText(button, Kinds[i].says);
            if (Kinds[i].value == std::string_view("event")) eventKind = button;
        }
    }

    static void OpenWebsite() {
        if (!board) return;
        auto key = board->_beatmapKey;
        auto server = App::CurrentServer();
        auto hash = MapHash(key);
        if (server.address.empty() || hash.empty()) return;
        Application::OpenURL(fmt::format("{}/#/map/{}/{}/{}", server.address, hash, ModeName(key), DifficultyName(key.difficulty)));
    }

    static RectTransform* Group(Transform* parent, char const* called) {
        auto group = GameObject::New_ctor(called)->AddComponent<RectTransform*>();
        group->SetParent(parent, false);
        return Place(group, {0, 0}, {0, 0});
    }

    static void Build() {
        if (screen) return;
        // As wide as the game's curved screen, so things can stand outside of the panel
        screen = BSML::Lite::CreateCanvas();
        screen->name = "HighSaberScreen";
        screen->AddComponent<HMUI::Screen*>()->_rootViewController = board.cast<HMUI::ViewController>();
        screen->transform->SetParent(board->transform, false);
        screen->transform->localScale = {1, 1, 1};
        if (auto container = GameObject::Find("ScreenContainer")) screen->transform->position = container->transform->position;
        screen->GetComponent<RectTransform*>()->sizeDelta = {480, 160};

        logo = BSML::Lite::CreateImage(screen->transform, PNG_SPRITE(logo), {Right, 52}, {13, 13});
        logo->preserveAspect = true;
        spinner = BSML::Lite::CreateImage(screen->transform, nullptr, {Right, 52}, {13, 13});
        spinner->raycastTarget = false;
        Pictures::Set(spinner, Draw::Spinner());
        turned = 0;
        spinner->gameObject->active = false;
        if (Others_Installed()) {
            toggle = Button(screen->transform, "HighSaberToggle", {Right, 27}, {36, 8}, [] {
                if (!board) return;
                getConfig().ShowPanel.SetValue(!getConfig().ShowPanel.GetValue());
                asked++;
                Clean();
                board->Refresh(true, true);
            });
        }

        // The player, above the header
        around = Group(screen->transform, "HighSaberAround");
        auto rim = BSML::Lite::CreateImage(around, Pictures::Glyph("rim"), {Picture, 51}, {17, 17});
        rim->color = {0.75f, 0.3f, 1, 1};
        rim->raycastTarget = false;
        portrait = Pictures::Make(rim->transform, {0, 0}, 16, true);
        name = Label(around, 6, {Middle, 56}, {44, 8});
        // Long names get smaller instead of running over the picture
        name->enableWordWrapping = false;
        name->enableAutoSizing = true;
        name->fontSizeMin = 3;
        name->fontSizeMax = 6;
        rank = Label(around, 4, {Middle, 50}, {52, 6});
        rank->enableWordWrapping = false;
        rankIcon = BSML::Lite::CreateImage(around, board->_globalLeaderboardIcon, {Middle, 50}, {3.4f, 3.4f});
        prestige = BSML::Lite::CreateImage(around, nullptr, {Middle, 56}, {5.4f, 5.4f});
        for (auto image : {rankIcon, prestige}) {
            image->preserveAspect = true;
            image->raycastTarget = false;
        }
        track = BSML::Lite::CreateImage(around, BSML::Utilities::ImageResources::GetWhitePixel(), {Middle, BarY}, {BarWidth, BarHeight});
        track->color = {0.2f, 0.2f, 0.22f, 1};
        track->raycastTarget = false;
        progress = BSML::Lite::CreateImage(around, BSML::Utilities::ImageResources::GetWhitePixel(), {Middle, BarY}, {0, BarHeight});
        progress->color = {0.6f, 0.1f, 0.75f, 1};
        progress->raycastTarget = false;
        level = Label(around, 3.4f, {Middle - BarWidth / 2 - 5, BarY}, {9, 5});
        nextLevel = Label(around, 3.4f, {Middle + BarWidth / 2 + 5, BarY}, {9, 5});
        status = Label(around, 3, {Middle, 63.5f}, {100, 7});
        status->enableWordWrapping = true;
        for (auto& line : gains) {
            line.now = Label(around, 3.6f, {Middle, 63}, {40, 5});
            line.by = Label(around, 3.6f, {Middle, 63}, {24, 5});
            for (auto text : {line.now, line.by}) text->enableWordWrapping = false;
            line.arrow = BSML::Lite::CreateImage(around, Pictures::Glyph("rise"), {Middle, 63}, {2.6f, 2.6f});
            line.arrow->preserveAspect = true;
            line.arrow->raycastTarget = false;
        }

        // The icons beside the rows
        RoundBox(around, {Left, 3}, {7, 29});
        // Another mod has an icon of its own below about -31
        RoundBox(around, {Left, -20}, {6.4f, 6.4f});
        RoundBox(around, {Left, -27}, {6.4f, 6.4f});
        up = Icon(PNG_SPRITE(up), "Better scores", 20.5f, 5, [] { Turn(page - 1); });
        scopes[0] = Icon(board->_globalLeaderboardIcon, "Everyone", 13.5f, 4.6f, [] { Choose(0); });
        me = Icon(board->_aroundPlayerLeaderboardIcon, "Your score", 6.5f, 4.6f, [] { if (mine && !attempts) Turn((mine->rank - 1) / PageSize + 1); });
        scopes[1] = Icon(board->_friendsLeaderboardIcon, "Friends", -0.5f, 4.6f, [] { Choose(1); });
        scopes[2] = Icon(Pictures::Glyph("clan"), "My clans", -7.5f, 4.2f, [] { Choose(2); });
        down = Icon(PNG_SPRITE(down), "More scores", -14.2f, 4.4f, [] { Turn(page + 1); });
        kind = Icon(Pictures::Glyph("runs"), "Runs shown: All runs", -20, 4.4f, [] {
            if (!kinds) return;
            if (eventKind) eventKind->gameObject->active = hasEvent;
            Windows::Open(kinds);
        });
        own = Icon(PNG_SPRITE(attempts), "Attempts: your best runs on this map, and every one you failed, quit or restarted. Only you see those, unless you make one public on the website", -27, 4.4f, [] {
            attempts = !attempts;
            Turn(1);
        });
        // Between the header, which ends at about 32, and the arrow to better scores
        askBox = RoundBox(around, {Left, 27.4f}, {7, 7});
        ask = Icon(Pictures::Glyph("ask"), "Ask for this map to be ranked", 27.4f, 5, SendRequest);
        HideRequest();
        up->gameObject->active = false;
        down->gameObject->active = false;
        BuildKinds();

        // What BeatLeader has no place for, under the button that hides HighSaber
        captor = Label(around, 3, {Right, 6}, {44, 8});
        captor->enableWordWrapping = false;
        // What each modifier adds to the pp on this map
        worth = Label(around, 2.5f, {Right, -4}, {40, 8});
        worth->enableWordWrapping = false;
        worth->enableAutoSizing = true;
        worth->fontSizeMin = 1.6f;
        worth->fontSizeMax = 2.5f;

        bar = Group(board->transform->Find("HeaderPanel"), "HighSaberBar");
        header = Label(bar, 4, {0, 0}, {80, 7});
        header->name = "HighSaberHeader";
        header->enableWordWrapping = false;
        link = BSML::Lite::CreateClickableImage(bar, Pictures::Glyph("link"), OpenWebsite, {38, 0}, {4, 4});
        link->set_defaultColor(Faded);
        link->set_highlightColor(Pointed);
        BSML::Lite::AddHoverHint(link, "Open this map on the website");
        signs.panel.Place(board->transform, false);
    }

    /// Hides or brings back what the game and other mods show in this place
    static void TakeOver(bool ours) {
        // The button to bring HighSaber back stays
        if (screen) screen->active = ours || (toggle && HasBoard());
        if (around) around->gameObject->active = ours;
        if (bar) bar->gameObject->active = ours;
        if (!ours) signs.panel.Close();
        // In BeatLeader's place, or beside it while BeatLeader is there
        for (auto image : {logo, spinner}) if (image) {
            image->rectTransform->anchoredPosition = ours ? Vector2{Left, 50} : Vector2{Right, 52};
            image->rectTransform->sizeDelta = ours ? Vector2{16, 16} : Vector2{13, 13};
        }
        if (toggle) BSML::Lite::SetButtonText(toggle, ours ? "Hide HighSaber" : "Show HighSaber");
        if (board->_scopeSegmentedControl) board->_scopeSegmentedControl->gameObject->active = !ours;
        if (!ours) {
            for (auto object : hidden) if (object) object->active = true;
            for (auto text : hiddenTexts) if (text) text->enabled = true;
            hidden.clear();
            hiddenTexts.clear();
            return;
        }
        auto hide = [](GameObject* object) {
            if (!object->activeSelf) return;
            object->active = false;
            hidden.emplace_back(object);
        };
        for (int i = 0; i < board->transform->childCount; i++) {
            auto child = board->transform->GetChild(i);
            auto called = static_cast<std::string>(child->name);
            if (child != screen->transform && !child->GetComponent<HMUI::ModalView*>() && (called.starts_with("BSML") || called.starts_with("ScoreSaber") || called.starts_with("BeatLeader") || called == "SettingsButton")) hide(child->gameObject);
        }
        auto panel = board->transform->Find("HeaderPanel");
        // BeatLeader puts its icons inside of the header's picture
        for (int i = 0; i < panel->childCount; i++) {
            auto part = panel->GetChild(i);
            if (part.unsafePtr() == static_cast<Transform*>(bar.unsafePtr())) continue;
            // BeatLeader's switch stands in the header, over whatever is there. HighSaber's own button brings it back
            if (part->GetComponentInChildren<UI::Toggle*>()) hide(part->gameObject);
            if (!part->GetComponent<HMUI::ImageView*>()) continue;
            for (int j = 0; j < part->childCount; j++) hide(part->GetChild(j)->gameObject);
        }
        for (auto text : panel->GetComponentsInChildren<TMPro::TextMeshProUGUI*>()) {
            if (text->transform->IsChildOf(bar) || !text->enabled) continue;
            text->enabled = false;
            hiddenTexts.emplace_back(text);
        }
    }

    MAKE_HOOK_MATCH(Refresh, &PlatformLeaderboardViewController::Refresh, void, PlatformLeaderboardViewController* self, bool showLoading, bool clear) {
        board = self;
        asked++;
        bool ours = Shown();
        if (!ours) Refresh(self, showLoading, clear);
        bool fresh = !screen;
        if (ours || HasBoard()) Build();
        if (fresh && screen) LoadPlayer();
        TakeOver(ours);
        if (!ours) return;
        Clean();
        SetHeader("");
        attempts = false;
        mine.reset();
        ShowPlayer();
        for (auto icon : {up, down}) icon->gameObject->active = false;
        HideRequest();
        ShowChoices();
        for (auto text : {captor, worth}) text->text = "";
        Say("Loading");
        // Waits until the player stays on a map
        Load(1, 0.25f);
        // BeatLeader can still finish showing its own a second after it was asked
        for (float wait : {0.2f, 1.2f, 2.5f}) BSML::MainThreadScheduler::ScheduleAfterTime(wait, [] { if (board && screen && board->isInViewControllerHierarchy && Shown()) TakeOver(true); });
    }

    MAKE_HOOK_MATCH(DidActivate, &PlatformLeaderboardViewController::DidActivate, void, PlatformLeaderboardViewController* self, bool first, bool added, bool enabling) {
        DidActivate(self, first, added, enabling);
        board = self;
        if (!screen) return;
        TakeOver(Shown());
        if (Shown()) LoadPlayer();
    }

    MAKE_HOOK_MATCH(DidDeactivate, &PlatformLeaderboardViewController::DidDeactivate, void, PlatformLeaderboardViewController* self, bool removed, bool disabling) {
        DidDeactivate(self, removed, disabling);
        asked++;
        Details::Hide();
        if (kinds) kinds->Hide();
        signs.panel.Close();
        if (screen) screen->active = false;
    }

    static LeaderboardTableCell* MakeCell(LeaderboardTableView* table) {
        // A kind of its own, so the cells of the game and of other mods stay as they are
        auto cell = Object::Instantiate<LeaderboardTableCell*>(table->_cellPrefab);
        cell->reuseIdentifier = "HighSaberCell";
        auto shift = [](TMPro::TextMeshProUGUI* text, float x, float wider, float size) {
            auto rect = text->rectTransform;
            rect->anchoredPosition = {rect->anchoredPosition.x + x, rect->anchoredPosition.y};
            rect->sizeDelta = {rect->sizeDelta.x + wider, rect->sizeDelta.y};
            text->enableAutoSizing = false;
            text->fontSize = size;
        };
        shift(cell->_rankText, 0.7f, 0, 4);
        shift(cell->_playerNameText, -0.5f, 24, 3);
        shift(cell->_scoreText, 4, 0, 2);
        cell->_playerNameText->richText = true;
        cell->_playerNameText->enableWordWrapping = false;
        // BeatLeader's places for the picture and the name after it
        auto called = cell->_playerNameText->rectTransform;
        called->anchoredPosition = {10.5f, called->anchoredPosition.y};
        auto picture = Pictures::Make(cell->transform, {-30.5f, 0}, 4.4f);

        auto pixel = BSML::Utilities::ImageResources::GetWhitePixel();
        auto background = BSML::Lite::CreateImage(cell->transform, pixel, {0, 0}, {80, 6});
        background->raycastTarget = false;
        background->transform->SetAsFirstSibling();
        auto line = BSML::Lite::CreateImage(cell->transform, pixel, {0, 0}, {80, 0.25f});
        line->raycastTarget = false;
        line->color = Line;
        // At the bottom, however high the rows are
        auto under = line->rectTransform;
        under->anchorMin = {0.5f, 0};
        under->anchorMax = {0.5f, 0};
        under->anchoredPosition = {0, 0.15f};
        auto press = BSML::Lite::CreateClickableImage(cell->transform, pixel, [cell] {
            if (auto found = cells.find(cell); found != cells.end() && found->second.score.id && board) Details::Show(board->transform, found->second.score, found->second.mine || attempts);
        }, {0, 0}, {80, 5.4f});
        press->set_defaultColor(Clear);
        press->set_highlightColor(Clear);
        auto light = [line = UnityW<HMUI::ImageView>(line)](bool on) mutable {
            if (!line) return;
            line->color = on ? HoveredLine : Line;
            line->rectTransform->sizeDelta = {80, on ? 0.6f : 0.25f};
        };
        press->onEnter = [light]() mutable { light(true); };
        press->onExit = [light]() mutable { light(false); };
        cells[cell] = {background, line, picture, {}, false};
        return cell;
    }

    MAKE_HOOK_MATCH(CellForIdx, &LeaderboardTableView::CellForIdx, UnityW<HMUI::TableCell>, LeaderboardTableView* self, HMUI::TableView* table, int row) {
        if (!Shown() || self != board->_leaderboardTableView.unsafePtr() || row >= static_cast<int>(rows.size())) return CellForIdx(self, table, row);
        UnityW<HMUI::TableCell> waiting = table->DequeueReusableCellForIdentifier("HighSaberCell");
        auto reused = waiting ? il2cpp_utils::try_cast<LeaderboardTableCell>(waiting.unsafePtr()).value_or(nullptr) : nullptr;
        auto cell = reused && cells.contains(reused) ? reused : MakeCell(self);
        auto data = self->_scores->get_Item(row);
        cell->rank = data->rank;
        cell->playerName = data->playerName;
        cell->score = data->score;
        cell->showFullCombo = false;
        cell->showSeparator = false;
        cell->specialScore = false;
        cell->_rankText->fontSize = data->rank >= 1000 ? 2 : data->rank >= 100 ? 3 : 4;
        auto& own = cells[cell];
        own.score = rows[row];
        own.mine = mine && mine->id == own.score.id;
        Pictures::Show(own.picture, own.score.playerId, own.score.picture, own.score.player);
        own.background->color = own.mine ? Own : Others;
        // A row that was pointed at may come back for another score
        own.line->color = Line;
        own.line->rectTransform->sizeDelta = {80, 0.25f};
        return UnityW<HMUI::TableCell>(cell);
    }

    static void Hook() {
        static bool done;
        if (std::exchange(done, true)) return;
        INSTALL_HOOK(logger, Refresh);
        INSTALL_HOOK(logger, DidActivate);
        INSTALL_HOOK(logger, DidDeactivate);
        INSTALL_HOOK(logger, CellForIdx);
    }

    // The last hook runs first, and HighSaber has to decide before other leaderboard mods do.
    // They hook while the game loads, so this waits for the main menu.
    MAKE_HOOK_MATCH(MenuOpened, &MainFlowCoordinator::DidActivate, void, MainFlowCoordinator* self, bool first, bool added, bool enabling) {
        Hook();
        MenuOpened(self, first, added, enabling);
    }

    void Install() {
        INSTALL_HOOK(logger, MenuOpened);
        Restart::OnRestart([] {
            asked++;
            rated.reset();
            board = nullptr;
            screen = nullptr;
            around = bar = nullptr;
            header = name = rank = status = captor = worth = level = nextLevel = nullptr;
            signs.Forget();
            toggle = nullptr;
            ask = nullptr;
            askBox = nullptr;
            logo = spinner = prestige = rankIcon = track = progress = nullptr;
            up = me = down = own = kind = link = nullptr;
            scopes = {};
            kinds = nullptr;
            eventKind = nullptr;
            gains = {};
            portrait = {};
            hidden.clear();
            hiddenTexts.clear();
            cells.clear();
            Details::Reset();
            Pictures::Reset();
        });
        Modifiers::OnChange(ShowModified);
        App::OnChange([] {
            if (!screen || !screen->activeInHierarchy || !Shown()) return;
            if (App::PostState().kind == Uploads::State::Sent) {
                LoadPlayer();
                Load(1, 0);
            } else ShowPlayer();
        });
    }
}
