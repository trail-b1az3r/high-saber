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
#include "HMUI/IconSegmentedControl.hpp"
#include "HMUI/ImageView.hpp"
#include "HMUI/Screen.hpp"
#include "HMUI/TableView.hpp"
#include "HMUI/ViewController.hpp"
#include "System/Collections/Generic/List_1.hpp"
#include "TMPro/TextAlignmentOptions.hpp"
#include "UnityEngine/Object.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/Time.hpp"
#include "UnityEngine/Vector3.hpp"
#include "UnityEngine/UI/Button.hpp"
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
#include "ui/details.hpp"
#include "ui/format.hpp"
#include "ui/pictures.hpp"
#include "ui/signs.hpp"

using namespace GlobalNamespace;
using namespace UnityEngine;

namespace HighSaber::Leaderboard {
    static constexpr int PageSize = 10;
    /// The middle of HighSaber's own column. BeatLeader's picture ends at 188 and ScoreSaber's banner before that; the screen ends at 240.
    static constexpr float Right = 215;
    static Color const Own{0.75f, 0.55f, 1, 0.28f}, Others{0.13f, 0.1f, 0.26f, 0.35f}, Hovered{0.75f, 0.55f, 1, 0.35f}, Clear{1, 1, 1, 0};

    static UnityW<PlatformLeaderboardViewController> board;
    static UnityW<GameObject> screen;
    static SignRow signs;
    static UnityW<TMPro::TextMeshProUGUI> header, name, rank, status, captor, worth;
    static UnityW<UI::Button> toggle, request, scope, kind;
    static UnityW<HMUI::ImageView> logo, spinner;
    static UnityW<BSML::ClickableImage> up, me, down, own;
    static Pictures::Place portrait;
    /// What other leaderboard mods put here, hidden while HighSaber shows
    static std::vector<UnityW<GameObject>> hidden;
    static std::vector<UnityW<Behaviour>> hiddenTexts;

    struct Cell { UnityW<HMUI::ImageView> background; Pictures::Place picture; Score score; bool mine; };
    static std::unordered_map<LeaderboardTableCell*, Cell> cells;
    static std::vector<Score> rows;
    static std::optional<Score> mine;
    static std::optional<Player> player;
    static int page = 1, asked;
    /// The board shows the player's own runs instead of everybody's best
    static bool attempts;

    /// What the two buttons under the request go through. They stay as they are from map to map
    struct Choice { char const* value; char const* says; };
    static constexpr std::array<Choice, 3> Scopes{{{"", "Everyone"}, {"friends", "Friends"}, {"clan", "My clans"}}};
    static constexpr std::array<Choice, 4> Kinds{{{"", "All runs"}, {"nomods", "No modifiers"}, {"nopause", "No pauses"}, {"scpm", "Small notes + pro"}}};
    static size_t chosenScope, chosenKind;

    static bool Others_Installed() {
        static bool const installed = App::HasMod("bl") || App::HasMod("BeatLeader") || App::HasMod("ScoreSaber");
        return installed;
    }
    static bool IsCustom() { return board && !MapHash(board->_beatmapKey).empty(); }
    static bool Shown() { return IsCustom() && (getConfig().ShowPanel.GetValue() || !Others_Installed()); }

