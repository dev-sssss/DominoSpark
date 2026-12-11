// Domino Spark: over-the-air level packs and themes. Plain C# so it can be unit
// tested with a fake IHttpClient; RemoteContentManager drives it in the game.
// Contract: _design_spec/LEVEL_SERVICE_CONTRACT.md.
//
// Disk layout under `root` (Application.persistentDataPath in the game):
//   remote_levels/<packId>.json        accepted, validated pack files
//   remote_themes/<themeId>/theme.json accepted theme document
//   remote_themes/<themeId>/<file>     its verified textures
//   remote_state.json                  manifest ETag, last check time, cached manifest

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DominoSpark.Simulation;
using UnityEngine;

namespace DominoSpark.Meta.Remote
{
    [Serializable]
    public sealed class RemoteState
    {
        public string etag = "";
        public long lastCheckUtcTicks;
        public string manifestJson = "";
        /// <summary>sha256 of files whose content failed validation; never downloaded again.</summary>
        public List<string> rejected = new List<string>();
    }

    public sealed class InstalledTheme
    {
        public ThemeDefinition Theme;
        /// <summary>Texture slot -> absolute file path of a verified image.</summary>
        public readonly Dictionary<string, string> TextureFiles = new Dictionary<string, string>();
    }

    public sealed class RemoteCheckResult
    {
        public bool Offline;
        public bool NotModified;
        public bool Skipped;
        public readonly List<LevelDefinition> NewLevels = new List<LevelDefinition>();
        public readonly List<string> InstalledPacks = new List<string>();
        public readonly List<InstalledTheme> NewThemes = new List<InstalledTheme>();
        public readonly List<string> RetiredPacks = new List<string>();
        public readonly List<string> RetiredThemes = new List<string>();
        public readonly List<string> Errors = new List<string>();
    }

    public sealed class RemoteContentService
    {
        public const string StateFile = "remote_state.json";

        private readonly IHttpClient http;
        private readonly IWorkRunner worker;
        private readonly string root, baseUrl, appVersion;
        private readonly Func<DateTime> utcNow;
        private RemoteState state;

        public bool Busy { get; private set; }
        /// <summary>Returns true for ids that ship with the app; remote themes may not replace them.</summary>
        public Func<string, bool> IsBuiltInTheme = _ => false;
        public event Action<string> Log;

        public string LevelsDir => Path.Combine(root, RemoteLevelConfig.LevelsFolder);
        public string ThemesDir => Path.Combine(root, RemoteLevelConfig.ThemesFolder);
        public RemoteState State => state;

        public RemoteContentService(IHttpClient http, IWorkRunner worker, string root, string baseUrl, string appVersion, Func<DateTime> utcNow = null)
        {
            this.http = http;
            this.worker = worker ?? new InlineWorkRunner();
            this.root = root;
            this.baseUrl = baseUrl.EndsWith("/") ? baseUrl : baseUrl + "/";
            this.appVersion = appVersion;
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
            state = LoadState();
        }

        private void Info(string msg) => Log?.Invoke(msg);

        // ------------------------------------------------------------------
        // Installed content
        // ------------------------------------------------------------------
        /// <summary>Levels from every accepted pack on disk, in id order. Unreadable packs are deleted.</summary>
        public List<LevelDefinition> LoadInstalledLevels()
        {
            var levels = new List<LevelDefinition>();
            if (!Directory.Exists(LevelsDir)) return levels;
            var retired = CachedManifest()?.RetiredPacks ?? new List<string>();
            var files = Directory.GetFiles(LevelsDir, "*.json");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var file in files)
            {
                string id = Path.GetFileNameWithoutExtension(file);
                if (retired.Contains(id)) { TryDelete(file); continue; }
                try
                {
                    var cat = LevelCatalog.Parse(File.ReadAllText(file));
                    if (!cat.RulesMatchEngine(out string mismatch)) throw new FormatException("rules mismatch: " + mismatch);
                    levels.AddRange(cat.Levels);
                }
                catch (Exception e)
                {
                    Info($"dropping unreadable pack {id}: {e.Message}");
                    TryDelete(file);
                }
            }
            levels.Sort((a, b) => a.Id.CompareTo(b.Id));
            return levels;
        }

