using System;
using System.Globalization;
using System.Linq;
using System.Text;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.ViewControllers;
using HighSaber.PC.Recording;
using HighSaber.PC.Server;
using HMUI;
using LeaderboardCore.Interfaces;
using LeaderboardCore.Managers;
using LeaderboardCore.Models;
using Zenject;

namespace HighSaber.PC.UI {
    /// HighSaber's leaderboard beside song select, through LeaderboardCore. A short form of quest/src/ui/leaderboard.cpp.
    internal class HighSaberLeaderboard : CustomLeaderboard, IInitializable, IDisposable, INotifyLeaderboardSet {
        private readonly CustomLeaderboardManager _manager;
        private readonly PanelView _panel;
        private readonly BoardView _board;

        public HighSaberLeaderboard(CustomLeaderboardManager manager, PanelView panel, BoardView board) {
            _manager = manager;
            _panel = panel;
            _board = board;
        }

        protected override ViewController panelViewController => _panel;
        protected override ViewController leaderboardViewController => _board;

        // Songs of the game have leaderboards too, named after the song
        public override bool ShowForLevel(BeatmapKey? beatmapKey) => beatmapKey.HasValue && GameApi.MapHash(beatmapKey.Value).Length > 0;

        public void Initialize() {
            if (Plugin.Config.ShowPanel) _manager.Register(this);
        }

        public void Dispose() => _manager.Unregister(this);

        public void OnLeaderboardSet(BeatmapKey beatmapKey) => _board.Show(beatmapKey, _panel);
    }

    [ViewDefinition("HighSaber.PC.Views.Panel.bsml")]
    internal class PanelView : BSMLAutomaticViewController {
        private string _title = "<color=#FF8AF5>High</color>Saber", _details = "";

        [UIValue("title")] public string Title { get => _title; set { _title = value; NotifyPropertyChanged(); } }
        [UIValue("details")] public string Details { get => _details; set { _details = value; NotifyPropertyChanged(); } }

        public void Show(Board board) {
            if (board == null) return;
            var state = board.State switch {
                "ranked" => "<color=#6FE39A>Ranked</color>",
                "rated" => "Rated, without pp",
                "pending" => "Waiting to be ranked",
                "unrequested" => "Not ranked yet",
                _ => "Unranked"
            };
            var stars = board.Stars.Value > 0 ? $" · {board.Stars.Value.ToString("0.00", CultureInfo.InvariantCulture)}★" + (board.Stars.Type.Length > 0 ? $" {board.Stars.Type}" : "") : "";
            Title = $"<color=#FF8AF5>High</color>Saber · {state}{stars}";
            var mine = board.Mine != null ? $"You: #{board.Mine.Rank} of {board.Total} · {Percent(board.Mine.Accuracy)}" + (board.Mine.Pp > 0 ? $" · {Pp(board.Mine.Pp)}" : "") : $"{board.Total} {(board.Total == 1 ? "player" : "players")}";
            var post = App.State;
            var posting = post.Step switch {
                App.Step.Sending => " · Posting your score…",
                App.Step.Waiting => " · " + LinkView.Plain(post.Message, 80),
                _ => ""
            };
            Details = mine + (board.Event.Length > 0 ? $" · Event: {LinkView.Plain(board.Event, 30)}" : "") + posting;
        }

        public void ShowMessage(string message) {
            Title = "<color=#FF8AF5>High</color>Saber";
            Details = message;
        }

        internal static string Percent(double accuracy) => (accuracy * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%";
        internal static string Pp(double pp) => pp.ToString("0.##", CultureInfo.InvariantCulture) + "pp";
    }

    [ViewDefinition("HighSaber.PC.Views.Board.bsml")]
    internal class BoardView : BSMLAutomaticViewController {
        private const int PageSize = 10;
        private BeatmapKey? _key;
        private PanelView _panel;
        private string _scope = "";
        private int _page = 1, _shown;
        private Board _last;
        private string _rows = "";

