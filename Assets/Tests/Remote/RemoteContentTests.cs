// Domino Spark: EditMode tests for over-the-air level packs and themes, driven
// synchronously through a fake IHttpClient.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DominoSpark.Meta;
using DominoSpark.Meta.Remote;
using DominoSpark.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace DominoSpark.Tests
{
    public sealed class FakeHttp : IHttpClient
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
        public readonly List<string> Requests = new List<string>();
        public string ETag = "\"v1\"";
        public bool Offline;
        public string LastIfNoneMatch;

        public void Get(string url, string ifNoneMatch, int timeoutSeconds, long maxBytes, Action<HttpResult> done)
        {
            Requests.Add(url);
            if (url.EndsWith("manifest.json")) LastIfNoneMatch = ifNoneMatch;
            if (Offline) { done(new HttpResult { Error = "Cannot resolve destination host" }); return; }
            if (url.EndsWith("manifest.json") && !string.IsNullOrEmpty(ifNoneMatch) && ifNoneMatch == ETag)
            {
                done(new HttpResult { Status = 304, ETag = ETag });
                return;
            }
            if (!Files.TryGetValue(url, out var body)) { done(new HttpResult { Status = 404 }); return; }
            done(new HttpResult { Status = 200, Body = body, ETag = url.EndsWith("manifest.json") ? ETag : null });
        }
    }

    public class RemoteContentTests
    {
        private const string Base = "https://cdn.test/domino-spark/levels/";
        private static string packJson;
        private string root;
        private DateTime now;

        private static string PackJson => packJson ??= File.ReadAllText(Path.Combine(Application.dataPath, "..", "LevelPacks", "packs", "pack-0001.json"));

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "ds_remote_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        private RemoteContentService Service(FakeHttp http, string appVersion = "1.0.0") =>
            new RemoteContentService(http, new InlineWorkRunner(), root, Base, appVersion, () => now) { IsBuiltInTheme = ThemeLibrary.IsBuiltIn };

        private static string Sha(byte[] b) => RemoteContentService.Sha256Hex(b);

        private static string PackEntry(byte[] body, string id = "pack-0001", int first = 501, int last = 600, int format = 2, string minApp = "1.0.0", string sha = null) =>
            $"{{\"id\":\"{id}\",\"firstLevel\":{first},\"lastLevel\":{last},\"levelFormatVersion\":{format},\"minAppVersion\":\"{minApp}\"," +
            $"\"url\":\"packs/{id}.json\",\"sha256\":\"{sha ?? Sha(body)}\",\"bytes\":{body.Length}}}";

        private static string Manifest(string packs = "", string themes = "", string retiredPacks = "", string retiredThemes = "", string minApp = "1.0.0") =>
            "{\"schema\":1,\"game\":\"domino-spark\",\"updatedAt\":\"2026-12-11T00:00:00Z\",\"minAppVersion\":\"" + minApp + "\"," +
            "\"packs\":[" + packs + "],\"retiredPacks\":[" + retiredPacks + "],\"themes\":[" + themes + "],\"retiredThemes\":[" + retiredThemes + "]}";

        private static FakeHttp Serve(string manifest, params (string url, byte[] body)[] files)
        {
            var http = new FakeHttp();
            http.Files[Base + "manifest.json"] = Encoding.UTF8.GetBytes(manifest);
            foreach (var f in files) http.Files[Base + f.url] = f.body;
            return http;
        }

        private static RemoteCheckResult Run(RemoteContentService s, bool force = false)
        {
            RemoteCheckResult result = null;
            s.Check(r => result = r, force);
            Assert.IsNotNull(result, "check must complete synchronously with the fake backend");
            Assert.IsFalse(s.Busy);
            return result;
        }

        // ------------------------------------------------------------------ manifest
        [Test]
        public void Manifest_ParsesPacksThemesAndSkipsBadEntries()
        {
            string sha = new string('a', 64);
            var m = RemoteManifest.Parse(Manifest(
                $"{{\"id\":\"pack-0002\",\"firstLevel\":601,\"lastLevel\":700,\"levelFormatVersion\":2,\"url\":\"packs/pack-0002.json\",\"sha256\":\"{sha}\",\"bytes\":10}}," +
                $"{{\"id\":\"pack-0001\",\"firstLevel\":501,\"lastLevel\":600,\"levelFormatVersion\":2,\"url\":\"https://other.test/p1.json\",\"sha256\":\"{sha.ToUpperInvariant()}\",\"bytes\":10}}," +
                $"{{\"id\":\"../evil\",\"firstLevel\":1,\"lastLevel\":2,\"levelFormatVersion\":2,\"url\":\"x\",\"sha256\":\"{sha}\",\"bytes\":10}}",
                $"{{\"id\":\"sunset-arcade\",\"version\":2,\"themeSchema\":1,\"url\":\"themes/s.json\",\"sha256\":\"{sha}\",\"bytes\":100," +
                $"\"assets\":[{{\"url\":\"themes/s/bg.png\",\"sha256\":\"{sha}\",\"bytes\":50}}]}}," +
                $"{{\"id\":\"huge\",\"version\":1,\"themeSchema\":1,\"url\":\"themes/h.json\",\"sha256\":\"{sha}\",\"bytes\":100," +
                $"\"assets\":[{{\"url\":\"themes/h/bg.png\",\"sha256\":\"{sha}\",\"bytes\":3000000}}]}}",
                "\"pack-0000\"", "\"old-theme\""));
            Assert.AreEqual(2, m.Packs.Count);
            Assert.AreEqual("pack-0001", m.Packs[0].Id, "packs are ordered by first level");
            Assert.AreEqual(sha, m.Packs[0].Sha256, "sha256 is normalised to lower case");
            Assert.AreEqual("https://other.test/p1.json", RemoteLevelConfig.Combine(Base, m.Packs[0].Url));
            Assert.AreEqual(Base + "packs/pack-0002.json", RemoteLevelConfig.Combine(Base, m.Packs[1].Url));
            Assert.AreEqual(1, m.Themes.Count);
            Assert.AreEqual(2, m.Themes[0].Version);
            Assert.AreEqual("bg.png", RemoteManifest.AssetFileName(m.Themes[0].Assets[0].Url));
            Assert.AreEqual(2, m.Skipped.Count, "the path-traversal id and the 3 MB texture are dropped");
            CollectionAssert.AreEqual(new[] { "pack-0000" }, m.RetiredPacks);
            CollectionAssert.AreEqual(new[] { "old-theme" }, m.RetiredThemes);

            Assert.Throws<FormatException>(() => RemoteManifest.Parse(Manifest().Replace("domino-spark", "other-game")));
            Assert.Throws<FormatException>(() => RemoteManifest.Parse(Manifest().Replace("\"schema\":1", "\"schema\":2")));
            Assert.Throws<FormatException>(() => RemoteManifest.Parse("{not json"));
        }

        [Test]
        public void Config_BaseUrlOverrideOnlyInDevelopmentBuilds()
        {
            var args = new[] { "app", "-levelsBaseUrl", "http://127.0.0.1:8765" };
            Assert.AreEqual("http://127.0.0.1:8765/", RemoteLevelConfig.ResolveBaseUrl(true, args, ""));
            Assert.AreEqual(RemoteLevelConfig.DefaultBaseUrl, RemoteLevelConfig.ResolveBaseUrl(false, args, "https://x.test/"));
            Assert.AreEqual("https://x.test/", RemoteLevelConfig.ResolveBaseUrl(true, new string[0], "https://x.test/"));
            Assert.IsFalse(RemoteLevelConfig.IsAllowedUrl("http://cdn.test/a.json", false), "release builds are https-only");
            Assert.IsTrue(AppVersion.Compare("1.10.0", "1.9") > 0);
            Assert.IsTrue(AppVersion.Satisfies("1.0.0", "1.0"));
            Assert.IsFalse(AppVersion.Satisfies("1.0.0", "1.0.1"));
        }

        // ------------------------------------------------------------------ packs
        [Test]
        public void Pack_DownloadsValidatesStoresAndReloads()
        {
            var body = Encoding.UTF8.GetBytes(PackJson);
            var http = Serve(Manifest(PackEntry(body)), ("packs/pack-0001.json", body));
            var s = Service(http);
            var r = Run(s);
            Assert.IsEmpty(r.Errors, string.Join("\n", r.Errors));
            Assert.AreEqual(100, r.NewLevels.Count);
            Assert.AreEqual(501, r.NewLevels[0].Id);
            Assert.IsTrue(File.Exists(Path.Combine(root, "remote_levels", "pack-0001.json")));
            Assert.IsFalse(File.Exists(Path.Combine(root, "remote_levels", "pack-0001.json.tmp")));

            // A fresh service (next app start) loads it from disk.
            var levels = Service(new FakeHttp { Offline = true }).LoadInstalledLevels();
            Assert.AreEqual(100, levels.Count);
            Assert.AreEqual(600, levels[99].Id);

            // Throttled for 6 hours; afterwards a conditional request gets 304 and downloads nothing.
            http.Requests.Clear();
            Assert.IsTrue(Run(s).Skipped);
            Assert.IsEmpty(http.Requests);
            now = now.AddHours(6.1);
            var again = Run(s);
            Assert.IsTrue(again.NotModified);
            Assert.AreEqual("\"v1\"", http.LastIfNoneMatch);
            Assert.AreEqual(1, http.Requests.Count, "installed packs are not downloaded again");
        }

        [Test]
        public void Pack_VersionGatingSkipsWithoutDownloading()
        {
            var body = Encoding.UTF8.GetBytes(PackJson);
            var http = Serve(Manifest(PackEntry(body, format: LevelValidator.SupportedFormatVersion + 1) + "," +
                                      PackEntry(body, id: "pack-0002", first: 601, last: 700, minApp: "9.0.0")),
                ("packs/pack-0001.json", body), ("packs/pack-0002.json", body));
            var r = Run(Service(http));
            Assert.IsEmpty(r.NewLevels);
            Assert.AreEqual(1, http.Requests.Count, "only the manifest was fetched");
            Assert.IsTrue(r.Errors.Any(e => e.Contains("level format")));
            Assert.IsTrue(r.Errors.Any(e => e.Contains("needs app 9.0.0")));

            // A manifest-wide minimum app version gates everything.
            http = Serve(Manifest(PackEntry(body), minApp: "2.0.0"), ("packs/pack-0001.json", body));
            now = now.AddDays(1);
            r = Run(new RemoteContentService(http, new InlineWorkRunner(), Path.Combine(root, "b"), Base, "1.0.0", () => now));
            Assert.IsEmpty(r.NewLevels);
            Assert.AreEqual(1, http.Requests.Count);
        }

        [Test]
        public void Pack_HashOrSizeMismatchIsRejected()
        {
            var body = Encoding.UTF8.GetBytes(PackJson);
            var http = Serve(Manifest(PackEntry(body, sha: new string('0', 64))), ("packs/pack-0001.json", body));
            var r = Run(Service(http));
            Assert.IsEmpty(r.NewLevels);
            Assert.IsTrue(r.Errors.Any(e => e.Contains("sha256")), string.Join("\n", r.Errors));
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "remote_levels")) && Directory.GetFiles(Path.Combine(root, "remote_levels")).Length > 0);

            var truncated = body.Take(body.Length - 10).ToArray();
            http.Files[Base + "packs/pack-0001.json"] = truncated;
            http.Files[Base + "manifest.json"] = Encoding.UTF8.GetBytes(Manifest(PackEntry(body)));
            http.ETag = "\"v2\"";
            now = now.AddHours(7);
            r = Run(Service(http));
            Assert.IsEmpty(r.NewLevels);
            Assert.IsTrue(r.Errors.Any(e => e.Contains("size")), string.Join("\n", r.Errors));
        }

        [Test]
        public void Pack_WithOneInvalidLevelIsRejectedWhole()
        {
            // Corrupt one level's recorded hash; the file itself is intact (sha256 matches the manifest).
            int n = 0;
            string bad = Regex.Replace(PackJson, "\"hash\":(\\d+)", m => n++ == 42 ? "\"hash\":" + (long.Parse(m.Groups[1].Value) ^ 1) : m.Value);
            var body = Encoding.UTF8.GetBytes(bad);
            var http = Serve(Manifest(PackEntry(body)), ("packs/pack-0001.json", body));
            var s = Service(http);
            var r = Run(s);
            Assert.IsEmpty(r.NewLevels);
            Assert.IsTrue(r.Errors.Any(e => e.Contains("level 543")), string.Join("\n", r.Errors));
            Assert.IsEmpty(s.LoadInstalledLevels());
            Assert.Contains(Sha(body), s.State.rejected);

            // A known-bad file is not downloaded again.
            http.Requests.Clear();
            now = now.AddHours(7);
            http.ETag = "\"v2\"";
            Run(s);
            Assert.AreEqual(1, http.Requests.Count);

            // Wrong level range is also rejected.
            Assert.IsFalse(LevelValidator.ValidatePack(PackJson, 502, 601, out _, out string err));
            StringAssert.Contains("expected 502", err);
        }

        [Test]
        public void Merge_AppendsInOrderNeverOverridesAndStopsAtGaps()
        {
            var cat = LevelCatalog.Parse(PackJson);           // 501..600 stands in for the bundle
            var bundled550 = cat.Get(550);
            var extra = LevelCatalog.Parse(PackJson).Levels;   // same ids: must be ignored
            Assert.AreEqual(0, LevelCatalogMerge.Merge(cat, extra));
            Assert.AreSame(bundled550, cat.Get(550));

            LevelDefinition L(int id) { var l = LevelCatalog.Parse(PackJson).Levels[0]; l.Id = id; return l; }
            int added = LevelCatalogMerge.Merge(cat, new[] { L(603), L(601), L(602), L(605) });
            Assert.AreEqual(3, added, "604 is missing, so 605 waits");
            CollectionAssert.AreEqual(Enumerable.Range(501, 103).ToArray(), cat.Levels.Select(l => l.Id).ToArray());
            Assert.AreEqual(603, cat.Get(603).Id);
        }

        [Test]
        public void Offline_KeepsInstalledContentAndRetriesNextStart()
        {
            var body = Encoding.UTF8.GetBytes(PackJson);
            var http = Serve(Manifest(PackEntry(body)), ("packs/pack-0001.json", body));
            Run(Service(http));

            var offline = new FakeHttp { Offline = true };
            var s = Service(offline);
            now = now.AddDays(2);
            var r = Run(s);
            Assert.IsTrue(r.Offline);
            Assert.IsEmpty(r.NewLevels);
            Assert.AreEqual(100, s.LoadInstalledLevels().Count, "installed packs still load offline");
            Assert.IsTrue(s.IsCheckDue, "a failed check does not start the 6 hour throttle");
            Assert.IsFalse(Run(s).Skipped);
        }

        [Test]
        public void RetiredPack_IsDeletedAndHidden()
        {
            var body = Encoding.UTF8.GetBytes(PackJson);
            var http = Serve(Manifest(PackEntry(body)), ("packs/pack-0001.json", body));
            var s = Service(http);
            Run(s);
            http.Files[Base + "manifest.json"] = Encoding.UTF8.GetBytes(Manifest(retiredPacks: "\"pack-0001\""));
            http.ETag = "\"v2\"";
            now = now.AddHours(7);
            var r = Run(s);
            CollectionAssert.AreEqual(new[] { "pack-0001" }, r.RetiredPacks);
            Assert.IsEmpty(s.LoadInstalledLevels());
        }

        // ------------------------------------------------------------------ themes
        private static string ThemeJson(string id = "sunset-test", int version = 1, int price = 0, string extra = null) =>
            "{\"schema\":1,\"id\":\"" + id + "\",\"name\":\"Sunset Test\",\"version\":" + version + ",\"price\":" + price + "," +
            "\"palette\":{\"tileA\":\"#FF8800\"},\"style\":{\"pipStyle\":\"neon_dot\",\"tileBevel\":\"soft\",\"joinLook\":\"candy_gold\",\"pillShape\":\"capsule\"}" +
            (extra ?? "") + "}";

        private static byte[] Png(int size = 8)
        {
            var tex = new Texture2D(size, size);
            var bytes = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            return bytes;
        }

        [Test]
        public void Theme_BuiltInsValidateAndBadFieldsAreRejected()
        {
            foreach (var t in ThemeLibrary.All)
                if (!t.IsRemote) Assert.IsNull(ThemeValidator.Validate(t), t.id);

            Assert.IsNotNull(ThemeValidator.Parse(ThemeJson(), out string err), err);
            Assert.IsNull(ThemeValidator.Parse(ThemeJson().Replace("#FF8800", "orange-ish"), out err));
            StringAssert.Contains("palette.tileA", err);
            Assert.IsNull(ThemeValidator.Parse(ThemeJson(extra: ",\"post\":{\"bloom\":50}"), out err));
            StringAssert.Contains("post.bloom", err);
            Assert.IsNull(ThemeValidator.Parse(ThemeJson().Replace("neon_dot", "shader_hack"), out err));
            StringAssert.Contains("pipStyle", err);
            Assert.IsNull(ThemeValidator.Parse(ThemeJson().Replace("\"schema\":1", "\"schema\":2"), out err));
            Assert.IsNull(ThemeValidator.Parse(ThemeJson(id: "Bad Id!"), out err));
            Assert.IsNull(ThemeValidator.Parse(ThemeJson(extra: ",\"textures\":[{\"slot\":\"shader\",\"url\":\"a.png\"}]"), out err));
            Assert.IsNull(ThemeValidator.Parse(ThemeJson(extra: ",\"textures\":[{\"slot\":\"background\",\"url\":\"a.exe\"}]"), out err));
            Assert.IsNull(ThemeValidator.Parse("{\"schema\":", out err));
        }

        [Test]
        public void Theme_FallbackToJuicyToyboxWhenMissingOrRetired()
        {
            Assert.AreEqual(ThemeLibrary.DefaultId, ThemeLibrary.Resolve("no-such-theme").id);
            Assert.AreEqual(ThemeLibrary.DefaultId, ThemeLibrary.Resolve(null).id);
            Assert.IsFalse(ThemeLibrary.Unregister(ThemeLibrary.DefaultId), "built-ins cannot be retired");
            Assert.IsFalse(ThemeLibrary.RegisterRemote(ThemeValidator.Parse(ThemeJson(id: "neon_electro_pop"), out _)), "built-ins cannot be replaced");

            var remote = ThemeValidator.Parse(ThemeJson(id: "fallback-test"), out _);
            Assert.IsTrue(ThemeLibrary.RegisterRemote(remote));
            Assert.AreEqual("fallback-test", ThemeLibrary.Resolve("fallback-test").id);
            Assert.IsTrue(ThemeLibrary.Unregister("fallback-test"));
            Assert.AreEqual(ThemeLibrary.DefaultId, ThemeLibrary.Resolve("fallback-test").id);
        }

        [Test]
        public void Theme_DownloadsWithAssetUpdatesAndRetires()
        {
            var png = Png();
            string assetUrl = "themes/sunset-test-v1/bg.png";
            byte[] Doc(int v) => Encoding.UTF8.GetBytes(ThemeJson(version: v, price: 250,
                extra: ",\"textures\":[{\"slot\":\"background\",\"url\":\"" + assetUrl + "\",\"sha256\":\"" + Sha(png) + "\"}]"));
            string Entry(byte[] doc, int v, int schema = 1, string assetSha = null) =>
                $"{{\"id\":\"sunset-test\",\"version\":{v},\"themeSchema\":{schema},\"minAppVersion\":\"1.0.0\",\"url\":\"themes/sunset-test-v{v}.json\"," +
                $"\"sha256\":\"{Sha(doc)}\",\"bytes\":{doc.Length},\"assets\":[{{\"url\":\"{assetUrl}\",\"sha256\":\"{assetSha ?? Sha(png)}\",\"bytes\":{png.Length}}}]}}";

            var v1 = Doc(1);
            // Unknown schema: skipped without downloading.
            var http = Serve(Manifest(themes: Entry(v1, 1, schema: 2)), ("themes/sunset-test-v1.json", v1), (assetUrl, png));
            var s = Service(http);
            Assert.IsEmpty(Run(s).NewThemes);
            Assert.AreEqual(1, http.Requests.Count);

            // Asset hash mismatch: the whole theme is rejected.
            http.Files[Base + "manifest.json"] = Encoding.UTF8.GetBytes(Manifest(themes: Entry(v1, 1, assetSha: new string('b', 64))));
            http.ETag = "\"v2\""; now = now.AddHours(7);
            Assert.IsEmpty(Run(s).NewThemes);
            Assert.IsEmpty(s.LoadInstalledThemes());

            // Good theme installs with its texture.
            http.Files[Base + "manifest.json"] = Encoding.UTF8.GetBytes(Manifest(themes: Entry(v1, 1)));
            http.ETag = "\"v3\""; now = now.AddHours(7);
            var r = Run(s);
            Assert.AreEqual(1, r.NewThemes.Count, string.Join("\n", r.Errors));
            var installed = s.LoadInstalledThemes().Single();
            Assert.AreEqual(250, installed.Theme.price);
            Assert.IsTrue(File.Exists(installed.TextureFiles["background"]));
            var tex = RemoteContentManager.LoadTexture(installed.TextureFiles["background"]);
            Assert.IsNotNull(tex);
            UnityEngine.Object.DestroyImmediate(tex);

            // A higher version replaces it.
            var v2 = Doc(2);
            http.Files[Base + "themes/sunset-test-v2.json"] = v2;
            http.Files[Base + "manifest.json"] = Encoding.UTF8.GetBytes(Manifest(themes: Entry(v2, 2)));
            http.ETag = "\"v4\""; now = now.AddHours(7);
            Assert.AreEqual(1, Run(s).NewThemes.Count);
            Assert.AreEqual(2, s.InstalledThemeVersion("sunset-test"));

            // Retired: deleted from disk.
            http.Files[Base + "manifest.json"] = Encoding.UTF8.GetBytes(Manifest(retiredThemes: "\"sunset-test\""));
            http.ETag = "\"v5\""; now = now.AddHours(7);
            CollectionAssert.AreEqual(new[] { "sunset-test" }, Run(s).RetiredThemes);
            Assert.IsEmpty(s.LoadInstalledThemes());
        }

        [Test]
        public void Theme_OversizedOrFakeImagesAreRejected()
        {
            Assert.IsNull(ThemeValidator.CheckImageBytes(Png()));
            var big = Png();
            big[16] = 0; big[17] = 0; big[18] = 0x10; big[19] = 0x00; // width 4096 in the IHDR header
            StringAssert.Contains("larger than", ThemeValidator.CheckImageBytes(big));
            StringAssert.Contains("not a PNG", ThemeValidator.CheckImageBytes(Encoding.UTF8.GetBytes("MZ this is not an image at all")));
        }
    }
}
