// The window of one score: who it is, this run, its replay, its accuracy over the song, the stats page, friends, and Ayva's pages.
// As quest/src/ui/details.cpp. Presented as a flow coordinator like the link menu.
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.ViewControllers;
using HighSaber.PC.Recording;
using HighSaber.PC.Server;
using HMUI;
using IPA.Utilities;
using UnityEngine;
using Zenject;

namespace HighSaber.PC.UI {
    [ViewDefinition("HighSaber.PC.Views.Details.bsml")]
    internal class DetailsView : BSMLAutomaticViewController {
        private Score _score;
        private bool _mine, _coaching, _stats, _isFriend, _watchable, _coachable;
        private Profile _profile;
        private PlayedRun _run;
        private Coaching _coach;
        private int _page, _asked;
        private double _fcAccuracy, _fcPp;
        private string _title = "", _when = "", _result = "", _accuracy = "", _worth = "", _points = "", _counts = "", _standing = "", _level = "", _skills = "";
        private string _hands = "", _figures = "", _statsText = "", _hint = "", _chartNote = "", _coachTitle = "", _coachText = "", _friendText = "Add friend";
        private Sprite _portrait, _chart;
        /// What stands under the chart while nobody points at it
        private string _chartTitle = "";
        [UIComponent("chart-picture")] private ImageView _chartPicture;
        [UIComponent("portrait")] private ImageView _portraitPicture;
        private bool _canFriend = true;

        /// Set by the window that shows this view: closes it
        internal Action RequestClose;

        [UIValue("title")] public string Heading { get => _title; set { _title = value; Changed(); } }
        [UIValue("when")] public string When { get => _when; set { _when = value; Changed(); } }
        [UIValue("result")] public string Result { get => _result; set { _result = value; Changed(); } }
        [UIValue("accuracy")] public string Accuracy { get => _accuracy; set { _accuracy = value; Changed(); } }
        [UIValue("worth")] public string Worth { get => _worth; set { _worth = value; Changed(); } }
        [UIValue("points")] public string Points { get => _points; set { _points = value; Changed(); } }
        [UIValue("counts")] public string Counts { get => _counts; set { _counts = value; Changed(); } }
        [UIValue("standing")] public string Standing { get => _standing; set { _standing = value; Changed(); } }
        [UIValue("level")] public string Level { get => _level; set { _level = value; Changed(); } }
        [UIValue("skills")] public string Skills { get => _skills; set { _skills = value; Changed(); } }
        [UIValue("hands")] public string Hands { get => _hands; set { _hands = value; Changed(); } }
        [UIValue("figures")] public string Figures { get => _figures; set { _figures = value; Changed(); } }
        [UIValue("stats")] public string StatsText { get => _statsText; set { _statsText = value; Changed(); } }
        [UIValue("hint")] public string Hint { get => _hint; set { _hint = value; Changed(); } }
        [UIValue("chart-note")] public string ChartNote { get => _chartNote; set { _chartNote = value; Changed(); } }
        [UIValue("coach-title")] public string CoachTitle { get => _coachTitle; set { _coachTitle = value; Changed(); } }
        [UIValue("coach-text")] public string CoachText { get => _coachText; set { _coachText = value; Changed(); } }
        [UIValue("friend-text")] public string FriendText { get => _friendText; set { _friendText = value; Changed(); } }
        private Sprite Portrait { set { _portrait = value; Textures.Put(_portraitPicture, value); Changed(); } }
        private Sprite Chart { set { _chart = value; Textures.Put(_chartPicture, value); Changed(); } }
        [UIValue("has-portrait")] public bool HasPortrait => _portrait != null;
        [UIValue("has-chart")] public bool HasChart => _chart != null;
        [UIValue("coaching")] public bool IsCoaching => _coaching;
        [UIValue("not-coaching")] public bool NotCoaching => !_coaching;
        [UIValue("not-stats")] public bool NotStats => !_stats;
        [UIValue("has-stats")] public bool HasStats => _stats;
        [UIValue("is-mine")] public bool IsMine => _mine;
        [UIValue("can-replay")] public bool CanReplay => _watchable;
        [UIValue("can-coach")] public bool CanCoach => _coachable;
        [UIValue("can-stats")] public bool CanStats => _run?.Stats != null;
        [UIValue("can-friend")] public bool CanFriend => _canFriend;
        [UIValue("has-friend")] public bool HasFriend => _run != null && _run.IsFriend.HasValue;
        [UIValue("can-back")] public bool CanBack => _coaching && _page > 0;
        [UIValue("can-next")] public bool CanNext => _coaching && _page + 1 < Pages();
        [UIValue("stats-text")] public string StatsButton => _stats ? "Overview" : "More";

