// Domino Spark: level catalogue loader for Assets/Resources/Levels/domino_levels.json.
// Uses a small self-contained JSON reader so the simulation assembly stays
// engine-free (UnityEngine.JsonUtility cannot be used outside Unity).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DominoSpark.Simulation
{
    public sealed class LevelCatalog
    {
        public int Version;
        public int Seed;
        public int RulesVersion;
        public readonly Dictionary<string, long> Rules = new Dictionary<string, long>();
        public readonly List<LevelDefinition> Levels = new List<LevelDefinition>();

        public int Count => Levels.Count;

        public LevelDefinition Get(int id)
        {
            int i = id - 1;
            if (i >= 0 && i < Levels.Count && Levels[i].Id == id) return Levels[i];
            foreach (var l in Levels) if (l.Id == id) return l;
            return null;
        }

        /// <summary>True when the file was generated with the rules this build simulates.</summary>
        public bool RulesMatchEngine(out string mismatch)
        {
            mismatch = null;
            // Rules v2 only added joins, so v1 files simulate identically and stay loadable.
            if (!Rules.TryGetValue("version", out long fileVersion) || fileVersion < 1 || fileVersion > CascadeRules.Version)
            {
                mismatch = "version";
                return false;
            }
            var expected = new Dictionary<string, long>
            {
                { "dominoDelay", CascadeRules.DominoDelay },
                { "boosterDelay", CascadeRules.BoosterDelay },
                { "fuseDelay", CascadeRules.FuseDelay },
                { "blastDelay", CascadeRules.BlastDelay },
                { "switchLatency", CascadeRules.SwitchLatency },
                { "maxTick", CascadeRules.MaxTick },
            };
            if (fileVersion >= 2)
            {
                expected["springDelay"] = CascadeRules.SpringDelay;
                expected["springDist"] = CascadeRules.SpringDist;
                expected["capacitorDelay"] = CascadeRules.CapacitorDelay;
                expected["warpDelay"] = CascadeRules.WarpDelay;
            }
            foreach (var kv in expected)
            {
                if (!Rules.TryGetValue(kv.Key, out long v) || v != kv.Value)
                {
                    mismatch = kv.Key;
                    return false;
                }
            }
            return true;
        }

        public static LevelCatalog Parse(string json)
        {
            var root = MiniJson.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new FormatException("level file root must be an object");
            if (MiniJson.Str(root, "format") != "domino-spark-levels")
                throw new FormatException("not a Domino Spark level file");
            var cat = new LevelCatalog
            {
                Version = MiniJson.Int(root, "version"),
                Seed = MiniJson.Int(root, "seed"),
            };
            if (root.TryGetValue("rules", out object rulesObj) && rulesObj is Dictionary<string, object> rules)
            {
                foreach (var kv in rules) cat.Rules[kv.Key] = Convert.ToInt64(kv.Value, CultureInfo.InvariantCulture);
                cat.RulesVersion = (int)(cat.Rules.TryGetValue("version", out long rv) ? rv : 0);
            }
            foreach (var item in MiniJson.List(root, "levels"))
                cat.Levels.Add(ParseLevel((Dictionary<string, object>)item));
            return cat;
        }

        public static LevelDefinition ParseLevel(Dictionary<string, object> o)
        {
            int w = MiniJson.Int(o, "w"), h = MiniJson.Int(o, "h");
            var rows = new List<string>();
            foreach (var r in MiniJson.List(o, "rows")) rows.Add((string)r);
            var level = new LevelDefinition
            {
                Id = MiniJson.Int(o, "id"),
                Difficulty = MiniJson.Int(o, "difficulty"),
                Board = Board.FromRows(w, h, rows),
                Branches = MiniJson.Int(o, "branches", 1),
                Boosters = MiniJson.Int(o, "boosters"),
                Firecrackers = MiniJson.Int(o, "firecrackers"),
                FuseRace = MiniJson.Bool(o, "fuseRace"),
            };
            var tray = new List<TrayPiece>();
            foreach (Dictionary<string, object> t in MiniJson.List(o, "tray"))
                tray.Add(new TrayPiece(TileKinds.FromChar(MiniJson.Str(t, "k")[0]), MiniJson.Int(t, "m")));
            level.Tray = tray.ToArray();

            var sol = new List<SolutionStep>();
            foreach (Dictionary<string, object> s in MiniJson.List(o, "solution"))
                sol.Add(new SolutionStep { Slot = MiniJson.Int(s, "slot"), Tray = MiniJson.Int(s, "tray"), Mask = MiniJson.Int(s, "m") });
            level.Solution = sol.ToArray();

            var gates = new List<GateInfo>();
            foreach (Dictionary<string, object> g in MiniJson.List(o, "gates"))
                gates.Add(new GateInfo
                {
                    Color = MiniJson.Int(g, "c"),
                    SwitchTick = MiniJson.Int(g, "switchTick"),
                    GateTick = MiniJson.Int(g, "gateTick"),
                    Slack = MiniJson.Int(g, "slack"),
                });
            level.Gates = gates.ToArray();

            if (o.TryGetValue("expect", out object ex) && ex is Dictionary<string, object> e)
            {
                level.Expect = new LevelExpectation
                {
                    Targets = MiniJson.Int(e, "targets"),
                    LastTick = MiniJson.Int(e, "lastTick"),
                    CrownTick = MiniJson.Int(e, "crownTick"),
                    Events = MiniJson.Int(e, "events"),
                    Hash = (uint)MiniJson.Long(e, "hash"),
                };
            }
            if (o.TryGetValue("analysis", out object an) && an is Dictionary<string, object> a)
            {
                level.Placements = MiniJson.Long(a, "placements");
                level.SolverNodes = MiniJson.Int(a, "nodes");
            }
            return level;
        }
    }

    /// <summary>
    /// Minimal JSON reader: objects become Dictionary&lt;string, object&gt;, arrays
    /// List&lt;object&gt;, integers long, other numbers double.
    /// </summary>
    public static class MiniJson
    {
        public static object Parse(string text)
        {
            int i = 0;
            object v = ReadValue(text, ref i);
            SkipWs(text, ref i);
            if (i != text.Length) throw new FormatException("trailing characters at " + i);
            return v;
        }

        public static int Int(Dictionary<string, object> o, string key, int fallback = 0) =>
            o.TryGetValue(key, out object v) && v != null ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : fallback;

        public static long Long(Dictionary<string, object> o, string key, long fallback = 0) =>
            o.TryGetValue(key, out object v) && v != null ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : fallback;

        public static bool Bool(Dictionary<string, object> o, string key) =>
            o.TryGetValue(key, out object v) && v is bool b && b;

        public static string Str(Dictionary<string, object> o, string key) =>
            o.TryGetValue(key, out object v) ? v as string : null;

        public static List<object> List(Dictionary<string, object> o, string key) =>
            o.TryGetValue(key, out object v) && v is List<object> l ? l : new List<object>();

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\n' || s[i] == '\r' || s[i] == '\t')) i++;
        }

        private static object ReadValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("unexpected end of JSON");
            char c = s[i];
            switch (c)
            {
                case '{': return ReadObject(s, ref i);
                case '[': return ReadArray(s, ref i);
                case '"': return ReadString(s, ref i);
                case 't': Expect(s, ref i, "true"); return true;
                case 'f': Expect(s, ref i, "false"); return false;
                case 'n': Expect(s, ref i, "null"); return null;
                default: return ReadNumber(s, ref i);
            }
        }

        private static void Expect(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
                throw new FormatException("expected '" + word + "' at " + i);
            i += word.Length;
        }

        private static Dictionary<string, object> ReadObject(string s, ref int i)
        {
            var o = new Dictionary<string, object>();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return o; }
            while (true)
            {
                SkipWs(s, ref i);
                string key = ReadString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("expected ':' at " + i);
                i++;
                o[key] = ReadValue(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return o; }
                throw new FormatException("expected ',' or '}' at " + i);
            }
        }

        private static List<object> ReadArray(string s, ref int i)
        {
            var list = new List<object>();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ReadValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return list; }
                throw new FormatException("expected ',' or ']' at " + i);
            }
        }

        private static string ReadString(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("expected string at " + i);
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16));
                        i += 4;
                        break;
                    default: throw new FormatException("bad escape at " + i);
                }
            }
            throw new FormatException("unterminated string");
        }

        private static object ReadNumber(string s, ref int i)
        {
            int start = i;
            bool isFloat = false;
            while (i < s.Length)
            {
                char c = s[i];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+') { i++; continue; }
                if (c == '.' || c == 'e' || c == 'E') { isFloat = true; i++; continue; }
                break;
            }
            string num = s.Substring(start, i - start);
            if (num.Length == 0) throw new FormatException("unexpected character at " + start);
            if (!isFloat && long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) return l;
            return double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
