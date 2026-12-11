// Domino Spark: the over-the-air manifest (GET {base}manifest.json).

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using DominoSpark.Simulation;

namespace DominoSpark.Meta.Remote
{
    public sealed class RemoteAsset
    {
        public string Url;
        public string Sha256;
        public long Bytes;
    }

    public sealed class RemotePack
    {
        public string Id;
        public int FirstLevel, LastLevel;
        public int LevelFormatVersion;
        public string MinAppVersion;
        public string Url;
        public string Sha256;
        public long Bytes;
    }

    public sealed class RemoteTheme
    {
        public string Id;
        public int Version;
        public int ThemeSchema;
        public string MinAppVersion;
        public string Url;
        public string Sha256;
        public long Bytes;
        public readonly List<RemoteAsset> Assets = new List<RemoteAsset>();
    }

    public sealed class RemoteManifest
    {
        private static readonly Regex IdPattern = new Regex("^[a-z0-9][a-z0-9_-]{0,47}$");
        private static readonly Regex ShaPattern = new Regex("^[0-9a-f]{64}$");

        public int Schema;
        public string Game;
        public string UpdatedAt;
        public string MinAppVersion;
        public readonly List<RemotePack> Packs = new List<RemotePack>();
        public readonly List<string> RetiredPacks = new List<string>();
        public readonly List<RemoteTheme> Themes = new List<RemoteTheme>();
        public readonly List<string> RetiredThemes = new List<string>();
        /// <summary>Entries that were dropped while parsing, with the reason.</summary>
        public readonly List<string> Skipped = new List<string>();

        public static bool IsValidId(string id) => id != null && IdPattern.IsMatch(id);
        public static bool IsValidSha(string sha) => sha != null && ShaPattern.IsMatch(sha);

        /// <summary>Parses and sanity-checks a manifest. Throws FormatException when unusable.</summary>
        public static RemoteManifest Parse(string json)
        {
            var root = MiniJson.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new FormatException("manifest root must be an object");
            var m = new RemoteManifest
            {
                Schema = MiniJson.Int(root, "schema"),
                Game = MiniJson.Str(root, "game"),
                UpdatedAt = MiniJson.Str(root, "updatedAt"),
                MinAppVersion = MiniJson.Str(root, "minAppVersion"),
            };
            if (m.Game != RemoteLevelConfig.GameId) throw new FormatException("manifest is for game '" + m.Game + "'");
            if (m.Schema != RemoteLevelConfig.ManifestSchema) throw new FormatException("unsupported manifest schema " + m.Schema);

            foreach (var item in MiniJson.List(root, "packs"))
            {
                if (!(item is Dictionary<string, object> o)) continue;
                var p = new RemotePack
                {
                    Id = MiniJson.Str(o, "id"),
                    FirstLevel = MiniJson.Int(o, "firstLevel"),
                    LastLevel = MiniJson.Int(o, "lastLevel"),
                    LevelFormatVersion = MiniJson.Int(o, "levelFormatVersion"),
                    MinAppVersion = MiniJson.Str(o, "minAppVersion"),
                    Url = MiniJson.Str(o, "url"),
                    Sha256 = MiniJson.Str(o, "sha256")?.ToLowerInvariant(),
                    Bytes = MiniJson.Long(o, "bytes"),
                };
                string bad = !IsValidId(p.Id) ? "bad id" :
                    p.FirstLevel < 1 || p.LastLevel < p.FirstLevel || p.LastLevel - p.FirstLevel >= 2000 ? "bad level range" :
                    string.IsNullOrEmpty(p.Url) ? "no url" :
                    !IsValidSha(p.Sha256) ? "bad sha256" :
                    p.Bytes <= 0 || p.Bytes > RemoteLevelConfig.MaxPackBytes ? "bad size" : null;
                if (bad != null) m.Skipped.Add($"pack {p.Id}: {bad}");
                else m.Packs.Add(p);
            }
            m.Packs.Sort((a, b) => a.FirstLevel.CompareTo(b.FirstLevel));
            foreach (var r in MiniJson.List(root, "retiredPacks")) if (r is string s && IsValidId(s)) m.RetiredPacks.Add(s);

            foreach (var item in MiniJson.List(root, "themes"))
            {
                if (!(item is Dictionary<string, object> o)) continue;
                var t = new RemoteTheme
                {
                    Id = MiniJson.Str(o, "id"),
                    Version = MiniJson.Int(o, "version"),
                    ThemeSchema = MiniJson.Int(o, "themeSchema"),
                    MinAppVersion = MiniJson.Str(o, "minAppVersion"),
                    Url = MiniJson.Str(o, "url"),
                    Sha256 = MiniJson.Str(o, "sha256")?.ToLowerInvariant(),
                    Bytes = MiniJson.Long(o, "bytes"),
                };
                string bad = !IsValidId(t.Id) ? "bad id" :
                    t.Version < 1 ? "bad version" :
                    string.IsNullOrEmpty(t.Url) ? "no url" :
                    !IsValidSha(t.Sha256) ? "bad sha256" :
                    t.Bytes <= 0 || t.Bytes > RemoteLevelConfig.MaxThemeJsonBytes ? "bad size" : null;
                foreach (var a in MiniJson.List(o, "assets"))
                {
                    if (!(a is Dictionary<string, object> ao)) continue;
                    var asset = new RemoteAsset { Url = MiniJson.Str(ao, "url"), Sha256 = MiniJson.Str(ao, "sha256")?.ToLowerInvariant(), Bytes = MiniJson.Long(ao, "bytes") };
                    if (bad == null)
                        bad = string.IsNullOrEmpty(asset.Url) ? "asset without url" :
                            !IsValidSha(asset.Sha256) ? "asset with bad sha256" :
                            asset.Bytes <= 0 || asset.Bytes > RemoteLevelConfig.MaxTextureBytes ? "asset larger than 2 MB" :
                            AssetFileName(asset.Url) == null ? "asset is not a .png/.jpg file" : null;
                    t.Assets.Add(asset);
                }
                if (bad == null && t.Assets.Count > RemoteLevelConfig.MaxTextureCount) bad = "too many assets";
                if (bad != null) m.Skipped.Add($"theme {t.Id}: {bad}");
                else m.Themes.Add(t);
            }
            foreach (var r in MiniJson.List(root, "retiredThemes")) if (r is string s && IsValidId(s)) m.RetiredThemes.Add(s);
            return m;
        }

        private static readonly Regex FilePattern = new Regex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}\\.(png|jpg|jpeg)$", RegexOptions.IgnoreCase);

        /// <summary>The local file name for an asset URL (its last path segment), or null when unsafe.</summary>
        public static string AssetFileName(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            int q = url.IndexOfAny(new[] { '?', '#' });
            if (q >= 0) url = url.Substring(0, q);
            string name = url.Substring(url.LastIndexOf('/') + 1);
            return FilePattern.IsMatch(name) && !name.Contains("..") ? name : null;
        }
    }
}
