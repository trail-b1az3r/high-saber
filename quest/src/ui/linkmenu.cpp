#include "ui/linkmenu.hpp"

#include "HMUI/ViewController.hpp"
#include "TMPro/TextAlignmentOptions.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/TextAnchor.hpp"
#include "UnityEngine/UI/Button.hpp"
#include "UnityEngine/UI/HorizontalLayoutGroup.hpp"
#include "UnityEngine/UI/VerticalLayoutGroup.hpp"
#include "app.hpp"
#include "assets.hpp"
#include "bsml/shared/BSML-Lite.hpp"
#include "bsml/shared/BSML.hpp"
#include "bsml/shared/BSML/Components/Keyboard/Keyboard.hpp"
#include "bsml/shared/BSML/Components/ModalView.hpp"
#include "bsml/shared/BSML/MainThreadScheduler.hpp"
#include "config.hpp"
#include "main.hpp"
#include "restart.hpp"
#include "metacore/shared/events.hpp"
#include "metacore/shared/ui.hpp"
#include "ui/format.hpp"
#include "updates.hpp"

// From MetaCore 2.0.7 on, PNG_SPRITE looks for the pictures here
using namespace IncludedAssets;

/// "HighSaber" in the left menu: which PC the scores go to
namespace HighSaber::LinkMenu {
    static UnityW<HMUI::ViewController> view;
    static UnityW<TMPro::TextMeshProUGUI> status, code;
    static UnityW<UnityEngine::UI::Button> linkButton, secretButton, addressButton;
    static UnityW<BSML::ModalView> typing, typingSecret;
    static SafePtr<BSML::Keyboard> keyboard, secretKeyboard;
    static std::string typed;
    static int attempt;

    static void ShowState() {
        if (!view || !status) return;
        auto server = App::CurrentServer();
        auto const& post = App::PostState();
        if (!server.Linked()) status->text = "Start HighSaber on your PC, then press Link headset.\n<size=80%><color=#B0A8D6>Without an address, the PC is looked for on the same Wi-Fi. Over Tailscale, type its name or 100.x address.</color></size>";
        else status->text = fmt::format("Linked as <b>{}</b>\n<size=80%><color=#B0A8D6>{}{}</color></size>", Format::Plain(getConfig().Name.GetValue(), 40), Format::Plain(server.address, 80),
            post.left > 0 ? fmt::format("\n{} score{} waiting to be posted", post.left, post.left == 1 ? " is" : "s are") : "");
        if (!Updates::State().empty()) status->text = static_cast<std::string>(status->text) + "\n<size=80%><color=#FF8AF5>" + Format::Plain(Updates::State(), 200) + "</color></size>";
        BSML::Lite::SetButtonText(linkButton, server.Linked() ? "Link again" : "Link headset");
    }

    static void Allow(bool buttons) {
        linkButton->interactable = buttons;
        secretButton->interactable = buttons;
    }

    static void Fail(std::string const& why) {
        attempt++;
        code->text = "";
        status->text = Format::Plain(why, 300);
        Allow(true);
    }

    static void Poll(int mine, std::string const& address, bool found, std::string const& poll, int misses) {
        BSML::MainThreadScheduler::ScheduleAfterTime(2, [=] {
            // Leaving the menu gives up the code
            if (mine != attempt || !view) return;
            if (!view->isInViewControllerHierarchy) { attempt++; return; }
            App::Async<Answer<LinkState>>([=] { return PollLink(address, poll); }, [=](Answer<LinkState>& answer) {
                if (mine != attempt || !view) return;
                if (answer.value && answer.value->linked) {
                    attempt++;
                    code->text = "";
                    Allow(true);
                    App::SetServer(address, found);
                    App::SetLink(answer.value->token, answer.value->name);
                } else if (answer.status == 404) Fail("The code has expired. Press Link headset for a new one.");
                else if (!answer.value && misses >= 5) Fail(answer.error);
                else Poll(mine, address, found, poll, answer.value ? 0 : misses + 1);
            });
        });
    }

    struct Place { std::string address; bool found; std::string error; };

    /// Where HighSaber answers. Blocks.
    static Place Find(std::string const& typed, bool alsoNearby) {
        if (!typed.empty()) {
            auto candidates = Candidates(typed);
            if (candidates.empty()) return {"", false, "That address doesn't look right. It should be like 192.168.1.20, or a Tailscale name."};
            for (auto& candidate : candidates) if (IsHighSaber(candidate)) return {candidate, false, ""};
        }
        if (typed.empty() || alsoNearby)
            if (auto address = Discover(4000); !address.empty()) return {address, true, ""};
        return {"", false, typed.empty() ? "No PC with HighSaber was found. Start HighSaber on it, and check that both are on the same Wi-Fi. Or type the PC's address."
                                         : "HighSaber didn't answer at this address. Check that it runs there, and that this headset can reach it."};
    }

