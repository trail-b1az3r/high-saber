// HighSaber's leaderboard beside song select, through LeaderboardCore. The Quest mod's leaderboard, in BSML: quest/src/ui/leaderboard.cpp.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.ViewControllers;
using HighSaber.PC.Live;
using HighSaber.PC.Recording;
using HighSaber.PC.Server;
using HMUI;
using LeaderboardCore.Interfaces;
using LeaderboardCore.Managers;
using LeaderboardCore.Models;
using UnityEngine;
using Zenject;

namespace HighSaber.PC.UI {
    /// The leaderboard, and its panel above it: the map's stars, your place and the posting state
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
        private string _title = $"<color={Style.Accent}>High</color>Saber", _details = "", _player = "", _sends = "";
        private Sprite _portrait;
        private readonly Sprite[] _signs = new Sprite[4];
        [UIComponent("portrait")] private ImageView _portraitPicture;
        [UIComponent("sign-0")] private ImageView _sign0;
        [UIComponent("sign-1")] private ImageView _sign1;
        [UIComponent("sign-2")] private ImageView _sign2;
        [UIComponent("sign-3")] private ImageView _sign3;

        // ---- what the last play did to the pp and the ranks ----

        private static readonly string[] GainNames = Views.Shown(typeof(PanelView)).Where(n => n.Contains("Gain") || n.Contains("Arrow")).ToArray();
        [UIComponent("arrow-0")] private ImageView _arrow0;
        [UIComponent("arrow-1")] private ImageView _arrow1;
        [UIComponent("arrow-2")] private ImageView _arrow2;
        private List<Gain> _gains = new List<Gain>();
        [UIValue("has-gains")] public bool HasGains => _gains.Count > 0;
        [UIValue("no-gains")] public bool NoGains => _gains.Count == 0;
        [UIValue("gain-0")] public string Gain0 => GainNow(0);
        [UIValue("gained-0")] public string Gained0 => GainBy(0);
        [UIValue("has-gain-0")] public bool HasGain0 => _gains.Count > 0;
        [UIValue("has-arrow-0")] public bool HasArrow0 => _gains.Count > 0 && _gains[0].Way != 0;
        [UIValue("gain-1")] public string Gain1 => GainNow(1);
        [UIValue("gained-1")] public string Gained1 => GainBy(1);
        [UIValue("has-gain-1")] public bool HasGain1 => _gains.Count > 1;
        [UIValue("has-arrow-1")] public bool HasArrow1 => _gains.Count > 1 && _gains[1].Way != 0;
        [UIValue("gain-2")] public string Gain2 => GainNow(2);
        [UIValue("gained-2")] public string Gained2 => GainBy(2);
        [UIValue("has-gain-2")] public bool HasGain2 => _gains.Count > 2;
        [UIValue("has-arrow-2")] public bool HasArrow2 => _gains.Count > 2 && _gains[2].Way != 0;
        // Some space between one line and the next
        private string GainNow(int i) => i < _gains.Count ? (i > 0 ? "    " : "") + _gains[i].Now : "";
        private string GainBy(int i) => i < _gains.Count ? $"<color={ColorOf(_gains[i])}>{_gains[i].By}</color>" : "";
        private static string ColorOf(Gain gain) => gain.Way > 0 ? Style.Green : Style.Red;

        /// The arrows stay until the player picks another map
        public void ShowGains(string map) {
            var post = App.State;
            var change = post.Step == App.Step.Sent ? post.Score?.Change : null;
            _gains = change != null && string.Equals(post.Score.Map, map, StringComparison.OrdinalIgnoreCase) ? Format.Gains(change) : new List<Gain>();
            PutArrows();
            foreach (var name in GainNames) NotifyPropertyChanged(name);
        }