        /// <summary>Every accepted theme on disk. Broken ones are skipped (and deleted).</summary>
        public List<InstalledTheme> LoadInstalledThemes()
        {
            var list = new List<InstalledTheme>();
            if (!Directory.Exists(ThemesDir)) return list;
            var retired = CachedManifest()?.RetiredThemes ?? new List<string>();
            foreach (var dir in Directory.GetDirectories(ThemesDir))
            {
                string name = Path.GetFileName(dir);
                if (name.EndsWith(".partial")) { TryDeleteDir(dir); continue; }
                if (name.EndsWith(".old"))
                {
                    // Interrupted replace: restore the previous copy if the new one never landed.
                    string target = dir.Substring(0, dir.Length - 4);
                    if (!Directory.Exists(target)) { try { Directory.Move(dir, target); } catch { } }
                    else TryDeleteDir(dir);
                }
            }
            foreach (var dir in Directory.GetDirectories(ThemesDir))
            {
                string id = Path.GetFileName(dir);
                if (!RemoteManifest.IsValidId(id)) continue;
                if (retired.Contains(id) || IsBuiltInTheme(id)) { TryDeleteDir(dir); continue; }
                var installed = ReadInstalledTheme(dir, out string error);
                if (installed == null)
                {
                    Info($"dropping broken theme {id}: {error}");
                    TryDeleteDir(dir);
                    continue;
                }
                list.Add(installed);
            }
            return list;
        }

        private static InstalledTheme ReadInstalledTheme(string dir, out string error)
        {
            string path = Path.Combine(dir, "theme.json");
            if (!File.Exists(path)) { error = "no theme.json"; return null; }
            var theme = ThemeValidator.Parse(File.ReadAllText(path), out error);
            if (theme == null) return null;
            if (theme.id != Path.GetFileName(dir)) { error = "id does not match its folder"; return null; }
            var installed = new InstalledTheme { Theme = theme };
            foreach (var tex in theme.textures)
            {
                string file = Path.Combine(dir, RemoteManifest.AssetFileName(tex.url));
                if (!File.Exists(file)) { error = "missing texture " + tex.url; return null; }
                installed.TextureFiles[tex.slot] = file;
            }
            return installed;
        }

        public int InstalledThemeVersion(string id)
        {
            string path = Path.Combine(ThemesDir, id, "theme.json");
            if (!File.Exists(path)) return 0;
            try { return ThemeDefinition.FromJson(File.ReadAllText(path)).version; }
            catch { return 0; }
        }

        public bool IsPackInstalled(string id) => File.Exists(Path.Combine(LevelsDir, id + ".json"));

        // ------------------------------------------------------------------
        // Checking
        // ------------------------------------------------------------------
        /// <summary>True when the last successful check is older than the check interval.</summary>
        public bool IsCheckDue => utcNow() - new DateTime(state.lastCheckUtcTicks, DateTimeKind.Utc) >= RemoteLevelConfig.CheckInterval;

        /// <summary>
        /// Fetches the manifest (conditional on its ETag), retires, downloads, verifies,
        /// validates and installs new content. `done` gets what changed. Never throws.
        /// </summary>
        public void Check(Action<RemoteCheckResult> done, bool force = false)
        {
            var result = new RemoteCheckResult();
            if (Busy || (!force && !IsCheckDue))
            {
                result.Skipped = true;
                done?.Invoke(result);
                return;
            }
            Busy = true;
            Action finish = () =>
            {
                Busy = false;
                foreach (var e in result.Errors) Info(e);
                done?.Invoke(result);
            };
            try
            {
                http.Get(baseUrl + RemoteLevelConfig.ManifestFile, state.etag, RemoteLevelConfig.TimeoutSeconds, RemoteLevelConfig.MaxManifestBytes,
                    r => Guard(result, finish, () => OnManifest(r, result, finish)));
            }
            catch (Exception e)
            {
                result.Offline = true;
                result.Errors.Add("manifest request failed: " + e.Message);
                finish();
            }
        }

        private static void Guard(RemoteCheckResult result, Action finish, Action step)
        {
            try { step(); }
            catch (Exception e)
            {
                result.Errors.Add("remote content update failed: " + e);
                finish();
            }
        }