    static int Begin() {
        Allow(false);
        code->text = "";
        status->text = typed.empty() ? "Looking for your PC…" : "Connecting…";
        return ++attempt;
    }

    struct Started { std::string address; bool found; Answer<LinkCode> code; };

    static void Link() {
        int mine = Begin();
        App::Async<Started>([typed = typed]() -> Started {
            // At home the PC also answers while the address on the internet is down
            auto place = Find(typed, typed == DefaultAddress);
            if (place.address.empty()) return {"", false, {{}, place.error}};
            return {place.address, place.found, StartLink(place.address)};
        }, [mine](Started& started) {
            if (mine != attempt || !view) return;
            if (!started.code.value) return Fail(started.code.error);
            status->text = started.address.starts_with("https://")
                ? fmt::format("Open <b>{}</b> and sign in, or <b>localhost:7490</b> on the PC itself. Choose Link headset and type this code:", Format::Plain(started.address, 80))
                : "Open <b>localhost:7490</b> on that PC, choose Link headset and type this code:";
            code->text = started.code.value->code;
            Allow(true);
            Poll(mine, started.address, started.found, started.code.value->poll, 0);
        });
    }

    struct SignedIn { Place place; Answer<LinkState> link; };

    static void UseSecret(std::string const& secret) {
        if (secret.empty()) return;
        int mine = Begin();
        App::Async<SignedIn>([typed = typed, secret]() -> SignedIn {
            // Not to whatever else answers on the Wi-Fi when the address is down: it would learn the secret
            auto place = Find(typed, false);
            if (place.address.empty()) return {place, {{}, place.error}};
            return {place, LinkWithSecret(place.address, secret)};
        }, [mine](SignedIn& done) {
            if (mine != attempt || !view) return;
            if (!done.link.value || !done.link.value->linked) return Fail(done.link.error.empty() ? "That didn't work. Try again." : done.link.error);
            attempt++;
            Allow(true);
            App::SetServer(done.place.address, done.place.found);
            App::SetLink(done.link.value->token, done.link.value->name);
        });
    }

    static void ShowAddress() {
        BSML::Lite::SetButtonText(addressButton, typed.empty() ? "Address: look on the Wi-Fi" : "Address: " + Format::Plain(typed, 44));
    }

    /// The game's own keyboard has no colon, slash or dot
    static constexpr char const* AddressKeys =
        "[1] [2] [3] [4] [5] [6] [7] [8] [9] [0] [-]\n"
        "[q] [w] [e] [r] [t] [y] [u] [i] [o] [p] [:]\n"
        "[a] [s] [d] [f] [g] [h] [j] [k] [l] [/] [.]\n"
        "[z] [x] [c] [v] [b] [n] [m] [<--]/51\n"
        "[CLEAR]/25 [https://]/38 [:7490]/25 [ENTER]/51";

    /// Only what a secret is made of
    static constexpr char const* SecretKeys =
        "[2] [3] [4] [5] [6] [7] [8] [9]\n"
        "[Q] [W] [E] [R] [T] [Y] [U] [P]\n"
        "[A] [S] [D] [F] [G] [H] [J] [K]\n"
        "[Z] [X] [C] [V] [B] [N] [M]\n"
        "[<--]/25 [CLEAR]/31 [ENTER]/43";

    static void MakeKeyboard(UnityEngine::Transform* parent, char const* keys, float left, UnityW<BSML::ModalView>& window, SafePtr<BSML::Keyboard>& keyboard, std::function<void(std::string)> done) {
        auto modal = BSML::Lite::CreateModal(parent, {112, 62}, nullptr);
        window = modal;
        auto room = UnityEngine::GameObject::New_ctor("HighSaberKeyboard")->AddComponent<UnityEngine::RectTransform*>();
        room->SetParent(modal->transform, false);
        room->localScale = {1.4f, 1.4f, 1.4f};
        keyboard = BSML::Keyboard::construct(room, keys, true, left, -12);
        auto text = keyboard->keyboardText;
        text->rectTransform->sizeDelta = {74, 6};
        text->enableAutoSizing = true;
        text->fontSizeMin = 1.6f;
        text->fontSizeMax = 4;
        // It is placed for a text of fixed size
        keyboard->keyboardCursor->gameObject->active = false;
        keyboard->enterPressed = [&window, done](StringW value) {
            if (window) window->Hide();
            done(value ? static_cast<std::string>(value) : "");
        };
    }