    static void Clean() {
        rows.clear();
        board->_scores->Clear();
        auto table = board->_leaderboardTableView;
        table->_scores = board->_scores;
        table->_tableView->SetDataSource(table.cast<HMUI::TableView::IDataSource>(), true);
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
        logo->transform->localScale = {1 - turned, 1 - turned, 1};
        spinner->transform->localScale = {turned, turned, 1};
        spinner->gameObject->active = turned > 0;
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

    static void SetHeader(std::string const& text, std::vector<Sign> const& of = {}) {
        header->text = text;
        signs.Show(header.unsafePtr(), of, 4.6f);
    }

    static std::string Unranked(Board const& data) {
        if (data.state == "pending") return "Rating this map…";
        if (data.state == "unranked") return "This map can't be ranked";
        if (data.request == "approved") return "Approved: ranked with the next monthly batch";
        if (data.request == "declined") return "Not ranked: the request was declined";
        if (data.requests > 0) return fmt::format("Not ranked yet. {} for it", data.requests == 1 ? "1 player asked" : fmt::format("{} players asked", data.requests));
        return "Not ranked yet";
    }

    static void ShowRequest(Board const& data) {
        // Always there, so nobody has to look for it. Maps a rank admin or the owner looks at are rated without a request
        bool open = data.state == "unrequested" && data.request != "declined" && data.request != "approved" && !data.requested;
        request->gameObject->active = true;
        request->interactable = open;
        BSML::Lite::SetButtonText(request, open ? "Request ranking" : data.state == "ranked" ? "Ranked" : data.state == "pending" ? "Being rated" : data.state == "unranked" ? "Can't be ranked"
            : data.request == "declined" ? "Declined" : data.request == "approved" ? "Approved" : "Requested");
    }

    static void SendRequest() {
        if (!board || !request) return;
        request->interactable = false;
        BSML::Lite::SetButtonText(request, "Requesting…");
        App::Async<Answer<int>>([server = App::CurrentServer(), hash = MapHash(board->_beatmapKey)] { return RequestRanking(server, hash); }, [ask = asked](Answer<int>& answer) {
            if (ask != asked || !request || !Shown()) return;
            if (answer.value) {
                Board now;
                now.state = "unrequested";
                now.request = "open";
                now.requests = *answer.value;
                now.requested = true;
                SetHeader(Unranked(now));
                ShowRequest(now);
                return;
            }
            BSML::Lite::SetButtonText(request, "Request ranking");
            request->interactable = true;
            status->text = "<color=#FF8B7A>" + Format::Plain(answer.error, 120) + "</color>";
        });
    }

    static void ShowChoices(bool shown) {
        for (auto button : {scope, kind}) if (button) button->gameObject->active = shown;
        if (!shown || !scope || !kind) return;
        BSML::Lite::SetButtonText(scope, Scopes[chosenScope].says);
        BSML::Lite::SetButtonText(kind, Kinds[chosenKind].says);
    }
    static bool Filtered() { return chosenScope || chosenKind; }

    static void ShowRows(bool more) {
        up->gameObject->active = page > 1;
        down->gameObject->active = more;
        own->gameObject->active = true;
        own->set_defaultColor(attempts ? Color{0.75f, 0.55f, 1, 1} : Color{1, 1, 1, 0.7f});
        if (rows.empty()) Say(attempts ? "You haven't played this yet." : Filtered() ? "No scores like that here." : "Nobody has played this yet. Be the first.");
        else {
            board->_loadingControl->Hide();
            board->_hasScoresData = true;
        }
        auto table = board->_leaderboardTableView;
        table->_rowHeight = rows.size() > PageSize ? 5.5f : 6;
        table->_specialScorePos = -1;
        table->_scores = board->_scores;
        table->_tableView->SetDataSource(table.cast<HMUI::TableView::IDataSource>(), true);
    }

    static void FillAttempts(Board const& data) {
        SetHeader("Attempts");
        request->gameObject->active = false;
        me->gameObject->active = false;
        ShowChoices(false);
        page = data.page;
        mine.reset();
        rows = data.scores;
        board->_scores->Clear();
        for (size_t i = 0; i < rows.size(); i++) {
            auto& s = rows[i];
            if (player && player->id == s.playerId) s.picture = player->picture;
            auto text = fmt::format("{}<pos=40%>{}   {}   <size=80%><color=#B0A8D6>{}</color></size>", s.failed ? "<color=#FF8B7A>" + Format::Ending(s) + "</color>" : "<color=#5FD38A>Cleared</color>", Format::Accuracy(s.accuracy), Format::Marks(s), Format::Ago(s.setAt));
            board->_scores->Add(LeaderboardTableView::ScoreData::New_ctor(s.baseScore, text, (page - 1) * data.pageSize + static_cast<int>(i) + 1, false));
        }
        ShowRows(page * data.pageSize < data.total);
    }

    static void Fill(Board const& data, int tries) {
        if (data.state == "ranked") SetHeader(fmt::format("<size=115%><b>{}</b></size>     {}", Format::StarRating(data.stars.stars), Format::Triangle(data.stars)), data.stars.signs);
        else SetHeader(Unranked(data));
        ShowRequest(data);
        ShowChoices(true);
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
            auto text = fmt::format("{}{}<pos=40%>{}   {} <size=80%>{}</size>", s.clans.empty() ? "" : "<size=75%>" + Format::Clans(s.clans, 1) + "</size>", Format::Plain(s.player, s.clans.empty() ? 18 : 14), s.pp > 0 ? Format::Pp(s.pp) : "<color=#B0A8D6>no pp</color>", Format::Accuracy(s.accuracy), Format::Marks(s));
            board->_scores->Add(LeaderboardTableView::ScoreData::New_ctor(s.baseScore, text, s.rank, false));
        }
        me->gameObject->active = mine.has_value();
        ShowRows(page * data.pageSize < data.total);
        if (data.state == "pending" && tries < 10) {
            int ask = asked;
            BSML::MainThreadScheduler::ScheduleAfterTime(3, [=] { if (ask == asked && Shown()) Load(page, 0); });
        }
    }

