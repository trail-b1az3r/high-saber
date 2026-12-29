using System.Runtime.CompilerServices;
using IPA.Config.Stores;

[assembly: InternalsVisibleTo(GeneratedStore.AssemblyVisibilityTarget)]

namespace HighSaber.PC {
    /// UserData/HighSaber.json. The same settings as the Quest mod's config.
    public class PluginConfig {
        /// Where the mod links to unless the player types something else
        public const string DefaultAddress = "https://highsaber.ing";

        public virtual string Address { get; set; } = "";
        /// The key the server gave this game when it was linked
        public virtual string Token { get; set; } = "";
        public virtual string Name { get; set; } = "";
        public virtual bool Submit { get; set; } = true;
        public virtual bool ShowPanel { get; set; } = true;
        /// The ReeSabers preset to put in replays, instead of the one the saber mod's settings name. Empty: what the settings say. SabersOff: none.
        public virtual string Sabers { get; set; } = "";
        /// The same as Quest's SabersOff
        public const string SabersOff = "-";

        public string ServerAddress => string.IsNullOrWhiteSpace(Address) ? DefaultAddress : Address;
        public bool Linked => !string.IsNullOrEmpty(Token);

        public virtual void Changed() { }
    }
}