        private static readonly string[] Names = Views.Shown(typeof(DetailsView));

        /// Every value the layout shows is told it changed
        private void Changed() {
            foreach (var name in Names) NotifyPropertyChanged(name);
        }

        [UIAction("#post-parse")]
        private void Built() {
            Textures.Put(_portraitPicture, _portrait);
            Textures.Put(_chartPicture, _chart);
            if (_chartPicture == null) return;
            // Or it would be narrower than its place, and the pointer beside the time it shows
            _chartPicture.preserveAspect = false;
            _chartPicture.raycastTarget = true;
            _chartPicture.gameObject.AddComponent<ChartPointer>().Moved = PointAt;
        }

        /// Shows what the chart says there, and its title again when it is no longer pointed at
        private void PointAt(float? part) {
            if (_run == null || _chart == null) return;
            var moment = part.HasValue ? Draw.MomentAt(_run, part.Value) : null;
            var text = moment != null ? Format.Moment(moment) : _chartTitle;
            if (text == _chartNote) return;
            // Only this one: it changes with every move
            _chartNote = text;
            NotifyPropertyChanged(nameof(ChartNote));
        }

        /// The window of this score. `mine`: the player's own run, which can be coached.
        public void Show(Score score, bool mine) {
            int ask = ++_asked;
            _score = score;
            _mine = mine;
            _coaching = false;
            _stats = false;
            _coach = null;
            _run = null;
            _profile = null;
            _page = 0;
            _fcAccuracy = _fcPp = 0;
            _watchable = _coachable = false;
            Portrait = null;
            Chart = null;
            Heading = score.Failed ? (score.Ending == "lower" ? $"<color={Style.Green}>" : $"<color={Style.Red}>") + Format.Ending(score) + "</color>"
                : score.Rank > 0 ? $"<color={Style.Dim}>#{score.Rank}</color>  {Format.Plain(score.Player, 24)}" : Format.Plain(score.Player, 24);
            if (!score.Failed && score.Clans.Count > 0) Heading += "   <size=70%>" + Format.Clans(score.Clans) + "</size>";
            When = Format.Ago(score.SetAt, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Result = Format.Number(score.BaseScore);
            Accuracy = Format.Accuracy(score.Accuracy);
            Worth = Format.Pp(score.Pp);
            Points = score.Pp <= 0 ? "" : $"<color={Style.Dim}>{PpName}</color>    <color=#8CFFFF>Pass {score.PassPp:0.0}pp</color>    <color=#FF4DFF>Acc {score.AccPp:0.0}pp</color>    <color={Style.Red}>Tech {score.TechPp:0.0}pp</color>"
                + (score.StaminaPp > 0 || score.ReadingPp > 0 ? $"\n<color={Style.Amber}>Stamina {score.StaminaPp:0.0}pp</color>    <color={Style.Ranked}>Reading {score.ReadingPp:0.0}pp</color>" : "");
            string Count(int value, string name) => value > 0 ? $"<color={Style.Dim}>{name}</color> <color={Style.Red}>{value}</color>    " : "";
            var mistakes = score.FullCombo ? $"<color={Style.Green}>Full combo</color>" : Count(score.Misses, "Missed") + Count(score.BadCuts, "Bad cuts") + Count(score.Bombs, "Bombs hit") + Count(score.Walls, "Walls hit");
            Counts = $"{mistakes}\n<color={Style.Dim}>Max combo</color> {score.MaxCombo}    <color={Style.Dim}>Pauses</color> {score.Pauses}"
                + (score.PausePenalty > 0 ? $" <color={Style.Red}>(-{score.PausePenalty}% score)</color>" : "")
                + (score.Modifiers.Length == 0 ? "" : $"    <color={Style.Dim}>Modifiers</color> {Format.Plain(score.Modifiers)}");
            Standing = ""; Level = ""; Skills = ""; Hands = ""; Figures = ""; StatsText = ""; ChartNote = $"<color={Style.Dim}>Loading…</color>";
            Hint = "";
            CoachTitle = "Ayva";
            LoadAll(ask, score, mine);
        }

        private const string PpName = "PPv1.2";

        /// Whether a replay can be watched, and whether Ayva can be asked
        private void Playable(bool replay) {
            _watchable = replay && ReplayMod.HasReplay();
            _coachable = _mine && ReplayMod.CanCoach();
            Hint = !replay ? "<color=#B0A8D6>Install the Replay mod to watch replays.</color>" : !ReplayMod.HasReplay() ? $"<color={Style.Dim}>Install the Replay mod to watch replays.</color>"
                : _mine && !ReplayMod.CanCoach() ? $"<color={Style.Dim}>Install Camera Utils to ask Ayva.</color>" : "";
            Changed();
        }

        private async void LoadAll(int ask, Score score, bool mine) {
            var server = ServerLink.Current;
            var profileTask = Client.GetProfile(server, score.PlayerId);
            var runTask = Client.GetRun(server, score.Id);
            var profile = await profileTask;
            if (ask != _asked) return;
            if (profile.HasValue) {
                _profile = profile.Value;
                ShowProfile(_profile);
                var picture = await Client.GetPicture(server, _profile.Id, _profile.Picture);
                if (ask == _asked && picture.HasValue) Portrait = Textures.FromBytes(picture.Value);
            } else Level = Format.Plain(profile.Error, 60);
            var run = await runTask;
            if (ask != _asked) return;
            if (!run.HasValue) {
                ChartNote = Format.Plain(run.Error, 80);
                Playable(false);
                return;
            }
            _run = run.Value;
            ShowRun(_run, mine);
            Playable(_run.Replay);
            _coachable = mine && _run.Replay && ReplayMod.CanCoach();
            Changed();
        }

        private void ShowProfile(Profile p) {
            Standing = $"<color={Style.Dim}>#</color>{p.Rank}   {Format.Pp(p.Pp)}";
            Level = p.Prestige > 0 ? $"Level {p.Level}   <color={Style.Dim}>Prestige</color> {p.Prestige}" : $"Level {p.Level}";
            var skills = new StringBuilder();
            for (int i = 0; i < p.Skills.Length; i++) {
                var c = Draw.SkillColors[i];
                var hex = $"#{(int)(c.R * 255):X2}{(int)(c.G * 255):X2}{(int)(c.B * 255):X2}";
                skills.Append($"<color={hex}>{Protocol.SkillKeys[i].Replace("acc", "Accuracy").Replace("pass", "Pass").Replace("stamina", "Stamina").Replace("reading", "Reading").Replace("tech", "Tech")}</color>  {p.Skills[i].Pp:0}pp  <color={Style.Dim}>{p.Skills[i].Share * 100:0}%</color>\n");
            }
            Skills = skills.ToString().TrimEnd('\n');
            Changed();
        }

        private void ShowRun(PlayedRun run, bool mine) {
            if (run.Clans.Count > 0 && _score.Clans.Count == 0) Heading += "   <size=70%>" + Format.Clans(run.Clans) + "</size>";
            _fcPp = run.FcPp;
            _fcAccuracy = run.Stats?.FcAccuracy ?? 0;
            _isFriend = run.IsFriend ?? false;
            _canFriend = true;
            FriendText = _isFriend ? "Remove friend" : "Add friend";
            if (run.Stats != null) {
                var s = run.Stats;
                Hands = $"<color=#FF5C8A>Left hand</color> {Average(run.Left)}    <color=#7FD4FF>Right hand</color> {Average(run.Right)}   <size=75%><color={Style.Dim}>out of 115</color></size>";
                StatsText = StatsTable(run);
                Figures = $"{(run.Bonus > 0 ? $"<color={Style.Dim}>Modifiers</color> <color={Style.Green}>+{run.Bonus * 100:0}% pp</color>     " : "")}<color={Style.Dim}>115 streak</color> {s.Streak}     "
                    + (run.Watched > 0 ? $"<color={Style.Dim}>Replay watched</color> {(run.Watched == 1 ? "once" : run.Watched + " times")}     " : "")
                    + (s.PausedSeconds > 0 ? $"<color={Style.Dim}>Paused</color> {Format.Clock(s.PausedSeconds)}     " : "")
                    + "\n" + (s.JumpDistance > 0 ? $"<color={Style.Dim}>Jump distance</color> {s.JumpDistance:0.00} m     " : "")
                    + (s.Height > 0 ? $"<color={Style.Dim}>Player height</color> {s.Height:0.00} m     " : "")
                    + $"<color={Style.Dim}>Head</color> {s.Head[0]:+0.00;-0.00}, {s.Head[1]:0.00}, {s.Head[2]:+0.00;-0.00} m";
            }
            if (!run.Replay) {
                ChartNote = $"<color={Style.Dim}>This score has no replay, so there is no accuracy over the song.</color>";
                return;
            }
            var chart = Draw.AccuracyChart(run);
            if (chart != null) {
                Chart = Textures.FromCanvas(chart.Canvas);
                ChartNote = _chartTitle = $"<color={Style.Dim}>Acc over time, from {chart.Low * 100:0}% to 100%, {Format.Clock(chart.End)}</color>";
            } else ChartNote = $"<color={Style.Dim}>Too few notes to draw the accuracy.</color>";
            Accuracy = _fcAccuracy > 0 && !(_score.FullCombo || _score.Failed) ? $"<size=60%><color={Style.Dim}>FC</color></size> {Format.Accuracy(_fcAccuracy)}" : Format.Accuracy(_score.Accuracy);
            Worth = _fcPp > 0 && !(_score.FullCombo || _score.Failed) ? $"<size=60%><color={Style.Dim}>FC</color></size> {Format.Pp(_fcPp)}" : Format.Pp(_score.Pp);
        }

        private static string Average(double cut) => cut > 0 ? cut.ToString("0.00") : "no cuts";

        /// Both hands side by side: the averages, the swing, the timing and the mistakes, and the best cuts in a grid
        private static string StatsTable(PlayedRun run) {
            var s = run.Stats;
            string Row(string what, string left, string right) => $"<color={Style.Dim}>{what}</color>  <color=#FF5C8A>{left}</color>  <color=#7FD4FF>{right}</color>\n";
            var text = new StringBuilder();
            text.Append(Row("Average cut", run.Left.ToString("0.00"), run.Right.ToString("0.00")));
            text.Append(Row("Before, centre, after", $"{s.Left.Cut[0]:0.0} {s.Left.Cut[1]:0.0} {s.Left.Cut[2]:0.0}", $"{s.Right.Cut[0]:0.0} {s.Right.Cut[1]:0.0} {s.Right.Cut[2]:0.0}"));
            text.Append(Row("Swing before", $"{s.Left.Before * 100:0}%", $"{s.Right.Before * 100:0}%"));
            text.Append(Row("Swing after", $"{s.Left.After * 100:0}%", $"{s.Right.After * 100:0}%"));
            text.Append(Row("Time dependence", $"{s.Left.TimeDependence:0.000}", $"{s.Right.TimeDependence:0.000}"));
            text.Append(Row("Timing", $"{s.Left.Timing * 1000:0} ms", $"{s.Right.Timing * 1000:0} ms"));
            text.Append(Row("Missed", s.Left.Misses.ToString(), s.Right.Misses.ToString()));
            text.Append(Row("Bad cuts, bombs hit", $"{s.Left.BadCuts}, {s.Left.Bombs}", $"{s.Right.BadCuts}, {s.Right.Bombs}"));
            text.Append($"\n<color={Style.Dim}>Best cuts, from the bottom left</color>\n");
            for (int row = 0; row < 3; row++) {
                for (int column = 0; column < 4; column++) {
                    var v = s.Grid[row * 4 + column];
                    text.Append(v > 0 ? v.ToString("0.0").PadLeft(6) : $"<color={Style.Dim}>     –</color>");
                }
                text.Append('\n');
            }
            return text.ToString();
        }

        // ---- Ayva ----

        private int Pages() => (_coach == null ? 0 : _coach.Findings.Count) + (_coach != null && _coach.Advice.Length > 0 ? 1 : 0);

        private void ShowPage() {
            int pages = Pages();
            bool advice = _page == 0 && _coach != null && _coach.Advice.Length > 0;
            if (_coach == null) CoachText = $"Ayva is looking at your run…\n<size=80%><color={Style.Dim}>The first time can take a minute or two.</color></size>";
            else if (pages == 0) CoachText = "Nothing stands out in this run. Play it again and push for accuracy.";
            else if (advice) CoachText = Format.Plain(_coach.Advice, 900);
            else {
                var f = _coach.Findings[_page - (_coach.Advice.Length > 0 ? 1 : 0)];
                CoachText = $"<size=125%><b>{Format.Plain(f.Title, 120)}</b></size>" + (f.Time.HasValue ? $"   <color={Style.Dim}>at {Format.Clock(f.Time.Value)}</color>" : "")
                    + $"\n{Format.Plain(f.Detail, 400)}\n\n<color={Style.Purple}>{Format.Plain(f.Advice, 400)}</color>";
            }
            CoachTitle = pages > 1 ? $"Ayva   <size=75%><color={Style.Dim}>{_page + 1} of {pages}</color></size>" : "Ayva";
            Changed();
        }

        [UIAction("coach")]
        private async void AskCoach() {
            int ask = ++_asked;
            _coaching = true;
            _coach = null;
            _page = 0;
            ShowPage();
            var answer = await Client.GetCoaching(ServerLink.Current, _score.Id);
            if (ask != _asked) return;
            if (!answer.HasValue) {
                CoachText = Format.Plain(answer.Error, 200);
                Changed();
                return;
            }
            _coach = answer.Value;
            ShowPage();
        }

        [UIAction("back")] private void Back() { _page--; ShowPage(); }
        [UIAction("next")] private void Next() { _page++; ShowPage(); }

        [UIAction("stats")] private void ToggleStats() {
            _stats = !_stats;
            Changed();
        }

        [UIAction("close")] private void Close() => RequestClose?.Invoke();

        // ---- the replay and friends ----

        [UIAction("replay")]
        private async void Replay() {
            int ask = ++_asked;
            var answer = await Client.GetReplay(ServerLink.Current, _score.Id);
            if (ask != _asked) return;
            if (!answer.HasValue) {
                Hint = $"<color={Style.Red}>{Format.Plain(answer.Error, 200)}</color>";
                return;
            }
            var folder = Path.Combine(UnityGame.UserDataPath, "HighSaber", "replays");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, _score.Id + ".bsor");
            File.WriteAllBytes(path, answer.Value);
            RequestClose?.Invoke();
            if (!ReplayMod.Open(path)) Plugin.Log.Error($"The Replay mod could not open {path}");
        }

