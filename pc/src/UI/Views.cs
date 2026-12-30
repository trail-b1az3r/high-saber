// What BSML's layouts need to follow the code. BSML looks for the name of the property (Row0), not for the name the layout uses (row-0).
using System;
using System.Linq;
using BeatSaberMarkupLanguage.Attributes;

namespace HighSaber.PC.UI {
    internal static class Views {
        /// The properties a view shows in its layout
        public static string[] Shown(Type view) => view.GetProperties().Where(p => p.GetCustomAttributes(typeof(UIValue), true).Length > 0).Select(p => p.Name).ToArray();
    }
}