        private void OnManifest(HttpResult r, RemoteCheckResult result, Action finish)
        {
            RemoteManifest manifest;
            if (r.IsNetworkError)
            {
                result.Offline = true;
                result.Errors.Add("offline: " + r.Error);
                finish();
                return;
            }
            if (r.Status == 304)
            {
                result.NotModified = true;
                manifest = CachedManifest();
                if (manifest == null)
                {
                    // We lost the cached copy: forget the ETag so the next check gets the full body.
                    state.etag = "";
                    SaveState();
                    finish();
                    return;
                }
            }
            else if (r.Status == 200 && r.Body != null)
            {
                string json = Encoding.UTF8.GetString(r.Body);
                try { manifest = RemoteManifest.Parse(json); }
                catch (Exception e)
                {
                    result.Errors.Add("manifest rejected: " + e.Message);
                    finish();
                    return;
                }
                state.etag = r.ETag ?? "";
                state.manifestJson = json;
                foreach (var s in manifest.Skipped) result.Errors.Add("manifest entry skipped: " + s);
            }
            else
            {
                result.Errors.Add("manifest request returned HTTP " + r.Status);
                finish();
                return;
            }
            state.lastCheckUtcTicks = utcNow().Ticks;
            SaveState();

            if (!AppVersion.Satisfies(appVersion, manifest.MinAppVersion))
            {
                result.Errors.Add($"manifest needs app {manifest.MinAppVersion}, this is {appVersion}");
                finish();
                return;
            }
            Retire(manifest, result);

            var steps = new List<Action<Action>>();
            foreach (var p in manifest.Packs)
            {
                var pack = p;
                if (manifest.RetiredPacks.Contains(pack.Id) || IsPackInstalled(pack.Id)) continue;
                if (pack.LevelFormatVersion > LevelValidator.SupportedFormatVersion || pack.LevelFormatVersion < 1)
                {
                    result.Errors.Add($"pack {pack.Id} skipped: level format {pack.LevelFormatVersion} is not supported by this build");
                    continue;
                }
                if (!AppVersion.Satisfies(appVersion, pack.MinAppVersion))
                {
                    result.Errors.Add($"pack {pack.Id} skipped: needs app {pack.MinAppVersion}");
                    continue;
                }
                if (state.rejected.Contains(pack.Sha256)) continue;
                steps.Add(next => DownloadPack(pack, result, next));
            }
            foreach (var t in manifest.Themes)
            {
                var theme = t;
                if (manifest.RetiredThemes.Contains(theme.Id)) continue;
                if (IsBuiltInTheme(theme.Id))
                {
                    result.Errors.Add($"theme {theme.Id} skipped: built-in ids cannot be replaced");
                    continue;
                }
                if (theme.ThemeSchema != ThemeDefinition.SchemaVersion)
                {
                    result.Errors.Add($"theme {theme.Id} skipped: unknown theme schema {theme.ThemeSchema}");
                    continue;
                }
                if (!AppVersion.Satisfies(appVersion, theme.MinAppVersion))
                {
                    result.Errors.Add($"theme {theme.Id} skipped: needs app {theme.MinAppVersion}");
                    continue;
                }
                if (InstalledThemeVersion(theme.Id) >= theme.Version || state.rejected.Contains(theme.Sha256)) continue;
                steps.Add(next => DownloadTheme(theme, result, next));
            }
            RunSteps(steps, 0, result, finish);
        }

        private void RunSteps(List<Action<Action>> steps, int i, RemoteCheckResult result, Action finish)
        {
            if (i >= steps.Count) { finish(); return; }
            bool advanced = false;
            Action next = () =>
            {
                if (advanced) return;
                advanced = true;
                RunSteps(steps, i + 1, result, finish);
            };
            try { steps[i](next); }
            catch (Exception e)
            {
                result.Errors.Add("remote content step failed: " + e.Message);
                next();
            }
        }

        private void Retire(RemoteManifest manifest, RemoteCheckResult result)
        {
            foreach (var id in manifest.RetiredPacks)
            {
                string file = Path.Combine(LevelsDir, id + ".json");
                if (!File.Exists(file)) continue;
                TryDelete(file);
                result.RetiredPacks.Add(id);
            }
            foreach (var id in manifest.RetiredThemes)
            {
                string dir = Path.Combine(ThemesDir, id);
                if (!Directory.Exists(dir)) continue;
                TryDeleteDir(dir);
                result.RetiredThemes.Add(id);
            }
        }

