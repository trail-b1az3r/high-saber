// Stand-ins for BSIPA, BeatSaberMarkupLanguage, HMUI, Zenject, SiraUtil, Harmony and LeaderboardCore. Only what the mod uses.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace IPA {
    public enum RuntimeOptions { SingleStartInit }
    [AttributeUsage(AttributeTargets.Class)] public class PluginAttribute : Attribute { public PluginAttribute(RuntimeOptions o) { } }
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)] public class InitAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class OnStartAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class OnExitAttribute : Attribute { }

    namespace Logging {
        public class Logger {
            public void Info(object s) { }
            public void Warn(object s) { }
            public void Error(object s) { }
            public void Debug(object s) { }
        }
    }

    namespace Config {
        public class Config {
            public T Generated<T>() where T : class => null;
        }
        namespace Stores {
            public static class GeneratedStore { public const string AssemblyVisibilityTarget = "HighSaber.PC.Config"; }
        }
    }

    namespace Loader {
        public class PluginMetadata { public Assembly Assembly => null; }
        public static class PluginManager {
            public static PluginMetadata GetPluginFromId(string id) => null;
        }
    }

    namespace Utilities {
        public static class UnityGame {
            public static string UserDataPath => "";
            public static string InstallPath => "";
        }
        namespace Async {
            public static class UnityMainThreadTaskScheduler {
                public static System.Threading.Tasks.TaskFactory Factory => null;
            }
        }
    }
}

namespace HarmonyLib {
    public class Harmony {
        public Harmony(string id) { }
        public void Patch(MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null) { }
        public void UnpatchSelf() { }
    }
    public class HarmonyMethod {
        public HarmonyMethod(MethodInfo method) { }
        public HarmonyMethod(Type type, string name) { }
    }
    public static class AccessTools {
        public static MethodInfo Method(Type type, string name, Type[] parameters = null) => null;
        public static MethodInfo DeclaredMethod(Type type, string name) => null;
        public static FieldInfo Field(Type type, string name) => null;
        public static PropertyInfo Property(Type type, string name) => null;
        public static Type TypeByName(string name) => null;
        public static IEnumerable<MethodInfo> GetDeclaredMethods(Type type) => new MethodInfo[0];
    }
    public class TraverseField {
        public object GetValue() => null;
        public T GetValue<T>() => default(T);
    }
    public class Traverse {
        public static Traverse Create(object root) => new Traverse();
        public TraverseField Field(string name) => new TraverseField();
    }
}

namespace Zenject {
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)] public class InjectAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)] public class InjectOptionalAttribute : Attribute { }
    public interface IInitializable { void Initialize(); }
    public interface ILateTickable { void LateTick(); }
    public class Binder<T> {
        public Binder<T> FromNewComponentAsViewController() => this;
        public Binder<T> FromNewComponentOnNewGameObject() => this;
        public void AsSingle() { }
    }
    public class DiContainer {
        public Binder<T> Bind<T>() => new Binder<T>();
        public Binder<T> BindInterfacesTo<T>() => new Binder<T>();
        public Binder<T> BindInterfacesAndSelfTo<T>() => new Binder<T>();
        public Binder<T> BindInterfacesAndSelfTo<T, U>() => new Binder<T>();
        public Binder<T> BindInterfacesTo<T, U>() => new Binder<T>();
        public Binder<T> BindInterfacesTo<T, U, V>() => new Binder<T>();
        public Binder<T> BindInterfacesAndSelfTo<T, U, V>() => new Binder<T>();
    }
    public abstract class Installer { public DiContainer Container { get; set; } public abstract void InstallBindings(); }
}

namespace SiraUtil.Zenject {
    public enum Location { Menu, StandardPlayer, MultiPlayer }
    public class Zenjector {
        public void UseLogger(IPA.Logging.Logger logger) { }
        public void Install<T>(Location location) where T : new() { }
    }
}

namespace BeatSaberMarkupLanguage {
    namespace Attributes {
        [AttributeUsage(AttributeTargets.Class)] public class ViewDefinition : Attribute { public ViewDefinition(string resource) { } }
        [AttributeUsage(AttributeTargets.Property)] public class UIValue : Attribute { public UIValue(string name) { } }
        [AttributeUsage(AttributeTargets.Field)] public class UIComponent : Attribute { public UIComponent(string id) { } }
        [AttributeUsage(AttributeTargets.Method)] public class UIAction : Attribute { public UIAction(string name) { } }
    }
    namespace ViewControllers {
        public class BSMLAutomaticViewController : HMUI.ViewController {
            public void NotifyPropertyChanged(string name = null) { }
        }
    }
    namespace MenuButtons {
        public class MenuButton {
            public MenuButton(string text, string hover, Action onClick, bool interactable) { }
        }
        public class MenuButtons {
            public static MenuButtons Instance => null;
            public void RegisterButton(MenuButton button) { }
            public void UnregisterButton(MenuButton button) { }
        }
    }
    public static class BeatSaberUI {
        public static HMUI.MainFlowCoordinator MainFlowCoordinator => null;
    }
}

namespace BeatSaberMarkupLanguage.MenuButtons {
    public static class MenuButtonsExtensions { }
}

namespace HMUI {
    public class ImageView : UnityEngine.UI.Image { public UnityEngine.Color color { get; set; } }
    public class CurvedCanvasSettings : UnityEngine.MonoBehaviour { public float radius => 0; }
    public class ViewController : UnityEngine.MonoBehaviour {
        public enum AnimationType { In, Out }
        public enum AnimationDirection { Horizontal, Vertical }
        protected virtual void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) { }
        protected virtual void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling) { }
    }
    public class FlowCoordinator : UnityEngine.MonoBehaviour {
        protected bool showBackButton;
        protected void SetTitle(string title, ViewController.AnimationType type) { }
        protected void ProvideInitialViewControllers(ViewController a, ViewController b, ViewController c, ViewController d, ViewController e) { }
        protected virtual void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling) { }
        protected virtual void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling) { }
        protected virtual void BackButtonWasPressed(ViewController topViewController) { }
        public FlowCoordinator YoungestChildFlowCoordinatorOrSelf() => this;
        public void PresentFlowCoordinator(FlowCoordinator flow, Action finished, ViewController.AnimationDirection direction, bool immediately, bool replaceTop) { }
        public void DismissFlowCoordinator(FlowCoordinator flow, ViewController.AnimationDirection direction, Action finished, bool immediately) { }
    }
    public class MainFlowCoordinator : FlowCoordinator { }
}

namespace LeaderboardCore {
    namespace Interfaces {
        public interface INotifyLeaderboardSet { void OnLeaderboardSet(BeatmapKey beatmapKey); }
    }
    namespace Managers {
        public class CustomLeaderboardManager {
            public void Register(Models.CustomLeaderboard leaderboard) { }
            public void Unregister(Models.CustomLeaderboard leaderboard) { }
        }
    }
    namespace Models {
        public abstract class CustomLeaderboard {
            protected virtual HMUI.ViewController panelViewController => null;
            protected virtual HMUI.ViewController leaderboardViewController => null;
            public virtual bool ShowForLevel(BeatmapKey? beatmapKey) => false;
        }
    }
}

namespace SiraUtil { }
