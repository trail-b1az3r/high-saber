using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.ViewControllers;
using HighSaber.PC.Server;

namespace HighSaber.PC.UI {
    /// "HighSaber" in the main menu's mods: which server the scores go to. As quest/src/ui/linkmenu.cpp.
    [ViewDefinition("HighSaber.PC.Views.Link.bsml")]
    internal class LinkView : BSMLAutomaticViewController {
        private string _status = "", _code = "";
        private bool _buttons = true;
        private int _attempt;

        [UIValue("status")] public string Status { get => _status; set { _status = value; NotifyPropertyChanged(); } }
        [UIValue("code")] public string Code { get => _code; set { _code = value; NotifyPropertyChanged(); NotifyPropertyChanged(nameof(HasCode)); } }
        [UIValue("has-code")] public bool HasCode => _code.Length > 0;
        [UIValue("buttons")] public bool Buttons { get => _buttons; set { _buttons = value; NotifyPropertyChanged(); } }
        [UIValue("link-text")] public string LinkText => Plugin.Config.Linked ? "Link again" : "Link this game";

        [UIValue("secret")]
        public string Secret {
            get => "";
            set { if (!string.IsNullOrWhiteSpace(value)) UseSecret(value); }
        }

        [UIValue("address")]
        public string Address {
            get => Plugin.Config.Address;
            set {
                Plugin.Config.Address = (value ?? "").Trim();
                Plugin.Config.Changed();
                ShowState();
            }
        }

        [UIValue("submit")]
        public bool Submit {
            get => Plugin.Config.Submit;
            set { Plugin.Config.Submit = value; Plugin.Config.Changed(); }
        }

        [UIValue("show-panel")]
        public bool ShowPanel {
            get => Plugin.Config.ShowPanel;
            set { Plugin.Config.ShowPanel = value; Plugin.Config.Changed(); }
        }

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) {
            base.DidActivate(firstActivation, addedToHierarchy, screenSystemEnabling);
            _attempt++;
            App.Changed += ShowState;
            ShowState();
        }

        protected override void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling) {
            // Leaving the menu gives up the code
            _attempt++;
            App.Changed -= ShowState;
            base.DidDeactivate(removedFromHierarchy, screenSystemDisabling);
        }

        private void ShowState() {
            if (!Plugin.Config.Linked) Status = "Press Link this game, then type the code on the website.\n<size=80%><color=#B0A8D6>Without an address, the game links to highsaber.ing, or to HighSaber on this PC.</color></size>";
            else {
                var post = App.State;
                var waiting = post.Left > 0 ? $"\n{post.Left} {(post.Left == 1 ? "score is" : "scores are")} waiting to be posted" : "";
                var problem = post.Step == App.Step.Waiting || post.Step == App.Step.Refused ? $"\n<color=#FF8AF5>{Plain(post.Message, 200)}</color>" : "";
                Status = $"Linked as <b>{Plain(Plugin.Config.Name, 40)}</b>\n<size=80%><color=#B0A8D6>{Plain(ServerLink.Current.Address, 80)}{waiting}</color>{problem}</size>";
            }
            NotifyPropertyChanged(nameof(LinkText));
        }

        /// Text of others, without the tags TextMeshPro would follow
        internal static string Plain(string text, int longest) {
            text = (text ?? "").Replace("<", "‹").Replace(">", "›");
            return text.Length > longest ? text.Substring(0, longest) + "…" : text;
        }

        private void Fail(string why) {
            _attempt++;
            Code = "";
            Status = Plain(why, 300);
            Buttons = true;
        }

        private int Begin() {
            Buttons = false;
            Code = "";
            Status = "Connecting…";
            return ++_attempt;
        }

        /// Where HighSaber answers: the typed address, or highsaber.ing and then this PC
        private static async Task<(string address, string error)> Find(bool alsoThisPc) {
            var typed = Plugin.Config.Address;
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(typed)) {
                var address = ServerLink.NormalizeAddress(typed);
                if (address.Length == 0) return ("", "That address doesn't look right. It should be like highsaber.ing, 192.168.1.20, or a Tailscale name.");
                candidates.Add(address);
            } else {
                candidates.Add(PluginConfig.DefaultAddress);
                if (alsoThisPc) candidates.Add("http://localhost:7490");
            }
            foreach (var candidate in candidates) if (await Client.IsHighSaber(candidate)) return (candidate, "");
            return ("", "HighSaber didn't answer. Check the address, and that this PC is online.");
        }

        [UIAction("link")]
        private async void Link() {
            int mine = Begin();
            try {
                var (address, error) = await Find(true);
                if (mine != _attempt) return;
                if (address.Length == 0) { Fail(error); return; }
                var code = await Client.StartLink(address);
                if (mine != _attempt) return;
                if (!code.HasValue) { Fail(code.Error); return; }
                Status = address.StartsWith("https://")
                    ? $"Open <b>{Plain(address, 80)}</b> and sign in. Choose Link headset and type this code:"
                    : "Open <b>localhost:7490</b> on the PC that runs HighSaber, choose Link headset and type this code:";
                Code = code.Value.Code;
                Buttons = true;
                await Poll(mine, address, code.Value.Poll);
            } catch (Exception e) {
                Plugin.Log.Error(e);
                if (mine == _attempt) Fail("That didn't work. Try again.");
            }
        }

        private async Task Poll(int mine, string address, string poll) {
            int misses = 0;
            while (true) {
                await Task.Delay(2000);
                if (mine != _attempt || !isActiveAndEnabled) return;
                var answer = await Client.PollLink(address, poll);
                if (mine != _attempt) return;
                if (answer.HasValue && answer.Value.Linked) {
                    _attempt++;
                    Code = "";
                    Buttons = true;
                    App.SetLink(address, answer.Value.Token, answer.Value.Name);
                    ShowState();
                    return;
                }
                if (answer.Status == 404) { Fail("The code has expired. Press Link this game for a new one."); return; }
                misses = answer.HasValue ? 0 : misses + 1;
                if (misses > 5) { Fail(answer.Error); return; }
            }
        }

        private async void UseSecret(string secret) {
            int mine = Begin();
            try {
                // Not to this PC when the address is down: the secret is for the server it came from
                var (address, error) = await Find(false);
                if (mine != _attempt) return;
                if (address.Length == 0) { Fail(error); return; }
                var link = await Client.LinkWithSecret(address, secret);
                if (mine != _attempt) return;
                if (!link.HasValue || !link.Value.Linked) { Fail(link.Error.Length == 0 ? "That didn't work. Try again." : link.Error); return; }
                _attempt++;
                Buttons = true;
                App.SetLink(address, link.Value.Token, link.Value.Name);
                ShowState();
            } catch (Exception e) {
                Plugin.Log.Error(e);
                if (mine == _attempt) Fail("That didn't work. Try again.");
            }
        }
    }
}