        // ------------------------------------------------------------------
        // Packs
        // ------------------------------------------------------------------
        private void DownloadPack(RemotePack pack, RemoteCheckResult result, Action next)
        {
            string url = RemoteLevelConfig.Combine(baseUrl, pack.Url);
            if (!RemoteLevelConfig.IsAllowedUrl(url, Debug.isDebugBuild))
            {
                result.Errors.Add($"pack {pack.Id} rejected: insecure url {url}");
                next();
                return;
            }
            http.Get(url, null, RemoteLevelConfig.TimeoutSeconds * 3, pack.Bytes, r =>
            {
                string problem = CheckDownload(r, pack.Bytes, pack.Sha256);
                if (problem != null)
                {
                    result.Errors.Add($"pack {pack.Id} rejected: {problem}");
                    next();
                    return;
                }
                byte[] body = r.Body;
                worker.Run(() =>
                {
                    try
                    {
                        string json = Encoding.UTF8.GetString(body);
                        return LevelValidator.ValidatePack(json, pack.FirstLevel, pack.LastLevel, out var cat, out string error)
                            ? (cat, (string)null)
                            : ((LevelCatalog)null, error);
                    }
                    catch (Exception e) { return ((LevelCatalog)null, "validation crashed: " + e.Message); }
                }, outcome =>
                {
                    if (outcome.Item1 == null)
                    {
                        result.Errors.Add($"pack {pack.Id} rejected: {outcome.Item2}");
                        Reject(pack.Sha256);
                    }
                    else
                    {
                        try
                        {
                            WriteAtomic(Path.Combine(LevelsDir, pack.Id + ".json"), body);
                            result.NewLevels.AddRange(outcome.Item1.Levels);
                            result.InstalledPacks.Add(pack.Id);
                            Info($"installed pack {pack.Id} (levels {pack.FirstLevel}-{pack.LastLevel}, all {outcome.Item1.Count} validated)");
                        }
                        catch (Exception e) { result.Errors.Add($"pack {pack.Id} could not be stored: {e.Message}"); }
                    }
                    next();
                });
            });
        }

        /// <summary>Returns null when the response is a complete, unmodified copy of the expected file.</summary>
        public static string CheckDownload(HttpResult r, long bytes, string sha256)
        {
            if (r.IsNetworkError) return "download failed: " + r.Error;
            if (r.Status != 200 || r.Body == null) return "HTTP " + r.Status;
            if (r.Body.LongLength != bytes) return $"size {r.Body.LongLength} differs from manifest {bytes}";
            string actual = Sha256Hex(r.Body);
            if (actual != sha256) return $"sha256 {actual} differs from manifest {sha256}";
            return null;
        }

        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(data);
                var sb = new StringBuilder(64);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // ------------------------------------------------------------------
        // Themes
        // ------------------------------------------------------------------
        private void DownloadTheme(RemoteTheme entry, RemoteCheckResult result, Action next)
        {
            string url = RemoteLevelConfig.Combine(baseUrl, entry.Url);
            if (!RemoteLevelConfig.IsAllowedUrl(url, Debug.isDebugBuild))
            {
                result.Errors.Add($"theme {entry.Id} rejected: insecure url {url}");
                next();
                return;
            }
            http.Get(url, null, RemoteLevelConfig.TimeoutSeconds, entry.Bytes, r =>
            {
                string problem = CheckDownload(r, entry.Bytes, entry.Sha256);
                if (problem != null)
                {
                    result.Errors.Add($"theme {entry.Id} rejected: {problem}");
                    next();
                    return;
                }
                var theme = ThemeValidator.Parse(Encoding.UTF8.GetString(r.Body), out string error);
                if (theme == null || theme.id != entry.Id || theme.version != entry.Version)
                {
                    result.Errors.Add($"theme {entry.Id} rejected: {error ?? "id or version differs from the manifest"}");
                    Reject(entry.Sha256);
                    next();
                    return;
                }
                foreach (var tex in theme.textures)
                {
                    var asset = entry.Assets.Find(a => a.Url == tex.url);
                    if (asset == null || (!string.IsNullOrEmpty(tex.sha256) && tex.sha256.ToLowerInvariant() != asset.Sha256))
                    {
                        result.Errors.Add($"theme {entry.Id} rejected: texture {tex.url} is not listed in the manifest");
                        next();
                        return;
                    }
                }
                var files = new Dictionary<string, byte[]> { { "theme.json", r.Body } };
                DownloadAssets(entry, 0, files, result, ok =>
                {
                    if (ok) InstallTheme(entry, theme, files, result);
                    next();
                });
            });
        }

