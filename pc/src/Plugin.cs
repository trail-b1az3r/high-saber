using HarmonyLib;
using HighSaber.PC.Recording;
using HighSaber.PC.Server;
using HighSaber.PC.UI;
using IPA;
using IPA.Config.Stores;
using SiraUtil.Zenject;
using IPALogger = IPA.Logging.Logger;

namespace HighSaber.PC {
    /// The HighSaber mod for Beat Saber on PC: links the game to a HighSaber server, records runs as BSRP and sends them, and shows the leaderboard beside song select.
    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin {
        internal static IPALogger Log { get; private set; }
        internal static PluginConfig Config { get; private set; }
        internal static Harmony Harmony { get; private set; }

        [Init]
        public Plugin(IPALogger logger, IPA.Config.Config config, Zenjector zenjector) {
            Log = logger;
            Config = config.Generated<PluginConfig>();
            zenjector.UseLogger(logger);
            zenjector.Install<MenuInstaller>(Location.Menu);
            zenjector.Install<GameInstaller>(Location.StandardPlayer);
            zenjector.Install<GameInstaller>(Location.MultiPlayer);
        }

        [OnStart]
        public void OnApplicationStart() {
            Harmony = new Harmony("ing.highsaber.pc");
            Recording.Patches.Apply(Harmony);
            UI.Modifiers.Install(Harmony);
            Server.Zips.Open = bytes => new Server.IonicZip(bytes);
            App.Start();
        }

        [OnExit]
        public void OnApplicationQuit() {
            Harmony?.UnpatchSelf();
        }
    }
}
