// Which modifiers change what a map is worth. As quest/src/ui/modifiers.cpp: one life, four lives and the like change nothing, and No Fail only counts once it was needed.
using System;
using System.Linq;

namespace HighSaber.PC.Server {
    public static class ModifierList {
        private static readonly string[] Without = { "IF", "BE", "CS", "NF" };

        /// "IF,DA,NF,SF" → "DA,SF"
        public static string Scoring(string all) => string.Join(",", (all ?? "").Split(',').Where(m => m.Length > 0 && !Without.Contains(m, StringComparer.Ordinal)));
    }
}