        private void PutArrows() {
            var arrows = new[] { _arrow0, _arrow1, _arrow2 };
            for (int i = 0; i < arrows.Length && i < _gains.Count; i++) {
                if (arrows[i] == null || _gains[i].Way == 0) continue;
                Textures.Put(arrows[i], Textures.Glyph(_gains[i].Way > 0 ? "rise" : "fall"));
                if (ColorUtility.TryParseHtmlString(ColorOf(_gains[i]), out var color)) arrows[i].color = color;
            }
        }

        [UIValue("title")] public string Title { get => _title; set { _title = value; NotifyPropertyChanged(); } }
        [UIValue("details")] public string Details { get => _details; set { _details = value; NotifyPropertyChanged(); } }
        [UIValue("player")] public string PlayerLine { get => _player; set { _player = value; NotifyPropertyChanged(); NotifyPropertyChanged(nameof(HasPlayer)); } }
        [UIValue("has-player")] public bool HasPlayer => _player.Length > 0;
        [UIValue("sends")] public string Sends { get => _sends; set { _sends = value; NotifyPropertyChanged(); } }
        private Sprite Portrait { set { _portrait = value; Textures.Put(_portraitPicture, value); NotifyPropertyChanged(nameof(HasPortrait)); } }
        [UIValue("has-portrait")] public bool HasPortrait => _portrait != null;

        [UIValue("has-sign-0")] public bool HasSign0 => _signs[0] != null;
        [UIValue("has-sign-1")] public bool HasSign1 => _signs[1] != null;
        [UIValue("has-sign-2")] public bool HasSign2 => _signs[2] != null;
        [UIValue("has-sign-3")] public bool HasSign3 => _signs[3] != null;

        [UIAction("#post-parse")]
        private void Built() {
            Textures.Put(_portraitPicture, _portrait);
            PutSigns();
            PutArrows();
        }

