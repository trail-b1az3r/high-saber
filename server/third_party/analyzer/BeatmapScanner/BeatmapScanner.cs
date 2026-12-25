using Analyzer.BeatmapScanner.Algorithm;
using Analyzer.BeatmapScanner.Data;
using beatleader_analyzer.BeatmapScanner.Data;
using Parser.Map.Difficulty.V3.Grid;
using System.Collections.Generic;
using System.Linq;
using static beatleader_analyzer.BeatmapScanner.Helper.Common;

namespace Analyzer.BeatmapScanner
{
    internal class BeatmapScanner
    {
        public static Ratings Analyzer(List<Note> notes, List<Chain> chains, List<Bomb> bombs, List<Wall> walls, Modifiers modifiers)
        {
            List<Cube> cubes = [];
            
            foreach (var note in notes)
            {
                var cube = new Cube(note);
                cubes.Add(cube);
            }

            cubes.Sort((a, b) =>
            {
                int cmp = a.BpmTime.CompareTo(b.BpmTime);
                if (cmp != 0) return cmp;

                cmp = a.Type.CompareTo(b.Type);
                if (cmp != 0) return cmp;

                cmp = a.X.CompareTo(b.X);
                if (cmp != 0) return cmp;

                cmp = a.Y.CompareTo(b.Y);
                if (cmp != 0) return cmp;

                return a.CutDirection.CompareTo(b.CutDirection);
            });

            foreach (var chain in chains)
            {
                var found = cubes.FirstOrDefault(x => x.BpmTime == chain.BpmTime && x.Type == chain.Color && x.X == chain.x && x.Y == chain.y && x.CutDirection == chain.CutDirection);
                if (found != null)
                {
                    found.Chain = true;
                    found.NoLinks = chain.SliceCount < 2;
                    found.TailLine = chain.tx;
                    found.TailLayer = chain.ty;
                    found.TailCutDirection = chain.TailCutDirection;
                    found.TailDirection = Mod(DirectionToDegree[chain.TailCutDirection], 360);
                    found.Squish = chain.Squish;
                }
            }

            var red = cubes.Where(c => c.Type == 0).ToList();
            var blue = cubes.Where(c => c.Type == 1).ToList();

            return AnalyzeMap.UseAlgorithm(red, blue, modifiers, walls, bombs);
        }
    }
}
