// The news: events, each with a button that downloads its playlist and maps, and posts. In the main menu's mods list, as a window. Quest's news panel
// (quest/src/ui/news.cpp) sits beside the menu; on PC the same words are one button away. Unverified in game.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.MenuButtons;
using BeatSaberMarkupLanguage.ViewControllers;
using HighSaber.PC.Server;
using HMUI;
using UnityEngine;
using Zenject;

namespace HighSaber.PC.UI {
    [ViewDefinition("HighSaber.PC.Views.News.bsml")]
    internal class NewsView : BSMLAutomaticViewController {
        private string _status = "", _news = "";
        private Sprite _cover;
        /// Those on this page have a row with a button
        private const int Rows = 3;
        private List<NewsItem> _events = new List<NewsItem>();
        private int _page;
        public Action RequestClose;

        [UIComponent("cover")] private ImageView _coverPicture;

        [UIValue("status")] public string Status { get => _status; set { _status = value; NotifyPropertyChanged(); NotifyPropertyChanged(nameof(HasStatus)); } }
        [UIValue("has-status")] public bool HasStatus => _status.Length > 0;
        [UIValue("news")] public string NewsText { get => _news; set { _news = value; NotifyPropertyChanged(); } }
        private NewsItem At(int row) => _page * Rows + row < _events.Count ? _events[_page * Rows + row] : null;
        private string TextOf(int row) {
            if (!(At(row) is NewsItem item)) return "";
            return $"{StateOf(item)}  <b>{Format.Plain(item.Title, 20)}</b>  <color={Style.Dim}>{item.Maps} map{(item.Maps == 1 ? "" : "s")}</color>";
        }
        private bool CanInstall(int row) => At(row) is NewsItem item && item.Maps > 0 && !EventMaps.Busy;
        [UIValue("event-0")] public string Event0 => TextOf(0);
        [UIValue("event-1")] public string Event1 => TextOf(1);
        [UIValue("event-2")] public string Event2 => TextOf(2);
        [UIValue("has-event-0")] public bool HasEvent0 => At(0) != null;
        [UIValue("has-event-1")] public bool HasEvent1 => At(1) != null;
        [UIValue("has-event-2")] public bool HasEvent2 => At(2) != null;
        [UIValue("can-install-0")] public bool CanInstall0 => CanInstall(0);
        [UIValue("can-install-1")] public bool CanInstall1 => CanInstall(1);
        [UIValue("can-install-2")] public bool CanInstall2 => CanInstall(2);
        [UIValue("has-more")] public bool HasMore => _events.Count > Rows;

        private Sprite Cover { set { _cover = value; Textures.Put(_coverPicture, value); NotifyPropertyChanged(nameof(HasCover)); } }
        [UIValue("has-cover")] public bool HasCover => _cover != null;

        [UIAction("#post-parse")] private void Built() => Textures.Put(_coverPicture, _cover);

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) {
            base.DidActivate(firstActivation, addedToHierarchy, screenSystemEnabling);
            EventMaps.Changed -= ShowProgress;
            EventMaps.Changed += ShowProgress;
            Load();
        }

        protected override void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling) {
            EventMaps.Changed -= ShowProgress;
            base.DidDeactivate(removedFromHierarchy, screenSystemDisabling);
        }

        private static string StateOf(NewsItem item) {
            var state = News.StateOf(item, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return state == NewsState.On ? $"<color={Style.Ranked}>On now</color>" : state == NewsState.Soon ? $"<color={Style.Amber}>Soon</color>" : $"<color={Style.Dim}>Over</color>";
        }

        private void ShowEvents() {
            foreach (var name in new[] { nameof(Event0), nameof(Event1), nameof(Event2), nameof(HasEvent0), nameof(HasEvent1), nameof(HasEvent2), nameof(HasMore) }) NotifyPropertyChanged(name);
            ShowProgress();
        }

        /// How far the download is, or how it went
        private void ShowProgress() {
            foreach (var name in new[] { nameof(CanInstall0), nameof(CanInstall1), nameof(CanInstall2) }) NotifyPropertyChanged(name);
            var item = _events.FirstOrDefault(e => e.Id == EventMaps.Last);
            Status = item == null ? "" : $"<b>{Format.Plain(item.Title, 40)}</b>: {EventMaps.Said(item.Id)}";
        }

        /// The news of the server; the headset doesn't have to be linked for it
        private async void Load() {
            Status = $"<color={Style.Dim}>Loading the news…</color>";
            var server = ServerLink.Current;
            var answer = await Client.GetNews(server);
            if (!answer.HasValue) { Status = $"<color={Style.Red}>{Format.Plain(answer.Error, 160)}</color>"; return; }
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var text = new StringBuilder();
            _events = answer.Value.Where(i => i.IsEvent).ToList();
            _page = 0;
            foreach (var item in answer.Value) {
                if (item.IsEvent) {
                    text.Append($"{StateOf(item)}  <b>{Format.Plain(item.Title, 60)}</b>\n{News.Deadline(item, now)}\n{(item.Text.Length > 0 ? Format.Plain(item.Text, 400) + "\n" : "")}\n");
                } else {
                    text.Append($"<color={Style.Accent}>#{item.Number}</color>  <b>{Format.Plain(item.Title, 60)}</b>  <color={Style.Dim}>{News.Deadline(item, now)}</color>\n{Format.Plain(item.Text, 400)}\n\n");
                }
            }
            NewsText = text.Length == 0 ? $"<color={Style.Dim}>Nothing new.</color>" : text.ToString();
            ShowEvents();
            if (_events.Count > 0) {
                var picture = await Client.GetEventPicture(server, _events[0].Id);
                if (picture.HasValue) Cover = Textures.FromBytes(picture.Value);
            }
        }

        private void Install(int row) {
            if (CanInstall(row)) EventMaps.Start(At(row));
        }
        [UIAction("install-0")] private void Install0() => Install(0);
        [UIAction("install-1")] private void Install1() => Install(1);
        [UIAction("install-2")] private void Install2() => Install(2);

        [UIAction("more")] private void More() {
            _page = (_page + 1) * Rows < _events.Count ? _page + 1 : 0;
            ShowEvents();
        }

        [UIAction("close")] private void Close() => RequestClose?.Invoke();
    }

    internal class NewsFlowCoordinator : FlowCoordinator {
        [Inject] private readonly NewsView _view;

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) {
            if (firstActivation) {
                SetTitle("HighSaber news", ViewController.AnimationType.In);
                showBackButton = true;
            }
            _view.RequestClose = Dismiss;
            if (addedToHierarchy) ProvideInitialViewControllers(_view, null, null, null, null);
        }

        private void Dismiss() => BeatSaberUI.MainFlowCoordinator.DismissFlowCoordinator(this, ViewController.AnimationDirection.Horizontal, null, false);

        protected override void BackButtonWasPressed(ViewController topViewController) => Dismiss();
    }

    /// The news button among the mods in the main menu
    internal class NewsButton : IInitializable, IDisposable {
        private readonly NewsFlowCoordinator _flow;
        private readonly MenuButton _button;

        public NewsButton(NewsFlowCoordinator flow) {
            _flow = flow;
            _button = new MenuButton("HighSaber news", "What is on HighSaber: events, and their playlists", Show, true);
        }

        public void Initialize() => MenuButtons.Instance.RegisterButton(_button);

        public void Dispose() {
            try { MenuButtons.Instance.UnregisterButton(_button); } catch (Exception) { }
        }

        private void Show() => BeatSaberUI.MainFlowCoordinator.PresentFlowCoordinator(_flow, null, ViewController.AnimationDirection.Horizontal, false, false);
    }
}
