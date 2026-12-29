// Stand-ins for the BSIPA plugin's own classes, which Server/ reads. Only what those files use.
namespace HighSaber.PC {
    public class StubLogger {
        public void Debug(string s) { }
        public void Info(string s) { }
        public void Warn(string s) { }
        public void Error(object s) { }
    }

    internal static class Plugin {
        public static StubLogger Log = new StubLogger();
        public static StubConfig Config = new StubConfig();
    }

    public class StubConfig {
        public string Address = "", Token = "", Name = "", ServerAddress = "https://highsaber.ing";
        public bool Submit = true, ShowPanel = true;
        public bool Linked => !string.IsNullOrEmpty(Token);
        public void Changed() { }
    }
}