        private void PutSigns() {
            Textures.Put(_sign0, _signs[0]);
            Textures.Put(_sign1, _signs[1]);
            Textures.Put(_sign2, _signs[2]);
            Textures.Put(_sign3, _signs[3]);
        }

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) {
            base.DidActivate(firstActivation, addedToHierarchy, screenSystemEnabling);
            App.Changed += ShowPosting;
            ShowPosting();
        }

        protected override void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling) {
            App.Changed -= ShowPosting;
            base.DidDeactivate(removedFromHierarchy, screenSystemDisabling);
        }

        /// The send button and the line about posting
        private void ShowPosting() {
            Sends = Plugin.Config.Submit ? $"Send scores: <color={Style.Green}>on</color>" : $"Send scores: <color={Style.Red}>off</color>";
        }

        [UIAction("sends")]
        private void ToggleSends() {
            Plugin.Config.Submit = !Plugin.Config.Submit;
            Plugin.Config.Changed();
            App.NotifyChanged();
        }

        /// The map's stars, your place, and the signs of what the map asks for
        public void Show(Board board, Stars played) {
            if (board == null) return;
            var state = board.State switch {
                "ranked" => $"<color={Style.Ranked}>Ranked</color>",
                "rated" => "Rated, without pp",
                "pending" => "Waiting to be ranked",
                "unrequested" => "Not ranked yet",
                _ => "Unranked"
            };
            var stars = played.Value > 0 ? $" · {played.Value.ToString("0.00", CultureInfo.InvariantCulture)}★" + (played.Type.Length > 0 ? $" {played.Type}" : "")
                + (played.Modifiers.Length > 0 ? $" <color={Style.Modifiers}>{Format.Plain(played.Modifiers.Replace(',', ' '), 20)}</color>" : "") : "";
            Title = $"<color={Style.Accent}>High</color>Saber · {state}{stars}";
            var mine = board.Mine != null ? $"You: #{board.Mine.Rank} of {board.Total} · {Format.Accuracy(board.Mine.Accuracy)}" + (board.Mine.Pp > 0 ? $" · {Format.Pp(board.Mine.Pp)}" : "") : $"{board.Total} {(board.Total == 1 ? "player" : "players")}";
            var post = App.State;
            var posting = post.Step == App.Step.Sending ? " · Posting your score…" : post.Step == App.Step.Waiting ? " · " + Format.Plain(post.Message, 80)
                : post.Step == App.Step.Sent && post.Score?.Event != null ? $" · <color={Style.Green}>Event score posted</color>: {Format.EventNews(post.Score.Event)}" : "";
            Details = mine + (board.Event.Length > 0 ? $" · Event: {Format.Plain(board.Event, 30)}" : "") + posting;
            ShowSigns(played.Signs);
        }

        private void ShowSigns(IList<Sign> signs) {
            for (int i = 0; i < _signs.Length; i++) _signs[i] = i < signs.Count ? Textures.Asset("type_" + signs[i].Icon) : null;
            PutSigns();
            NotifyPropertyChanged(nameof(HasSign0)); NotifyPropertyChanged(nameof(HasSign1)); NotifyPropertyChanged(nameof(HasSign2)); NotifyPropertyChanged(nameof(HasSign3));
        }

        /// The header's player line: name, rank, pp and prestige
        public void ShowPlayer(Player player, Profile profile, Sprite picture) {
            Portrait = picture;
            if (player == null) { PlayerLine = ""; return; }
            var level = profile != null && profile.Id == player.Id ? $"   Level {profile.Level}" + (profile.Prestige > 0 ? $" · Prestige {profile.Prestige}" : "") : "";
            PlayerLine = $"{Format.Plain(player.Name, 24)}   #{player.Rank}   {Format.Pp(player.Pp)}{level}";
        }

        public void ShowMessage(string message) {
            Title = $"<color={Style.Accent}>High</color>Saber";
            Details = message;
        }
    }

    [ViewDefinition("HighSaber.PC.Views.Board.bsml")]
    internal class BoardView : BSMLAutomaticViewController {
        private const int PageSize = 10;
        private BeatmapKey? _key;
        private PanelView _panel;
        [Inject] private readonly DetailsFlowCoordinator _details;

        private string _scope = "", _kind = "";
        private bool _attempts;
        private int _page = 1, _shown;
        private Board _last;
        private List<Score> _rows = new List<Score>();
        private string _status = "", _note = "";
        private Player _player;
        private Profile _profile;
        private Sprite _picture;
        private long _pictureOf = -1;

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
            _retries = 0;
            _panel?.ShowGains(MapName(key));
            // Not the scores of the map before while these load
            Clear();
            RefreshRows();
            Load();
        }

        /// A score that was just posted moves the board
        private void Reload() {
            if (App.State.Step != App.Step.Sent || !_key.HasValue) return;
            _panel?.ShowGains(MapName(_key.Value));
            Load();
        }

        private static string MapName(BeatmapKey key) => GameApi.MapHash(key) + GameApi.ModeName(key) + GameApi.DifficultyName(key);

        // ---- what the rows show ----

        [UIValue("status")] public string Status { get => _status; set { _status = value; NotifyPropertyChanged(); NotifyPropertyChanged(nameof(HasStatus)); } }
        /// Only while there are no rows: they need all the room
        [UIValue("has-status")] public bool HasStatus => _status.Length > 0 && _rows.Count == 0;
        /// Who captured the map, and what its modifiers give. In the place of the request button, so not together with it
        [UIValue("note")] public string Note => _note;
        [UIValue("has-note")] public bool HasNote => _note.Length > 0 && !CanRequest;
        [UIValue("can-up")] public bool CanUp => _page > 1;
        [UIValue("can-down")] public bool CanDown => _last != null && !_attempts && _page * PageSize < _last.Total;
        [UIValue("can-request")] public bool CanRequest => _last != null && !_attempts && _last.State == "unrequested" && !_last.Requested && Plugin.Config.Linked;
        [UIValue("request-text")] public string RequestText => "Ask for it to be ranked";
        [UIValue("page-text")] public string PageText => _attempts ? "Your attempts" : $"Page {_page}";
        [UIValue("tab-everyone")] public string TabEveryone => _scope.Length == 0 && !_attempts ? $"<color={Style.Accent}>Everyone</color>" : "Everyone";
        [UIValue("tab-friends")] public string TabFriends => _scope == "friends" && !_attempts ? $"<color={Style.Accent}>Friends</color>" : "Friends";
        [UIValue("tab-clan")] public string TabClan => _scope == "clan" && !_attempts ? $"<color={Style.Accent}>My clans</color>" : "My clans";
        [UIValue("tab-attempts")] public string TabAttempts => _attempts ? $"<color={Style.Accent}>Attempts</color>" : "Attempts";
        [UIValue("kind-text")] public string KindText => "Runs: " + KindName();

        private string KindName() => _kind switch {
            "nomods" => "no modifiers",
            "nopause" => "no pauses",
            "scpm" => "small + pro",
            "event" => "event",
            _ => "all",
        };

        [UIValue("row-0")] public string Row0 => RowText(0);
        [UIValue("row-1")] public string Row1 => RowText(1);
        [UIValue("row-2")] public string Row2 => RowText(2);
        [UIValue("row-3")] public string Row3 => RowText(3);
        [UIValue("row-4")] public string Row4 => RowText(4);
        [UIValue("row-5")] public string Row5 => RowText(5);
        [UIValue("row-6")] public string Row6 => RowText(6);
        [UIValue("row-7")] public string Row7 => RowText(7);
        [UIValue("row-8")] public string Row8 => RowText(8);
        [UIValue("row-9")] public string Row9 => RowText(9);
        /// Your own score, below the ten of the page
        [UIValue("row-10")] public string Row10 => RowText(10);
        [UIValue("has-0")] public bool Has0 => _rows.Count > 0;
        [UIValue("has-1")] public bool Has1 => _rows.Count > 1;
        [UIValue("has-2")] public bool Has2 => _rows.Count > 2;
        [UIValue("has-3")] public bool Has3 => _rows.Count > 3;
        [UIValue("has-4")] public bool Has4 => _rows.Count > 4;
        [UIValue("has-5")] public bool Has5 => _rows.Count > 5;
        [UIValue("has-6")] public bool Has6 => _rows.Count > 6;
        [UIValue("has-7")] public bool Has7 => _rows.Count > 7;
        [UIValue("has-8")] public bool Has8 => _rows.Count > 8;
        [UIValue("has-9")] public bool Has9 => _rows.Count > 9;
        [UIValue("has-10")] public bool Has10 => _rows.Count > 10;

        private string RowText(int i) => i < _rows.Count ? RowFor(_rows[i], _last, _attempts) : "";

        private static readonly string[] Names = Views.Shown(typeof(BoardView));

        /// Every value the layout shows is told it changed
        private void RefreshRows() {
            foreach (var name in Names) NotifyPropertyChanged(name);
        }

        /// One score, as a row: its place, clans, name, accuracy, pp and the mistakes or modifiers that go with it
        private static string RowFor(Score s, Board board, bool attempts) {
            if (attempts) {
                var result = s.Failed && s.Ending != "lower" ? $"<color={Style.Red}>{Format.Ending(s)}</color>" : $"<color={Style.Green}>Cleared</color>";
                return $"{result}<pos=30%>{Format.Accuracy(s.Accuracy)}<pos=46%>{Format.Marks(s)}<pos=78%><size=75%><color={Style.Dim}>{Format.Ago(s.SetAt, DateTimeOffset.UtcNow.ToUnixTimeSeconds())}</color></size>";
            }
            var clans = Format.Clans(s.Clans, 2);
            bool own = board != null && board.Mine != null && board.Mine.Id == s.Id;
            var name = Format.Plain(s.Player, 22);
            if (own) name = $"<color={Style.Accent}>{name}</color>";
            var pp = s.Pp > 0 ? Format.Pp(s.Pp) : $"<color={Style.Dim}>no pp</color>";
            var results = Results(s);
            return $"<color={Style.Dim}>#{s.Rank}</color><pos=9%>{clans}{name}<pos=56%>{Format.Accuracy(s.Accuracy)}<pos=70%>{pp}<pos=85%>{results}";
        }

        /// FC, or how many mistakes, then the modifiers
        private static string Results(Score s) {
            int mistakes = s.Misses + s.BadCuts + s.Bombs;
            var marks = Format.Marks(s);
            if (s.FullCombo || mistakes == 0) return marks;
            return $"<color={Style.Red}>{mistakes}x</color>" + (marks.Length == 0 ? "" : " " + marks);
        }

        // ---- the buttons ----

        [UIAction("everyone")] private void Everyone() { _scope = ""; _attempts = false; _page = 1; Load(); }
        [UIAction("friends")] private void Friends() { _scope = "friends"; _attempts = false; _page = 1; Load(); }
        [UIAction("clan")] private void Clan() { _scope = "clan"; _attempts = false; _page = 1; Load(); }
        [UIAction("attempts")] private void ShowAttempts() { _attempts = !_attempts; _page = 1; Load(); }
        [UIAction("kind")] private void NextKind() {
            _kind = _kind switch { "" => "nomods", "nomods" => "nopause", "nopause" => "scpm", "scpm" when _last?.Event.Length > 0 => "event", _ => "" };
            _page = 1;
            Load();
        }
        [UIAction("up")] private void Up() { if (_page > 1) { _page--; Load(); } }
        [UIAction("down")] private void Down() { if (CanDown) { _page++; Load(); } }

        [UIAction("pick-0")] private void Pick0() => Pick(0);
        [UIAction("pick-1")] private void Pick1() => Pick(1);
        [UIAction("pick-2")] private void Pick2() => Pick(2);
        [UIAction("pick-3")] private void Pick3() => Pick(3);
        [UIAction("pick-4")] private void Pick4() => Pick(4);
        [UIAction("pick-5")] private void Pick5() => Pick(5);
        [UIAction("pick-6")] private void Pick6() => Pick(6);
        [UIAction("pick-7")] private void Pick7() => Pick(7);
        [UIAction("pick-8")] private void Pick8() => Pick(8);
        [UIAction("pick-9")] private void Pick9() => Pick(9);
        [UIAction("pick-10")] private void Pick10() => Pick(10);

        /// Opens the score: its replay, its pentagram and Ayva
        private void Pick(int i) {
            if (i >= _rows.Count) return;
            var score = _rows[i];
            bool mine = _attempts || (_last?.Mine != null && _last.Mine.Id == score.Id);
            _details.Show(score, mine);
        }

        [UIAction("request")]
        private async void Request() {
            if (!_key.HasValue || !CanRequest) return;
            var answer = await Client.RequestRanking(ServerLink.Current, GameApi.MapHash(_key.Value));
            _panel?.ShowMessage(answer.HasValue ? $"Asked. {answer.Value} {(answer.Value == 1 ? "player wants" : "players want")} this map ranked." : Format.Plain(answer.Error, 120));
            if (answer.HasValue && _last != null) _last.Requested = true;
            RefreshRows();
        }

        // ---- loading ----

        private async void Load() {
            if (!_key.HasValue) return;
            var key = _key.Value;
            int mine = ++_shown;
            // Everybody's scores and replays are open to all. These are the player's own.
            if (!Plugin.Config.Linked && (_attempts || _scope.Length > 0)) {
                Clear();
                Status = $"To see {(_attempts ? "your attempts" : _scope == "friends" ? "your friends' scores" : "your clans' scores")}, press HighSaber in the main menu and link this game.";
                RefreshRows();
                _panel?.ShowMessage("This game isn't linked yet.");
                return;
            }
            var server = ServerLink.Current;
            var hash = GameApi.MapHash(key);
            var mode = GameApi.ModeName(key);
            var difficulty = GameApi.DifficultyName(key);
            var modifiers = ModifierList.Scoring(Modifiers.Chosen());
            Status = $"<color={Style.Dim}>Loading…</color>";
            try {
                var answer = _attempts
                    ? await Client.GetAttempts(server, hash, mode, difficulty, _page, PageSize)
                    : await Client.GetBoard(server, hash, mode, difficulty, _page, PageSize, new BoardFilter { Kind = _kind, Scope = _scope }, modifiers);
                if (mine != _shown) return;
                if (!answer.HasValue) {
                    Clear();
                    Status = $"<color={Style.Accent}>{Format.Plain(answer.Error, 120)}</color>";
                    _panel?.ShowMessage(Format.Plain(answer.Error, 120));
                } else {
                    _last = answer.Value;
                    // Without an event, the server gives everybody's best
                    if (_kind == "event" && !_attempts && _last.Event.Length == 0) _kind = "";
                    ShowBoard(_last);
                    _panel?.Show(_last, _last.Played);
                    // Rated in the background: look again in a few seconds
                    if (!_attempts && _last.State == "pending" && _page == 1 && _retries++ < 10) ScheduleRetry(key);
                }
                // Not after the player's name and picture: those take longer
                RefreshRows();
                await LoadPlayer(server, mine);
            } catch (Exception e) {
                Plugin.Log.Error(e);
                if (mine == _shown) Status = $"<color={Style.Accent}>The leaderboard couldn't be loaded.</color>";
            }
        }

        private void Clear() {
            _last = null;
            _rows = new List<Score>();
            _note = "";
        }

        private void ShowBoard(Board board) {
            _rows = new List<Score>(board.Scores);
            // Your own score stays in sight on every page, above or below the others
            if (!_attempts && board.Mine != null && _rows.All(s => s.Id != board.Mine.Id)) {
                if (board.Mine.Rank < (_rows.Count > 0 ? _rows[0].Rank : int.MaxValue)) _rows.Insert(0, board.Mine);
                else _rows.Add(board.Mine);
            }
            _note = board.Captor != null ? $"<color={Style.Dim}>Captured by</color> {Format.Clans(new[] { board.Captor.Tag }, 1)}{Format.Plain(board.Captor.Name, 22)}" : "";
            if (!_attempts && board.Modifiers.Count > 0) _note += (_note.Length > 0 ? "\n" : "") + Format.Modifiers(board.Modifiers);
            Status = _rows.Count == 0
                ? (_attempts ? $"<color={Style.Dim}>You haven't played this yet.</color>" : $"<color={Style.Dim}>Nobody has played this yet. Be the first.</color>")
                : "";
        }

        private int _retries;

        /// The map is rated in the background: ask again in a few seconds, as long as the player is still on it
        private async void ScheduleRetry(BeatmapKey key) {
            int ask = _shown;
            await System.Threading.Tasks.Task.Delay(3000);
            if (ask == _shown && _key.HasValue && _key.Value.Equals(key)) Load();
        }

        /// The player and their picture, once for each link
        private async System.Threading.Tasks.Task LoadPlayer(ServerLink server, int mine) {
            if (!server.Linked) return;
            var me = await Client.GetMe(server);
            if (mine != _shown || !me.HasValue) return;
            _player = me.Value;
            var profile = await Client.GetProfile(server, _player.Id);
            if (profile.HasValue) _profile = profile.Value;
            if (_pictureOf != _player.Picture) {
                _pictureOf = _player.Picture;
                var picture = await Client.GetPicture(server, _player.Id, _player.Picture);
                _picture = picture.HasValue ? Textures.FromBytes(picture.Value) : null;
            }
            _panel?.ShowPlayer(_player, _profile, _picture);
        }
    }
}