        private void DownloadAssets(RemoteTheme entry, int i, Dictionary<string, byte[]> files, RemoteCheckResult result, Action<bool> done)
        {
            if (i >= entry.Assets.Count) { done(true); return; }
            var asset = entry.Assets[i];
            string url = RemoteLevelConfig.Combine(baseUrl, asset.Url);
            if (!RemoteLevelConfig.IsAllowedUrl(url, Debug.isDebugBuild))
            {
                result.Errors.Add($"theme {entry.Id} rejected: insecure asset url {url}");
                done(false);
                return;
            }
            http.Get(url, null, RemoteLevelConfig.TimeoutSeconds * 3, asset.Bytes, r =>
            {
                string problem = CheckDownload(r, asset.Bytes, asset.Sha256);
                if (problem == null)
                {
                    problem = ThemeValidator.CheckImageBytes(r.Body);
                    if (problem != null) Reject(entry.Sha256);
                }
                if (problem != null)
                {
                    result.Errors.Add($"theme {entry.Id} rejected: asset {asset.Url}: {problem}");
                    done(false);
                    return;
                }
                files[RemoteManifest.AssetFileName(asset.Url)] = r.Body;
                DownloadAssets(entry, i + 1, files, result, done);
            });
        }

        private void InstallTheme(RemoteTheme entry, ThemeDefinition theme, Dictionary<string, byte[]> files, RemoteCheckResult result)
        {
            string final = Path.Combine(ThemesDir, entry.Id);
            string partial = final + ".partial", old = final + ".old";
            try
            {
                TryDeleteDir(partial);
                Directory.CreateDirectory(partial);
                foreach (var kv in files) File.WriteAllBytes(Path.Combine(partial, kv.Key), kv.Value);
                TryDeleteDir(old);
                if (Directory.Exists(final)) Directory.Move(final, old);
                Directory.Move(partial, final);
                TryDeleteDir(old);
                var installed = ReadInstalledTheme(final, out string error);
                if (installed == null) throw new InvalidDataException(error);
                result.NewThemes.Add(installed);
                Info($"installed theme {entry.Id} v{entry.Version}");
            }
            catch (Exception e)
            {
                result.Errors.Add($"theme {entry.Id} could not be stored: {e.Message}");
                TryDeleteDir(partial);
            }
        }

        // ------------------------------------------------------------------
        // State and files
        // ------------------------------------------------------------------
        private void Reject(string sha)
        {
            if (!state.rejected.Contains(sha)) state.rejected.Add(sha);
            SaveState();
        }

        public RemoteManifest CachedManifest()
        {
            if (string.IsNullOrEmpty(state.manifestJson)) return null;
            try { return RemoteManifest.Parse(state.manifestJson); }
            catch { return null; }
        }

        private RemoteState LoadState()
        {
            string path = Path.Combine(root, StateFile);
            try
            {
                if (File.Exists(path))
                {
                    var s = JsonUtility.FromJson<RemoteState>(File.ReadAllText(path));
                    if (s != null)
                    {
                        s.rejected ??= new List<string>();
                        return s;
                    }
                }
            }
            catch (Exception e) { Info("remote state unreadable, starting fresh: " + e.Message); }
            return new RemoteState();
        }

        private void SaveState()
        {
            try { WriteAtomic(Path.Combine(root, StateFile), Encoding.UTF8.GetBytes(JsonUtility.ToJson(state))); }
            catch (Exception e) { Info("could not save remote state: " + e.Message); }
        }

        /// <summary>Writes a temp file next to the target, then renames it over the target.</summary>
        public static void WriteAtomic(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, data);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        private static void TryDelete(string file)
        {
            try { if (File.Exists(file)) File.Delete(file); } catch { }
        }

        private static void TryDeleteDir(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }
}
