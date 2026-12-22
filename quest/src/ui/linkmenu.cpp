#include "ui/linkmenu.hpp"

#include "HMUI/ViewController.hpp"
#include "TMPro/TextAlignmentOptions.hpp"
#include "UnityEngine/RectTransform.hpp"
#include "UnityEngine/TextAnchor.hpp"
#include "UnityEngine/UI/Button.hpp"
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
#include "metacore/shared/events.hpp"
#include "metacore/shared/ui.hpp"
#include "ui/format.hpp"

/// "HighSaber" in the left menu: which PC the scores go to
namespace HighSaber::LinkMenu {
    static UnityW<HMUI::ViewController> view;
    static UnityW<TMPro::TextMeshProUGUI> status, code;
    static UnityW<UnityEngine::UI::Button> linkButton, addressButton;
    static UnityW<BSML::ModalView> typing;
    static SafePtr<BSML::Keyboard> keyboard;
    static std::string typed;
    static int attempt;

    static void ShowState() {
        if (!view || !status) return;
        auto server = App::CurrentServer();
        auto const& post = App::PostState();
        if (!server.Linked()) status->text = "Start HighSaber on your PC, then press Link headset.\n<size=80%><color=#B0A8D6>Without an address, the PC is looked for on the same Wi-Fi. Over Tailscale, type its name or 100.x address.</color></size>";
        else status->text = fmt::format("Linked as <b>{}</b>\n<size=80%><color=#B0A8D6>{}{}</color></size>", Format::Plain(getConfig().Name.GetValue(), 40), Format::Plain(server.address, 80),
            post.left > 0 ? fmt::format("\n{} score{} waiting to be posted", post.left, post.left == 1 ? " is" : "s are") : "");
        BSML::Lite::SetButtonText(linkButton, server.Linked() ? "Link again" : "Link headset");
    }

    static void Fail(std::string const& why) {
        attempt++;
        code->text = "";
        status->text = Format::Plain(why, 300);
        linkButton->interactable = true;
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
                    linkButton->interactable = true;
                    App::SetServer(address, found);
                    App::SetLink(answer.value->token, answer.value->name);
                } else if (answer.status == 404) Fail("The code has expired. Press Link headset for a new one.");
                else if (!answer.value && misses >= 5) Fail(answer.error);
                else Poll(mine, address, found, poll, answer.value ? 0 : misses + 1);
            });
        });
    }

    struct Started { std::string address; bool found; Answer<LinkCode> code; };

    static void Link() {
        int mine = ++attempt;
        linkButton->interactable = false;
        code->text = "";
        status->text = typed.empty() ? "Looking for your PC…" : "Connecting…";
        App::Async<Started>([typed = typed]() -> Started {
            std::string address;
            if (!typed.empty()) {
                auto candidates = Candidates(typed);
                if (candidates.empty()) return {"", false, {{}, "That address doesn't look right. It should be like 192.168.1.20, or a Tailscale name."}};
                for (auto& candidate : candidates) if (address.empty() && IsHighSaber(candidate)) address = candidate;
            }
            // At home the PC also answers while the address on the internet is down
            bool found = address.empty() && (typed.empty() || typed == DefaultAddress);
            if (found) address = Discover(4000);
            if (address.empty()) return {"", false, {{}, typed.empty() ? "No PC with HighSaber was found. Start HighSaber on it, and check that both are on the same Wi-Fi. Or type the PC's address."
                                                               : "HighSaber didn't answer at this address. Check that it runs there, and that this headset can reach it."}};
            return {address, found, StartLink(address)};
        }, [mine](Started& started) {
            if (mine != attempt || !view) return;
            if (!started.code.value) return Fail(started.code.error);
            status->text = started.address.starts_with("https://")
                ? fmt::format("Open <b>{}</b> and sign in, or <b>localhost:7490</b> on the PC itself. Choose Link headset and type this code:", Format::Plain(started.address, 80))
                : "Open <b>localhost:7490</b> on that PC, choose Link headset and type this code:";
            code->text = started.code.value->code;
            linkButton->interactable = true;
            Poll(mine, started.address, started.found, started.code.value->poll, 0);
        });
    }

    static void ShowAddress() {
        BSML::Lite::SetButtonText(addressButton, typed.empty() ? "Address: look on the Wi-Fi" : "Address: " + Format::Plain(typed, 44));
    }

    /// The game's own keyboard has no colon, slash or dot
    static void MakeKeyboard(UnityEngine::Transform* parent) {
        static constexpr char const* Keys =
            "[1] [2] [3] [4] [5] [6] [7] [8] [9] [0] [-]\n"
            "[q] [w] [e] [r] [t] [y] [u] [i] [o] [p] [:]\n"
            "[a] [s] [d] [f] [g] [h] [j] [k] [l] [/] [.]\n"
            "[z] [x] [c] [v] [b] [n] [m] [<--]/51\n"
            "[CLEAR]/25 [https://]/38 [:7490]/25 [ENTER]/51";
        typing = BSML::Lite::CreateModal(parent, {112, 62}, nullptr);
        auto room = UnityEngine::GameObject::New_ctor("HighSaberKeyboard")->AddComponent<UnityEngine::RectTransform*>();
        room->SetParent(typing->transform, false);
        room->localScale = {1.4f, 1.4f, 1.4f};
        // Eleven keys of 6.5 around the middle
        keyboard = BSML::Keyboard::construct(room, Keys, true, 14.25f, -12);
        auto text = keyboard->keyboardText;
        text->rectTransform->sizeDelta = {74, 6};
        text->enableAutoSizing = true;
        text->fontSizeMin = 1.6f;
        text->fontSizeMax = 4;
        // It is placed for a text of fixed size
        keyboard->keyboardCursor->gameObject->active = false;
        keyboard->enterPressed = [](StringW value) {
            typed = value ? static_cast<std::string>(value) : "";
            ShowAddress();
            if (typing) typing->Hide();
        };
    }

    static void TypeAddress() {
        if (!typing || !keyboard) return;
        keyboard->keyboardText->text = typed;
        typing->Show();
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
            linkButton = BSML::Lite::CreateUIButton(column, "Link headset", "PlayButton", Link);
            typed = getConfig().Found.GetValue() ? DefaultAddress : getConfig().Address.GetValue();
            addressButton = BSML::Lite::CreateUIButton(column, "", TypeAddress);
            ShowAddress();
            MakeKeyboard(self->transform);
        }
        code->text = "";
        linkButton->interactable = true;
        ShowState();
    }

    void Install() {
        BSML::Register::RegisterMainMenuViewControllerMethod("HighSaber", "HighSaber", "Link this headset to your HighSaber server", Activated);
        // While a code is up, the text belongs to it
        App::OnChange([] { if (code && code->text == "") ShowState(); });
        MetaCore::Events::AddCallback(MetaCore::Events::SoftRestart, [] { attempt++; view = nullptr; status = code = nullptr; linkButton = addressButton = nullptr; typing = nullptr; });
    }
}
