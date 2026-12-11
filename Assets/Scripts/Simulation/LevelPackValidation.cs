// Domino Spark: validation and merging of level files that did not ship with the
// app (over-the-air packs). Every level must replay its recorded solution through
// ChainReactionEngine to the exact event-log hash the generator recorded.

using System;
using System.Collections.Generic;

namespace DominoSpark.Simulation
{
    public static class LevelValidator
    {
        /// <summary>Highest level file format ("version" field) this build can play.</summary>
        public const int SupportedFormatVersion = 2;

        /// <summary>Replays the level's solution. Returns null when sound, else the reason.</summary>
        public static string Check(LevelDefinition level, ChainReactionEngine engine)
        {
            if (level == null) return "missing level";
            if (level.Expect == null) return $"level {level.Id}: no expectation recorded";
            if (level.Solution == null || level.Solution.Length == 0) return $"level {level.Id}: no solution";
            try
            {
                var result = engine.Simulate(level.Board, level.SolutionPlacements());
                if (!result.Success) return $"level {level.Id}: solution does not clear the board ({result.Reason})";
                if (result.Hash != level.Expect.Hash || result.Events.Count != level.Expect.Events)
                    return $"level {level.Id}: event hash {result.Hash} differs from expected {level.Expect.Hash}";
            }
            catch (Exception e)
            {
                return $"level {level.Id}: simulation threw {e.GetType().Name}: {e.Message}";
            }
            return null;
        }

        /// <summary>
        /// Parses a pack file and validates that it holds exactly levels first..last,
        /// uses this build's rules, and that every level replays to its hash.
        /// </summary>
        public static bool ValidatePack(string json, int first, int last, out LevelCatalog pack, out string error)
        {
            pack = null;
            try { pack = LevelCatalog.Parse(json); }
            catch (Exception e)
            {
                error = "unparseable pack: " + e.Message;
                return false;
            }
            if (pack.Version < 1 || pack.Version > SupportedFormatVersion)
            {
                error = $"level format {pack.Version} is not supported (max {SupportedFormatVersion})";
                return false;
            }
            if (!pack.RulesMatchEngine(out string mismatch))
            {
                error = "cascade rules differ from this build: " + mismatch;
                return false;
            }
            if (pack.Count != last - first + 1)
            {
                error = $"pack holds {pack.Count} levels, manifest says {first}-{last}";
                return false;
            }
            var engine = new ChainReactionEngine();
            for (int i = 0; i < pack.Count; i++)
            {
                var l = pack.Levels[i];
                if (l.Id != first + i)
                {
                    error = $"level #{i} has id {l.Id}, expected {first + i}";
                    return false;
                }
                error = Check(l, engine);
                if (error != null) return false;
            }
            error = null;
            return true;
        }
    }

    public static class LevelCatalogMerge
    {
        /// <summary>
        /// Appends extra levels after the catalog in id order. Ids already present are
        /// never overridden, and only levels that continue the id sequence without a
        /// gap are taken (a later pack waits until the pack before it is installed).
        /// Returns the number of levels added.
        /// </summary>
        public static int Merge(LevelCatalog catalog, IEnumerable<LevelDefinition> extra)
        {
            var pending = new SortedDictionary<int, LevelDefinition>();
            var have = new HashSet<int>();
            foreach (var l in catalog.Levels) have.Add(l.Id);
            foreach (var l in extra)
                if (l != null && !have.Contains(l.Id) && !pending.ContainsKey(l.Id)) pending[l.Id] = l;
            int last = 0;
            foreach (var l in catalog.Levels) last = Math.Max(last, l.Id);
            int added = 0;
            foreach (var kv in pending)
            {
                if (kv.Key != last + 1) break;
                catalog.Levels.Add(kv.Value);
                last = kv.Key;
                added++;
            }
            return added;
        }
    }
}
