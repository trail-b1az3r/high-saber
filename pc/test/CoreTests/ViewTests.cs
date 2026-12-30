// The layouts (src/Views/*.bsml) against the code behind them, without the game: BSML only tells in the game's log what doesn't fit.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace CoreTests {
    public class ViewTests {
        private static string Source([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here), "../../src");

        public static IEnumerable<object[]> Layouts() => Directory.GetFiles(Path.Combine(Source(), "Views"), "*.bsml").Select(f => new object[] { Path.GetFileNameWithoutExtension(f) });

        private static XElement[] Tags(string layout) => XDocument.Load(Path.Combine(Source(), "Views", layout + ".bsml")).Descendants().ToArray();

        /// The class whose layout this is
        private static string Code(string layout) {
            foreach (var file in Directory.GetFiles(Path.Combine(Source(), "UI"), "*.cs")) {
                var text = File.ReadAllText(file);
                int start = text.IndexOf($"[ViewDefinition(\"HighSaber.PC.Views.{layout}.bsml\")]");
                if (start < 0) continue;
                int end = text.IndexOf("\n    }", start);
                return text.Substring(start, end - start);
            }
            throw new FileNotFoundException(layout);
        }

        private static HashSet<string> Named(string code, string attribute) => Regex.Matches(code, $"\\[{attribute}\\(\"([^\"]+)\"\\)\\]").Select(m => m.Groups[1].Value).ToHashSet();

        [Theory, MemberData(nameof(Layouts))]
        public void Everything_a_layout_names_is_in_its_code(string layout) {
            var code = Code(layout);
            HashSet<string> values = Named(code, "UIValue"), actions = Named(code, "UIAction"), ids = new HashSet<string>();
            foreach (var tag in Tags(layout))
                foreach (var a in tag.Attributes()) {
                    if (a.Value.StartsWith("~")) Assert.Contains(a.Value.Substring(1), values);
                    if (a.Name == "value") Assert.Contains(a.Value, values);
                    if (a.Name == "on-click") Assert.Contains(a.Value, actions);
                    if (a.Name == "id") ids.Add(a.Value);
                }
            Assert.Empty(Named(code, "UIComponent").Except(ids));
        }

        /// BSML listens for the property's name. The name the layout uses changes nothing on the screen.
        [Theory, MemberData(nameof(Layouts))]
        public void Changes_are_told_by_the_propertys_name(string layout) =>
            Assert.DoesNotMatch("NotifyPropertyChanged\\(\"|\"row-\\d\",", Code(layout));

        /// Without it a text keeps Unity's 100 by 100, and a group is 0 high
        [Theory, MemberData(nameof(Layouts))]
        public void Groups_give_their_children_a_height(string layout) {
            foreach (var tag in Tags(layout)) Assert.NotEqual("false", (string)tag.Attribute("child-control-height"));
        }

        /// `source` is the name of a file. A sprite is put in by the code (Textures.Put).
        [Theory, MemberData(nameof(Layouts))]
        public void Pictures_dont_take_a_sprite_as_their_source(string layout) {
            foreach (var tag in Tags(layout)) Assert.False(((string)tag.Attribute("source") ?? "").StartsWith("~"));
        }

        /// These have no size of their own, so BSML ignores it without a word
        [Theory, MemberData(nameof(Layouts))]
        public void Texts_arent_given_a_width_that_is_ignored(string layout) {
            foreach (var tag in Tags(layout).Where(t => t.Name == "text" || t.Name == "clickable-text" || t.Name == "text-page"))
                Assert.Null(tag.Attribute("preferred-width"));
        }
    }
}