    static void Load(int wanted, float wait) {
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
        if (!server.Linked()) {
            SetHeader("HighSaber");
            Say("To see and post scores, go back to the main menu, press HighSaber on the left, and link this headset.");
            return;
        }
        BSML::MainThreadScheduler::ScheduleAfterTime(wait, [=, tries = tries] {
            if (ask != asked) return;
            App::Async<Answer<Board>>([=, attempts = attempts, view = BoardView{Kinds[chosenKind].value, Scopes[chosenScope].value}] { return attempts ? GetAttempts(server, hash, mode, difficulty, wanted, PageSize) : GetBoard(server, hash, mode, difficulty, wanted, PageSize, view); }, [=](Answer<Board>& answer) {
                if (ask != asked || !Shown() || !screen) return;
                if (answer.value && attempts) FillAttempts(*answer.value);
                else if (answer.value) Fill(*answer.value, tries);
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

    static void ShowPlayer() {
        if (!name) return;
        name->text = player ? Format::Plain(player->name, 24) : "";
        rank->text = player ? fmt::format("<color=#B0A8D6>#</color>{}     {}", player->rank, Format::Pp(player->pp)) : "";
        portrait.image->gameObject->active = player.has_value();
        if (player) Pictures::Show(portrait, player->id, player->picture, player->name);
        Animate();
        auto const& post = App::PostState();
        using Kind = Uploads::State::Kind;
        switch (post.kind) {
            case Kind::Idle: status->text = App::Sends() ? "" : "<color=#FFB454>Your scores aren't sent. Turn that on under the play button</color>"; break;
            case Kind::Sending: status->text = "<color=#C08BFF>" + post.message + "…</color>"; break;
            case Kind::Sent: status->text = post.score->failed ? "<color=#5FD38A>Attempt saved</color>" : post.score->pp > 0 ? fmt::format("<color=#5FD38A>Score posted</color>   {}", Format::Pp(post.score->pp)) : "<color=#5FD38A>Score posted</color>"; break;
            case Kind::Refused: status->text = "<color=#FF8B7A>Not posted: " + Format::Plain(post.message, 120) + "</color>"; break;
            case Kind::Waiting: status->text = "<color=#FFB454>" + Format::Plain(post.message, 140) + "</color>"; break;
        }
    }

    static void LoadPlayer() {
        static std::string whose;
        auto server = App::CurrentServer();
        if (std::exchange(whose, server.token) != server.token) player.reset();
        ShowPlayer();
        if (!server.Linked()) return;
        App::Async<Answer<Player>>([=] { return GetMe(server); }, [token = server.token](Answer<Player>& answer) {
            if (token != App::CurrentServer().token) return;
            if (answer.value) player = answer.value;
            ShowPlayer();
        });
    }

    static TMPro::TextMeshProUGUI* Label(Transform* parent, float size, Vector2 at, Vector2 room) {
        auto text = BSML::Lite::CreateText(parent, "", TMPro::FontStyles::Normal, size, at, room);
        text->alignment = TMPro::TextAlignmentOptions::Center;
        text->richText = true;
        text->raycastTarget = false;
        return text;
    }

    static BSML::ClickableImage* Icon(Sprite* sprite, char const* says, float y, std::function<void()> press) {
        auto icon = BSML::Lite::CreateClickableImage(screen->transform, sprite, press, {Right - 19, y}, {5, 5});
        icon->set_defaultColor({1, 1, 1, 0.7f});
        icon->set_highlightColor({0.75f, 0.55f, 1, 1});
        BSML::Lite::AddHoverHint(icon, says);
        return icon;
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
        portrait = Pictures::Make(screen->transform, {Right - 18.5f, 38.5f}, 9);
        name = Label(screen->transform, 5, {Right + 5.5f, 41}, {37, 6});
        // Long names get smaller instead of running over the picture
        name->enableWordWrapping = false;
        name->enableAutoSizing = true;
        name->fontSizeMin = 2.4f;
        name->fontSizeMax = 5;
        rank = Label(screen->transform, 3.6f, {Right + 5.5f, 35.5f}, {37, 5});
        status = Label(screen->transform, 3, {Right, 15}, {46, 11});
        status->enableWordWrapping = true;
        if (Others_Installed()) {
            toggle = BSML::Lite::CreateUIButton(screen->transform, "", [] {
                if (!board) return;
                getConfig().ShowPanel.SetValue(!getConfig().ShowPanel.GetValue());
                asked++;
                Clean();
                board->Refresh(true, true);
            });
            toggle->name = "HighSaberToggle";
            auto rect = toggle->GetComponent<RectTransform*>();
            rect->anchorMin = {0.5f, 0.5f};
            rect->anchorMax = {0.5f, 0.5f};
            rect->pivot = {0.5f, 0.5f};
            rect->sizeDelta = {36, 8};
            rect->anchoredPosition = {Right, 27};
        }
        request = BSML::Lite::CreateUIButton(screen->transform, "Request ranking", SendRequest);
        request->name = "HighSaberRequest";
        auto place = request->GetComponent<RectTransform*>();
        place->anchorMin = {0.5f, 0.5f};
        place->anchorMax = {0.5f, 0.5f};
        place->pivot = {0.5f, 0.5f};
        place->sizeDelta = {34, 8};
        // Beside the arrows
        place->anchoredPosition = {Right + 4, 2};
        BSML::Lite::AddHoverHint(request, "Ask for this map to be ranked. Rank admins decide, and approved maps are ranked once a month");
        request->gameObject->active = false;
        auto choice = [](float y, char const* hint, std::function<void()> press) {
            auto button = BSML::Lite::CreateUIButton(screen->transform, "", press);
            auto at = button->GetComponent<RectTransform*>();
            at->anchorMin = {0.5f, 0.5f};
            at->anchorMax = {0.5f, 0.5f};
            at->pivot = {0.5f, 0.5f};
            at->sizeDelta = {34, 7};
            at->anchoredPosition = {Right + 4, y};
            BSML::Lite::AddHoverHint(button, hint);
            button->gameObject->active = false;
            return button;
        };
        scope = choice(-7, "Whose scores to show", [] {
            chosenScope = (chosenScope + 1) % Scopes.size();
            Turn(1);
        });
        kind = choice(-15, "Which runs to show", [] {
            chosenKind = (chosenKind + 1) % Kinds.size();
            Turn(1);
        });
        captor = Label(screen->transform, 3, {Right + 4, -24}, {36, 8});
        captor->enableWordWrapping = false;
        // What each modifier adds to the pp on this map
        worth = Label(screen->transform, 2.5f, {Right + 4, -33}, {36, 8});
        worth->enableWordWrapping = true;
        up = Icon(PNG_SPRITE(up), "Better scores", 2, [] { Turn(page - 1); });
        me = Icon(board->_aroundPlayerLeaderboardIcon, "Your score", -10, [] { if (mine) Turn((mine->rank - 1) / PageSize + 1); });
        down = Icon(PNG_SPRITE(down), "More scores", -22, [] { Turn(page + 1); });
        own = Icon(PNG_SPRITE(attempts), "Attempts: every run of yours on this map, also the failed ones. Only you see those", -34, [] {
            attempts = !attempts;
            Turn(1);
        });
        for (auto icon : {up, me, down, own}) icon->gameObject->active = false;
        header = Label(board->transform->Find("HeaderPanel"), 3.6f, {0, 0}, {86, 6});
        header->name = "HighSaberHeader";
    }

    /// Hides or brings back what the game and other mods show in this place
    static void TakeOver(bool ours) {
        // The button to bring HighSaber back stays
        if (screen) screen->active = ours || (toggle && IsCustom());
        for (auto text : {name, rank, status, captor, worth}) if (text) text->gameObject->active = ours;
        if (portrait.image) portrait.image->gameObject->active = ours && player;
        if (!ours) for (auto icon : {up, me, down, own}) if (icon) icon->gameObject->active = false;
        if (!ours && request) request->gameObject->active = false;
        if (!ours) ShowChoices(false);
        if (header) header->gameObject->active = ours;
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
            if (!part->GetComponent<HMUI::ImageView*>()) continue;
            for (int j = 0; j < part->childCount; j++) hide(part->GetChild(j)->gameObject);
        }
        TMPro::TextMeshProUGUI* ownHeader = header;
        for (auto text : panel->GetComponentsInChildren<TMPro::TextMeshProUGUI*>()) {
            if (text == ownHeader || !text->enabled) continue;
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
        if (ours || IsCustom()) Build();
        if (fresh && screen) LoadPlayer();
        TakeOver(ours);
        if (!ours) return;
        Clean();
        SetHeader("");
        attempts = false;
        for (auto icon : {up, me, down, own}) icon->gameObject->active = false;
        request->gameObject->active = false;
        ShowChoices(false);
        for (auto text : {captor, worth}) text->text = "";
        Say("Loading");
        // Waits until the player stays on a map
        Load(1, 0.25f);
        // BeatLeader can still finish showing its own a second after it was asked
        BSML::MainThreadScheduler::ScheduleAfterTime(1.5f, [] { if (board && screen && board->isInViewControllerHierarchy && Shown()) TakeOver(true); });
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
        // The picture stands at the start of the name's own place, and the text begins after it
        auto picture = Pictures::Make(cell->_playerNameText->transform, {0, 0}, 4.6f);
        auto place = picture.image->rectTransform;
        place->anchorMin = {0, 0.5f};
        place->anchorMax = {0, 0.5f};
        place->pivot = {0, 0.5f};
        place->anchoredPosition = {0, 0};
        cell->_playerNameText->margin = {5.6f, 0, 0, 0};

        auto pixel = BSML::Utilities::ImageResources::GetWhitePixel();
        auto background = BSML::Lite::CreateImage(cell->transform, pixel, {0, 0}, {80, 5.4f});
        background->raycastTarget = false;
        background->transform->SetAsFirstSibling();
        auto press = BSML::Lite::CreateClickableImage(cell->transform, pixel, [cell] {
            if (auto found = cells.find(cell); found != cells.end() && found->second.score.id && board) Details::Show(board->transform, found->second.score, found->second.mine || attempts);
        }, {0, 0}, {80, 5.4f});
        press->set_defaultColor(Clear);
        press->set_highlightColor(Hovered);
        cells[cell] = {background, picture, {}, false};
        return cell;
    }

    MAKE_HOOK_MATCH(CellForIdx, &LeaderboardTableView::CellForIdx, UnityW<HMUI::TableCell>, LeaderboardTableView* self, HMUI::TableView* table, int row) {
        if (!Shown() || self != board->_leaderboardTableView.unsafePtr() || row >= static_cast<int>(rows.size())) return CellForIdx(self, table, row);
        auto reused = table->DequeueReusableCellForIdentifier("HighSaberCell").try_cast<LeaderboardTableCell>();
        auto cell = reused && *reused && cells.contains(reused->ptr()) ? reused->ptr() : MakeCell(self);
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
            board = nullptr;
            screen = nullptr;
            header = name = rank = status = captor = worth = nullptr;
            signs.Forget();
            toggle = request = scope = kind = nullptr;
            logo = spinner = nullptr;
            up = me = down = own = nullptr;
            portrait = {};
            hidden.clear();
            hiddenTexts.clear();
            cells.clear();
            Details::Reset();
            Pictures::Reset();
        });
        App::OnChange([] {
            if (!screen || !screen->activeInHierarchy || !Shown()) return;
            if (App::PostState().kind == Uploads::State::Sent) {
                LoadPlayer();
                Load(1, 0);
            } else ShowPlayer();
        });
    }
}