        [UIValue("rows")] public string Rows { get => _rows; set { _rows = value; NotifyPropertyChanged(); } }
        [UIValue("can-up")] public bool CanUp => _page > 1;
        [UIValue("can-down")] public bool CanDown => _last != null && _page * PageSize < _last.Total;
        [UIValue("can-request")] public bool CanRequest => _last != null && _last.State == "unrequested" && !_last.Requested && Plugin.Config.Linked;
        [UIValue("request-text")] public string RequestText => "Ask for it to be ranked";

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) {
            base.DidActivate(firstActivation, addedToHierarchy, screenSystemEnabling);
            App.Changed += Reload;
        }

        protected override void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling) {
            App.Changed -= Reload;
            base.DidDeactivate(removedFromHierarchy, screenSystemDisabling);
        }

        public void Show(BeatmapKey key, PanelView panel) {
            _key = key;
            _panel = panel;
            _page = 1;
            Load();
        }

        /// A score that was just posted moves the board
        private void Reload() {
            if (App.State.Step == App.Step.Sent && _key.HasValue) Load();
        }

        private async void Load() {
            if (!_key.HasValue) return;
            var key = _key.Value;
            int mine = ++_shown;
            if (!Plugin.Config.Linked) {
                Rows = "";
                _panel?.ShowMessage("Press HighSaber in the main menu to link this game.");
                return;
            }
            Rows = "<color=#B0A8D6>Loading…</color>";
            try {
                var answer = await Client.GetBoard(ServerLink.Current, GameApi.MapHash(key), GameApi.ModeName(key), GameApi.DifficultyName(key), _page, PageSize, _scope);
                if (mine != _shown) return;
                if (!answer.HasValue) {
                    _last = null;
                    Rows = $"<color=#FF8AF5>{LinkView.Plain(answer.Error, 120)}</color>";
                    _panel?.ShowMessage(LinkView.Plain(answer.Error, 120));
                } else {
                    _last = answer.Value;
                    Rows = Format(_last);
                    _panel?.Show(_last);
                }
            } catch (Exception e) {
                Plugin.Log.Error(e);
                if (mine == _shown) Rows = "<color=#FF8AF5>The leaderboard couldn't be loaded.</color>";
            }
            NotifyPropertyChanged(nameof(CanUp));
            NotifyPropertyChanged(nameof(CanDown));
            NotifyPropertyChanged(nameof(CanRequest));
        }

        private static string Format(Board board) {
            if (board.Scores.Count == 0) return "<color=#B0A8D6>No scores yet. Be the first.</color>";
            var text = new StringBuilder();
            foreach (var s in board.Scores) {
                var clans = string.Concat(s.Clans.Take(3).Select(c => $"<color={c.Color}>[{LinkView.Plain(c.Tag, 6)}]</color> "));
                var own = board.Mine != null && board.Mine.Id == s.Id;
                var name = LinkView.Plain(s.Player, 22);
                if (own) name = $"<color=#FF8AF5>{name}</color>";
                var extras = s.Modifiers.Length > 0 ? $" <size=75%>{LinkView.Plain(s.Modifiers, 20)}</size>" : "";
                var pp = s.Pp > 0 ? $"  <color=#8CFFFF>{PanelView.Pp(s.Pp)}</color>" : "";
                text.AppendLine($"<color=#B0A8D6>#{s.Rank}</color>  {clans}{name}<pos=62%>{PanelView.Percent(s.Accuracy)}{pp}{extras}");
            }
            return text.ToString();
        }

        [UIAction("everyone")] private void Everyone() { _scope = ""; _page = 1; Load(); }
        [UIAction("friends")] private void Friends() { _scope = "friends"; _page = 1; Load(); }
        [UIAction("clan")] private void Clan() { _scope = "clan"; _page = 1; Load(); }
        [UIAction("up")] private void Up() { if (_page > 1) { _page--; Load(); } }
        [UIAction("down")] private void Down() { if (CanDown) { _page++; Load(); } }

        [UIAction("request")]
        private async void Request() {
            if (!_key.HasValue || !CanRequest) return;
            var answer = await Client.RequestRanking(ServerLink.Current, GameApi.MapHash(_key.Value));
            _panel?.ShowMessage(answer.HasValue ? $"Asked. {answer.Value} {(answer.Value == 1 ? "player wants" : "players want")} this map ranked." : LinkView.Plain(answer.Error, 120));
            if (answer.HasValue && _last != null) _last.Requested = true;
            NotifyPropertyChanged(nameof(CanRequest));
        }
    }
}
