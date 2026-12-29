// ReeSabers presets for the REES section of a recording (docs/BSRP.md), as quest/src/core/sabers.cpp. Reads files: not for the main thread.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HighSaber.PC.Server {
    public class SaberPreset { public string Name = "", File = ""; }

    /// The names of the presets in use, for each hand and for notes and bombs. Empty when none is.
    public class SaberChoice { public string Left = "", Right = "", Notes = "", Bombs = ""; }

    public static class Sabers {
        /// Presets with big textures are tens of megabytes; the JSON in them is far smaller
        public const long MaxFile = 64L << 20, MaxJson = 4L << 20;
        public const int MaxPresets = 500;
        /// What a recording may carry in models: each one, and all of them
        public const long MaxModel = 1L << 20, MaxModels = 2L << 20, MaxSection = 4L << 20;
        /// And in the pictures of its trails
        public const long MaxPicture = 1280L << 10, MaxPictures = 2700L << 10;

        private static string Lower(string text) {
            var chars = text.ToCharArray();
            for (int i = 0; i < chars.Length; i++) if (chars[i] >= 'A' && chars[i] <= 'Z') chars[i] = (char)(chars[i] + 32);
            return new string(chars);
        }

        /// The bytes of a file when they are not longer than `longest`, otherwise null
        public static byte[] ReadFile(string path, long longest) {
            try {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > longest) return null;
                return File.ReadAllBytes(path);
            } catch (Exception) {
                return null;
            }
        }

        /// Every .reesaber in these folders, and .json files in a folder called Presets. Sorted by name.
        public static List<SaberPreset> FindPresets(IEnumerable<string> folders) {
            var found = new List<SaberPreset>();
            foreach (var folder in folders) WalkPresets(folder, 0, found);
            return found.OrderBy(p => Lower(p.Name), StringComparer.Ordinal).ThenBy(p => p.File, StringComparer.Ordinal).ToList();
        }

        private static void WalkPresets(string folder, int depth, List<SaberPreset> found) {
            // Entries deeper than 5 levels are not looked at
            if (depth > 5 || found.Count >= MaxPresets) return;
            string[] files, folders;
            try {
                if (!Directory.Exists(folder)) return;
                files = Directory.GetFiles(folder);
                folders = Directory.GetDirectories(folder);
            } catch (Exception) { return; }
            string parent = Lower(Path.GetFileName(folder.TrimEnd('/', '\\')));
            foreach (var file in files) {
                if (found.Count >= MaxPresets) return;
                var kind = Lower(Path.GetExtension(file));
                if (kind == ".reesaber" || (kind == ".json" && parent == "presets"))
                    found.Add(new SaberPreset { Name = Path.GetFileNameWithoutExtension(file), File = file });
            }
            if (depth <= 4) foreach (var sub in folders) WalkPresets(sub, depth + 1, found);
        }

        /// Files in the folders of a saber mod that can be its settings
        public static List<string> FindSettings(IEnumerable<string> folders) {
            var found = new List<string>();
            foreach (var folder in folders) WalkSettings(folder, 0, found);
            return found.OrderBy(f => f, StringComparer.Ordinal).ToList();
        }

        private static void WalkSettings(string folder, int depth, List<string> found) {
            string[] files, folders;
            try {
                if (!Directory.Exists(folder)) return;
                files = Directory.GetFiles(folder);
                folders = Directory.GetDirectories(folder);
            } catch (Exception) { return; }
            foreach (var file in files) {
                if (found.Count >= 50) return;
                var kind = Lower(Path.GetExtension(file));
                if (kind == ".json" || kind == ".cfg" || kind == ".config" || kind == ".dat" || kind == ".txt" || kind.Length == 0) found.Add(file);
            }
            foreach (var sub in folders) {
                if (found.Count >= 50) return;
                // Folders deeper than three levels, and presets folders, are not searched
                if (depth >= 3 || Lower(Path.GetFileName(sub)).Contains("preset")) continue;
                WalkSettings(sub, depth + 1, found);
            }
        }

        private static SaberPreset Named(string name, List<SaberPreset> presets) {
            // Settings can hold the name, the file's name or its whole path
            var cut = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
            var wanted = Lower(name.Substring(cut + 1));
            foreach (var ending in new[] { ".reesaber", ".json" }) if (wanted.EndsWith(ending, StringComparison.Ordinal)) wanted = wanted.Substring(0, wanted.Length - ending.Length);
            if (wanted.Length == 0) return null;
            return presets.FirstOrDefault(p => Lower(p.Name) == wanted);
        }

        private struct Dresses { public bool Sabers, Notes, Bombs; }

        /// What a preset dresses. Presets of sabers can be from before it said so.
        private static Dresses KindOf(SaberPreset preset) {
            var kind = new Dresses();
            var document = ParsePreset(preset.File);
            if (document == null) return kind;
            void Add(JToken of) {
                if (!(of is JObject)) return;
                if (!(of["Type"] is JValue type) || type.Type != JTokenType.Integer) return;
                int number = Convert.ToInt32(type.Value);
                kind.Sabers |= number == 0;
                kind.Bombs |= number == 12;
                kind.Notes |= number >= 7 && number <= 13 && number != 12;
            }
            if (document["Roots"] is JArray roots) foreach (var root in roots) Add(root);
            else if (document["RootSettings"] != null) Add(document["RootSettings"]);
            return kind;
        }

        /// The preset as JSON, or null when it can't be read
        private static JObject ParsePreset(string file) {
            var json = ReadPreset(file);
            if (json.Length == 0) return null;
            try { return JObject.Parse(json); } catch (Exception) { return null; }
        }

        private static readonly string[] Other = { "menu", "pointer", "wall", "environment", "recent", "favorite", "favourite" };

        /// `under` are the keys that lead to the value
        private static void Search(JToken value, string under, int depth, List<SaberPreset> presets, SaberChoice choice, ref string both) {
            if (depth > 12) return;
            // One that is there but off
            if (value is JObject obj)
                foreach (var word in new[] { "Enabled", "enabled" })
                    if (obj[word] is JValue on && on.Type == JTokenType.Boolean && !(bool)on.Value) return;
            if (value is JArray array) foreach (var inside in array) Search(inside, under, depth + 1, presets, choice, ref both);
            if (value is JObject members)
                foreach (var property in members.Properties()) {
                    var name = under + "/" + Lower(property.Name);
                    // ReeSabers can also dress menus and places
                    bool other = Other.Any(word => name.Contains(word));
                    if (!other) Search(property.Value, name, depth + 1, presets, choice, ref both);
                }
            if (!(value is JValue text) || text.Type != JTokenType.String) return;
            var preset = Named((string)text.Value, presets);
            if (preset == null) return;
            var kind = KindOf(preset);
            if (kind.Notes && choice.Notes.Length == 0) choice.Notes = preset.Name;
            if (kind.Bombs && choice.Bombs.Length == 0) choice.Bombs = preset.Name;
            bool aside = (kind.Notes || kind.Bombs) && !kind.Sabers;
            foreach (var word in new[] { "note", "bomb", "arrow" }) aside |= under.Contains(word);
            if (aside) return;
            if (under.Contains("left")) { if (choice.Left.Length == 0) choice.Left = preset.Name; }
            else if (under.Contains("right")) { if (choice.Right.Length == 0) choice.Right = preset.Name; }
            else if (both.Length == 0) both = preset.Name;
        }

        /// Which presets a saber mod's settings name. With a single preset for sabers, that one when they name none.
        /// Settings aren't documented, so this looks for the names themselves: under a key with "left" or "right" they are for that hand, otherwise for both.
        public static SaberChoice Choose(IEnumerable<string> settings, List<SaberPreset> presets) {
            var choice = new SaberChoice();
            string both = "";
            foreach (var path in settings) {
                var bytes = ReadFile(path, MaxJson);
                if (bytes == null) continue;
                JToken document;
                try { document = JToken.Parse(Encoding.UTF8.GetString(bytes)); } catch (Exception) { continue; }
                Search(document, "", 0, presets, choice, ref both);
            }
            // With a single preset there is nothing to choose
            if (choice.Left.Length == 0 && choice.Right.Length == 0 && both.Length == 0) {
                int count = 0;
                foreach (var preset in presets) {
                    if (count > 1) break;
                    var kind = KindOf(preset);
                    if ((kind.Sabers || (!kind.Notes && !kind.Bombs)) && ReadPreset(preset.File).Length > 0 && ++count == 1) both = preset.Name;
                }
                if (count != 1) both = "";
            }
            if (choice.Left.Length == 0) choice.Left = both;
            if (choice.Right.Length == 0) choice.Right = both;
            return choice;
        }

        /// The preset as JSON without spaces. A .reesaber is a zip with a preset.json, older ones are plain JSON. Empty when it can't be read.
        public static string ReadPreset(string file) {
            var bytes = ReadFile(file, MaxFile);
            if (bytes == null) return "";
            if (Zips.IsZip(bytes)) {
                bytes = Entry(bytes, "preset.json", MaxJson);
                if (bytes == null) return "";
            }
            int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            if (bytes.Length - start == 0 || bytes.Length - start > MaxJson) return "";
            try {
                var document = JObject.Parse(Encoding.UTF8.GetString(bytes, start, bytes.Length - start));
                if (document["Modules"] == null && document["Roots"] == null) return "";
                return document.ToString(Formatting.None);
            } catch (Exception) {
                return "";
            }
        }

        private static byte[] Entry(byte[] zip, string name, long longest) {
            if (Zips.Open == null) return null;
            try {
                var reader = Zips.Open(zip);
                return reader?.Read(name, longest);
            } catch (Exception) {
                return null;
            }
        }

        private static void ModelsIn(JToken value, int depth, List<string> found) {
            if (depth > 64 || found.Count >= 32) return;
            if (value is JArray array) foreach (var inside in array) ModelsIn(inside, depth + 1, found);
            if (!(value is JObject members)) return;
            foreach (var property in members.Properties()) {
                if (property.Name != "modelId" || !(property.Value is JValue id) || id.Type != JTokenType.String) { ModelsIn(property.Value, depth + 1, found); continue; }
                var name = (string)id.Value;
                if (name.Length > 0 && !found.Contains(name)) found.Add(name);
            }
        }

        /// The pictures of its trails. Those of blades and models aren't drawn by HighSaber.
        private static void PicturesIn(JToken value, bool trail, int depth, List<string> found) {
            if (depth > 64 || found.Count >= 16) return;
            if (value is JArray array) foreach (var inside in array) PicturesIn(inside, trail, depth + 1, found);
            if (!(value is JObject members)) return;
            if (members["ModuleId"] is JValue module && module.Type == JTokenType.String) trail = ((string)module.Value).EndsWith("trail", StringComparison.Ordinal);
            foreach (var property in members.Properties()) {
                if (property.Name != "customTextureId" && property.Name != "opacityTextureId") { PicturesIn(property.Value, trail, depth + 1, found); continue; }
                var name = property.Value is JValue text && text.Type == JTokenType.String ? (string)text.Value : "";
                if (trail && name.Length > 0 && name != "None" && !found.Contains(name)) found.Add(name);
            }
        }

        /// The models or pictures that a preset brings and uses, as members of a JSON object, while `room` is left
        private static string Parts(string file, JToken document, bool pictures, ref long room) {
            var names = new List<string>();
            if (pictures) PicturesIn(document, false, 0, names);
            else ModelsIn(document, 0, names);
            if (names.Count == 0 || room <= 0) return "";
            var zip = ReadFile(file, MaxFile);
            if (zip == null || !Zips.IsZip(zip)) return "";
            var members = new StringBuilder();
            foreach (var name in names) {
                var model = Entry(zip, (pictures ? "textures/" : "geometry/") + name, pictures ? MaxPicture : MaxModel);
                if (model == null || model.Length == 0 || model.Length > room) continue;
                room -= model.Length;
                if (members.Length > 0) members.Append(',');
                members.Append(JsonConvert.ToString(name)).Append(":\"").Append(Convert.ToBase64String(model)).Append('"');
            }
            return members.ToString();
        }

        private static string Section(SaberChoice choice, List<SaberPreset> presets, long room, long pictureRoom) {
            string Hand(string name) {
                var preset = Named(name, presets);
                var json = preset != null ? ReadPreset(preset.File) : "";
                if (json.Length == 0) return "null";
                var document = JObject.Parse(json);
                var models = Parts(preset.File, document, false, ref room);
                var pictures = Parts(preset.File, document, true, ref pictureRoom);
                return "{\"name\":" + JsonConvert.ToString(preset.Name) + ",\"preset\":" + json
                    + (models.Length == 0 ? "" : ",\"models\":{" + models + "}")
                    + (pictures.Length == 0 ? "" : ",\"pictures\":{" + pictures + "}") + "}";
            }
            var more = new StringBuilder();
            var left = Hand(choice.Left);
            if (left != "null") more.Append(",\"left\":").Append(left);
            // The right hand is only written when it has another one
            if (choice.Right != choice.Left) {
                var right = Hand(choice.Right);
                if (right != "null") more.Append(left == "null" ? ",\"left\":null" : "").Append(",\"right\":").Append(right);
                else if (left != "null") more.Append(",\"right\":null");
            }
            var notes = Hand(choice.Notes);
            if (notes != "null") more.Append(",\"notes\":").Append(notes);
            // One preset can hold both
            var bombs = choice.Bombs == choice.Notes ? "null" : Hand(choice.Bombs);
            if (bombs != "null") more.Append(",\"bombs\":").Append(bombs);
            return more.Length == 0 ? "" : "{" + more.ToString(1, more.Length - 1) + "}";
        }

        /// The content of REES. Empty when no preset can be read. Models come along up to 2 MiB.
        public static string SaberSection(SaberChoice choice, List<SaberPreset> presets) {
            // Rather without pictures, and then without models, than without anything
            var section = Section(choice, presets, MaxModels, MaxPictures);
            if (Encoding.UTF8.GetByteCount(section) > MaxSection) section = Section(choice, presets, MaxModels, 0);
            if (Encoding.UTF8.GetByteCount(section) > MaxSection) section = Section(choice, presets, 0, 0);
            return section;
        }
    }
}
