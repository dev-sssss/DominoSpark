// Domino Spark: the one place that knows where over-the-air content lives and the
// limits it must respect. Contract: _design_spec/LEVEL_SERVICE_CONTRACT.md.

using System;
using UnityEngine;

namespace DominoSpark.Meta.Remote
{
    public static class RemoteLevelConfig
    {
        public const string DefaultBaseUrl = "https://sssss.co.in/domino-spark/levels/";
        /// <summary>Development builds only: `-levelsBaseUrl http://127.0.0.1:8765/` (Android: `-e unity "..."`).</summary>
        public const string BaseUrlArg = "-levelsBaseUrl";
        /// <summary>Development builds only: PlayerPrefs override of the base URL.</summary>
        public const string BaseUrlPrefsKey = "domino_spark_levels_base_url";

        public const string ManifestFile = "manifest.json";
        public const string GameId = "domino-spark";
        public const int ManifestSchema = 1;
        public const int TimeoutSeconds = 10;
        public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
        /// <summary>A check is also triggered when the player is this close to the last level.</summary>
        public const int LookaheadLevels = 20;

        public const string LevelsFolder = "remote_levels";
        public const string ThemesFolder = "remote_themes";

        public const long MaxManifestBytes = 512 * 1024;
        public const long MaxPackBytes = 16 * 1024 * 1024;
        public const long MaxThemeJsonBytes = 64 * 1024;
        public const long MaxTextureBytes = 2 * 1024 * 1024;
        public const int MaxTexturePixels = 2048;
        public const int MaxTextureCount = 4;

        /// <summary>The base URL in effect, with the development overrides applied.</summary>
        public static string BaseUrl =>
            ResolveBaseUrl(Debug.isDebugBuild, Environment.GetCommandLineArgs(), PlayerPrefs.GetString(BaseUrlPrefsKey, ""));

        /// <summary>True when a development override replaced the production base URL.</summary>
        public static bool IsOverridden => BaseUrl != DefaultBaseUrl;

        public static string ResolveBaseUrl(bool developmentBuild, string[] args, string prefsValue)
        {
            string url = null;
            if (developmentBuild)
            {
                if (!string.IsNullOrEmpty(prefsValue)) url = prefsValue.Trim();
                for (int i = 0; args != null && i + 1 < args.Length; i++)
                    if (args[i] == BaseUrlArg) url = args[i + 1].Trim();
            }
            if (string.IsNullOrEmpty(url) || !IsAllowedUrl(url, developmentBuild)) return DefaultBaseUrl;
            return url.EndsWith("/") ? url : url + "/";
        }

        /// <summary>Release builds only talk https; development builds may use http for local testing.</summary>
        public static bool IsAllowedUrl(string url, bool developmentBuild)
        {
            if (string.IsNullOrEmpty(url)) return false;
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return true;
            return developmentBuild && url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Resolves a manifest `url`: relative to the base URL, or an absolute URL.</summary>
        public static string Combine(string baseUrl, string url)
        {
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return url;
            return baseUrl + url.TrimStart('/');
        }
    }

    /// <summary>Numeric dotted version comparison ("1.10.0" > "1.9").</summary>
    public static class AppVersion
    {
        public static int Compare(string a, string b)
        {
            var pa = (a ?? "0").Split('.');
            var pb = (b ?? "0").Split('.');
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                int x = i < pa.Length ? Leading(pa[i]) : 0;
                int y = i < pb.Length ? Leading(pb[i]) : 0;
                if (x != y) return x.CompareTo(y);
            }
            return 0;
        }

        /// <summary>True when the app is at least `minimum` (empty minimum = always).</summary>
        public static bool Satisfies(string app, string minimum) => string.IsNullOrEmpty(minimum) || Compare(app, minimum) >= 0;

        private static int Leading(string s)
        {
            int n = 0, i = 0;
            while (i < s.Length && char.IsDigit(s[i]) && n < 100000000) n = n * 10 + (s[i++] - '0');
            return n;
        }
    }
}