    static void TypeAddress() {
        if (!typing || !keyboard) return;
        keyboard->keyboardText->text = typed;
        typing->Show();
    }

    static void TypeSecret() {
        if (!typingSecret || !secretKeyboard) return;
        secretKeyboard->keyboardText->text = "";
        typingSecret->Show();
    }

    static void Activated(HMUI::ViewController* self, bool first, bool, bool) {
        view = self;
        attempt++;
        if (first) {
            auto column = BSML::Lite::CreateVerticalLayoutGroup(self);
            column->childAlignment = UnityEngine::TextAnchor::MiddleCenter;
            column->childForceExpandHeight = false;
            column->spacing = 2;
            auto logo = BSML::Lite::CreateImage(column, PNG_SPRITE(logo));
            logo->preserveAspect = true;
            MetaCore::UI::SetLayoutSize(logo, 14, 14);
            auto text = [&](float size, float height) {
                auto made = BSML::Lite::CreateText(column, "", TMPro::FontStyles::Normal, size);
                made->alignment = TMPro::TextAlignmentOptions::Center;
                made->enableWordWrapping = true;
                MetaCore::UI::SetLayoutSize(made, 100, height);
                return made;
            };
            status = text(4, 17);
            code = text(11, 13);
            code->characterSpacing = 12;
            auto row = BSML::Lite::CreateHorizontalLayoutGroup(column);
            row->childAlignment = UnityEngine::TextAnchor::MiddleCenter;
            row->childForceExpandWidth = false;
            row->spacing = 3;
            linkButton = BSML::Lite::CreateUIButton(row, "Link headset", "PlayButton", Link);
            secretButton = BSML::Lite::CreateUIButton(row, "Use my secret", TypeSecret);
            BSML::Lite::AddHoverHint(secretButton, "On the HighSaber website, click your name and then Edit profile to see your secret");
            typed = getConfig().Found.GetValue() ? DefaultAddress : getConfig().Address.GetValue();
            addressButton = BSML::Lite::CreateUIButton(column, "", TypeAddress);
            ShowAddress();
            auto itself = BSML::Lite::CreateToggle(column, "Update by itself", getConfig().Updates.GetValue(), [](bool on) {
                getConfig().Updates.SetValue(on);
                if (on) Updates::Look();
            });
            BSML::Lite::AddHoverHint(itself, "New versions of HighSaber are installed while you play, and start with the next start of the game");
            // Only for who has a saber mod with presets
            App::Async<App::Sabers>([] { return App::FindSabers(""); }, [column = UnityW<UnityEngine::UI::VerticalLayoutGroup>(column)](App::Sabers& sabers) {
                if (!column || sabers.presets.empty()) return;
                static std::vector<std::string> names;
                auto& found = sabers.choice.left.empty() ? sabers.choice.right : sabers.choice.left;
                names = {found.empty() ? "Automatic (none found)" : "Automatic (" + found + ")", "Off"};
                for (auto& preset : sabers.presets) if (names.back() != preset.name) names.push_back(preset.name);
                std::vector<std::string_view> values(names.begin(), names.end());
                auto now = getConfig().Sabers.GetValue();
                auto dropdown = BSML::Lite::CreateDropdown(column, "ReeSabers preset in replays", now.empty() ? names.front() : now == SabersOff ? "Off" : now, std::span<std::string_view>(values), [](StringW value) {
                    auto chosen = static_cast<std::string>(value);
                    getConfig().Sabers.SetValue(chosen == names.front() ? "" : chosen == "Off" ? SabersOff : chosen);
                });
                BSML::Lite::AddHoverHint(dropdown, found.empty() ? "HighSaber can't tell which preset you use. Choose it here, and your next replays show it on the website" : "Automatic takes the one your saber mod uses. Your next replays show it on the website");
            });
            // Keys are 6.5 wide: eleven and eight of them around the middle
            MakeKeyboard(self->transform, AddressKeys, 14.25f, typing, keyboard, [](std::string value) { typed = std::move(value); ShowAddress(); });
            MakeKeyboard(self->transform, SecretKeys, 24, typingSecret, secretKeyboard, UseSecret);
        }
        code->text = "";
        Allow(true);
        ShowState();
    }

    void Install() {
        BSML::Register::RegisterMainMenuViewControllerMethod("HighSaber", "HighSaber", "Link this headset to your HighSaber server", Activated);
        // While a code is up, the text belongs to it
        App::OnChange([] { if (code && code->text == "") ShowState(); });
        Restart::OnRestart([] { attempt++; view = nullptr; status = code = nullptr; linkButton = secretButton = addressButton = nullptr; typing = typingSecret = nullptr; });
    }
}
