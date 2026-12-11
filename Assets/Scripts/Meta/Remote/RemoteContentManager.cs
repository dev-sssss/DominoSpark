// Domino Spark: runs RemoteContentService inside the game. Installed packs and themes
// are loaded synchronously at start-up (local files only); checks run in the
// background and report new content back on the main thread.

using System;
using System.Collections.Generic;
using System.IO;
using DominoSpark.Simulation;
using UnityEngine;

namespace DominoSpark.Meta.Remote
{
    [DisallowMultipleComponent]
    public sealed class RemoteContentManager : MonoBehaviour
    {
        public RemoteContentService Service { get; private set; }

        /// <summary>New levels that passed validation (main thread).</summary>
        public event Action<List<LevelDefinition>> LevelsAdded;
        /// <summary>Themes were installed or retired (main thread).</summary>
        public event Action<RemoteCheckResult> ThemesChanged;

        private bool overridden;

        public static RemoteContentManager Create(Transform parent)
        {
            var go = new GameObject("RemoteContent");
            go.transform.SetParent(parent, false);
            var m = go.AddComponent<RemoteContentManager>();
            var backend = new UnityRemoteBackend(m);
            string baseUrl = RemoteLevelConfig.BaseUrl;
            m.overridden = baseUrl != RemoteLevelConfig.DefaultBaseUrl;
            m.Service = new RemoteContentService(backend, backend, Application.persistentDataPath, baseUrl, Application.version)
            {
                IsBuiltInTheme = ThemeLibrary.IsBuiltIn,
            };
            m.Service.Log += msg => Debug.Log("[RemoteContent] " + msg);
            if (m.overridden) Debug.Log("[RemoteContent] development base URL override: " + baseUrl);
            return m;
        }

        /// <summary>Accepted levels on disk (validated when they were downloaded).</summary>
        public List<LevelDefinition> LoadInstalledLevels()
        {
            try { return Service.LoadInstalledLevels(); }
            catch (Exception e)
            {
                Debug.LogWarning("[RemoteContent] could not load installed packs: " + e.Message);
                return new List<LevelDefinition>();
            }
        }

        /// <summary>Registers every accepted theme on disk with the ThemeLibrary.</summary>
        public void RegisterInstalledThemes()
        {
            try
            {
                foreach (var t in Service.LoadInstalledThemes()) Register(t);
            }
            catch (Exception e) { Debug.LogWarning("[RemoteContent] could not load installed themes: " + e.Message); }
        }

        private static void Register(InstalledTheme installed)
        {
            var theme = installed.Theme;
            if (installed.TextureFiles.TryGetValue("background", out string file))
                theme.BackgroundTexture = LoadTexture(file);
            ThemeLibrary.RegisterRemote(theme);
        }

        /// <summary>Decodes a verified PNG/JPG; anything over the size limit is ignored (the theme still works).</summary>
        public static Texture2D LoadTexture(string file)
        {
            try
            {
                var bytes = File.ReadAllBytes(file);
                if (bytes.Length > RemoteLevelConfig.MaxTextureBytes || ThemeValidator.CheckImageBytes(bytes) != null) return null;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = Path.GetFileName(file) };
                if (!ImageConversion.LoadImage(tex, bytes, true) || tex.width > RemoteLevelConfig.MaxTexturePixels || tex.height > RemoteLevelConfig.MaxTexturePixels)
                {
                    Destroy(tex);
                    Debug.LogWarning("[RemoteContent] ignoring texture " + file);
                    return null;
                }
                return tex;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[RemoteContent] texture " + file + " failed: " + e.Message);
                return null;
            }
        }

        /// <summary>Starts a background check when one is due (development overrides always check).</summary>
        public void RequestCheck(string reason)
        {
            if (Service == null || Service.Busy) return;
            bool force = overridden && reason == "start";
            if (!force && !Service.IsCheckDue) return;
            Debug.Log("[RemoteContent] checking for new content (" + reason + ")");
            Service.Check(OnChecked, force);
        }

        private void OnChecked(RemoteCheckResult r)
        {
            if (this == null) return;
            if (r.Skipped) return;
            Debug.Log($"[RemoteContent] check done: offline={r.Offline} notModified={r.NotModified} newLevels={r.NewLevels.Count} " +
                      $"newThemes={r.NewThemes.Count} retiredPacks={r.RetiredPacks.Count} retiredThemes={r.RetiredThemes.Count} errors={r.Errors.Count}");
            foreach (var id in r.RetiredThemes) ThemeLibrary.Unregister(id);
            foreach (var t in r.NewThemes) Register(t);
            if (r.NewThemes.Count > 0 || r.RetiredThemes.Count > 0) ThemesChanged?.Invoke(r);
            if (r.NewLevels.Count > 0) LevelsAdded?.Invoke(r.NewLevels);
        }
    }
}
