using System;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.MenuButtons;
using HMUI;
using HighSaber.PC.Recording;
using Zenject;

namespace HighSaber.PC.UI {
    internal class MenuInstaller : Installer {
        public override void InstallBindings() {
            Container.Bind<LinkView>().FromNewComponentAsViewController().AsSingle();
            Container.Bind<LinkFlowCoordinator>().FromNewComponentOnNewGameObject().AsSingle();
            Container.BindInterfacesTo<LinkButton>().AsSingle();
            Container.Bind<PanelView>().FromNewComponentAsViewController().AsSingle();
            Container.Bind<BoardView>().FromNewComponentAsViewController().AsSingle();
            Container.Bind<DetailsView>().FromNewComponentAsViewController().AsSingle();
            Container.Bind<DetailsFlowCoordinator>().FromNewComponentOnNewGameObject().AsSingle();
            Container.Bind<NewsView>().FromNewComponentAsViewController().AsSingle();
            Container.Bind<NewsFlowCoordinator>().FromNewComponentOnNewGameObject().AsSingle();
            Container.BindInterfacesTo<NewsButton>().AsSingle();
            Container.BindInterfacesAndSelfTo<HighSaberLeaderboard>().AsSingle();
        }
    }

    internal class GameInstaller : Installer {
        public override void InstallBindings() {
            Container.BindInterfacesAndSelfTo<Recorder>().AsSingle();
        }
    }

    /// The HighSaber button among the mods in the main menu
    internal class LinkButton : IInitializable, IDisposable {
        private readonly LinkFlowCoordinator _flow;
        private readonly MenuButton _button;

        public LinkButton(LinkFlowCoordinator flow) {
            _flow = flow;
            _button = new MenuButton("HighSaber", "Link this game to HighSaber, and choose what it sends", Show, true);
        }

        public void Initialize() => MenuButtons.Instance.RegisterButton(_button);

        public void Dispose() {
            try { MenuButtons.Instance.UnregisterButton(_button); } catch (Exception) { }
        }

        private void Show() => BeatSaberUI.MainFlowCoordinator.PresentFlowCoordinator(_flow, null, ViewController.AnimationDirection.Horizontal, false, false);
    }

    internal class LinkFlowCoordinator : FlowCoordinator {
        [Inject] private readonly LinkView _view;

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) {
            if (firstActivation) {
                SetTitle("HighSaber", ViewController.AnimationType.In);
                showBackButton = true;
            }
            if (addedToHierarchy) ProvideInitialViewControllers(_view, null, null, null, null);
        }

        protected override void BackButtonWasPressed(ViewController topViewController) {
            BeatSaberUI.MainFlowCoordinator.DismissFlowCoordinator(this, ViewController.AnimationDirection.Horizontal, null, false);
        }
    }
}