        [UIAction("friend")]
        private async void Friend() {
            _canFriend = false;
            Changed();
            var answer = await Client.SetFriend(ServerLink.Current, _score.PlayerId, !_isFriend);
            _canFriend = true;
            if (answer.HasValue) {
                _isFriend = answer.Value;
                FriendText = _isFriend ? "Remove friend" : "Add friend";
            } else Hint = $"<color={Style.Red}>{Format.Plain(answer.Error, 80)}</color>";
            Changed();
        }
    }

    /// The window of a score, presented over the leaderboard
    internal class DetailsFlowCoordinator : FlowCoordinator {
        [Inject] private readonly DetailsView _view;
        private bool _presented;
        /// The window this one was opened from, such as Solo
        private FlowCoordinator _parent;

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) {
            if (firstActivation) {
                SetTitle("HighSaber", ViewController.AnimationType.In);
                showBackButton = true;
            }
            _view.RequestClose = Close;
            if (addedToHierarchy) ProvideInitialViewControllers(_view, null, null, null, null);
        }

        protected override void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling) {
            _presented = false;
            base.DidDeactivate(removedFromHierarchy, screenSystemDisabling);
        }

        /// Shows a score, presenting the window if it isn't up
        public void Show(Score score, bool mine) {
            _view.Show(score, mine);
            if (_presented) return;
            _presented = true;
            // The main menu's own can't present anything while Solo is open: only the topmost one can
            _parent = BeatSaberUI.MainFlowCoordinator.YoungestChildFlowCoordinatorOrSelf();
            _parent.PresentFlowCoordinator(this, null, ViewController.AnimationDirection.Horizontal, false, false);
        }

        private void Close() {
            if (!_presented) return;
            _presented = false;
            _parent.DismissFlowCoordinator(this, ViewController.AnimationDirection.Horizontal, null, false);
        }

        protected override void BackButtonWasPressed(ViewController topViewController) => Close();
    }
}
