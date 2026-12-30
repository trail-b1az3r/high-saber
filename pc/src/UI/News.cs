// The news: events with a playlist for their maps, and posts. In the main menu's mods list, as a window. Quest's news panel
// (quest/src/ui/news.cpp) sits beside the menu; on PC the same words are one button away. Unverified in game.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.MenuButtons;
using BeatSaberMarkupLanguage.ViewControllers;
using HighSaber.PC.Server;
using HMUI;
using IPA.Utilities;
using UnityEngine;
using Zenject;

namespace HighSaber.PC.UI {
    [ViewDefinition("HighSaber.PC.Views.News.bsml")]
    internal class NewsView : BSMLAutomaticViewController {
        private string _status = "", _news = "", _playlist = "Get the playlist";
        private Sprite _cover;
        private bool _canPlaylist;
        private NewsItem _event;
        public Action RequestClose;

        [UIComponent("cover")] private ImageView _coverPicture;

        [UIValue("status")] public string Status { get => _status; set { _status = value; NotifyPropertyChanged(); NotifyPropertyChanged(nameof(HasStatus)); } }
        [UIValue("has-status")] public bool HasStatus => _status.Length > 0;
        [UIValue("news")] public string NewsText { get => _news; set { _news = value; NotifyPropertyChanged(); } }
        [UIValue("playlist-text")] public string PlaylistText { get => _playlist; set { _playlist = value; NotifyPropertyChanged(); } }
        [UIValue("can-playlist")] public bool CanPlaylist { get => _canPlaylist; set { _canPlaylist = value; NotifyPropertyChanged(); } }
        private Sprite Cover { set { _cover = value; Textures.Put(_coverPicture, value); NotifyPropertyChanged(nameof(HasCover)); } }
        [UIValue("has-cover")] public bool HasCover => _cover != null;

        [UIAction("#post-parse")] private void Built() => Textures.Put(_coverPicture, _cover);

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) {
            base.DidActivate(firstActivation, addedToHierarchy, screenSystemEnabling);
            Load();
        }

        /// The news of the server; the headset doesn't have to be linked for it
        private async void Load() {
            Status = $"<color={Style.Dim}>Loading the news…</color>";
            var server = ServerLink.Current;
            var answer = await Client.GetNews(server);
            if (!answer.HasValue) { Status = $"<color={Style.Red}>{Format.Plain(answer.Error, 160)}</color>"; return; }
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var text = new StringBuilder();
            _event = answer.Value.FirstOrDefault(i => i.IsEvent && News.StateOf(i, now) != NewsState.Over);
            foreach (var item in answer.Value) {
                if (item.IsEvent) {
                    var state = News.StateOf(item, now) == NewsState.On ? $"<color={Style.Ranked}>On now</color>" : News.StateOf(item, now) == NewsState.Soon ? $"<color={Style.Amber}>Soon</color>" : $"<color={Style.Dim}>Over</color>";
                    text.Append($"{state}  <b>{Format.Plain(item.Title, 60)}</b>  <color={Style.Dim}>{item.Maps} maps</color>\n{News.Deadline(item, now)}\n\n");
                } else {
                    text.Append($"<color={Style.Accent}>#{item.Number}</color>  <b>{Format.Plain(item.Title, 60)}</b>  <color={Style.Dim}>{News.Deadline(item, now)}</color>\n{Format.Plain(item.Text, 400)}\n\n");
                }
            }
            NewsText = text.Length == 0 ? $"<color={Style.Dim}>Nothing new.</color>" : text.ToString();
            CanPlaylist = _event != null;
            Status = "";
            if (_event != null) {
                var picture = await Client.GetEventPicture(server, _event.Id);
                if (picture.HasValue) Cover = Textures.FromBytes(picture.Value);
            }
        }

        /// Writes the event's maps as a playlist into the game's playlists folder
        [UIAction("playlist")]
        private async void Playlist() {
            if (_event == null) return;
            CanPlaylist = false;
            PlaylistText = "Getting it…";
            var answer = await Client.GetEventPlaylist(ServerLink.Current, _event.Id);
            if (!answer.HasValue) {
                PlaylistText = Format.Plain(answer.Error, 40);
                CanPlaylist = true;
                return;
            }
            var folder = Path.Combine(UnityGame.InstallPath, "Playlists");
            try {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, News.PlaylistFile(_event.Id)), answer.Value);
                PlaylistText = "Saved to Playlists";
            } catch (Exception e) {
                PlaylistText = Format.Plain(e.Message, 40);
                CanPlaylist = true;
            }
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
