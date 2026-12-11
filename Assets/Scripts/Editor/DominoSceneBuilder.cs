// Domino Spark: editor tooling.
//
//   DominoSpark -> Build Complete Scene   URP asset (if the project has none),
//                                         material templates, post-processing
//                                         profile, player settings, and a saved
//                                         scene with camera, sun, volume, event
//                                         system and every manager wired.
//   DominoSpark -> Validate Level File    replays every level's solution with
//                                         the C# engine, compares hashes with
//                                         the generator, and re-proves
//                                         uniqueness with the solver.
//   DominoSpark -> Reset Saved Progress   clears PlayerPrefs progress.

using System.IO;
using DominoSpark.Gameplay;
using DominoSpark.Simulation;
using DominoSpark.Visuals;
using UnityEditor;
#if UNITY_2021_2_OR_NEWER
using UnityEditor.Build;
#endif
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DominoSpark.EditorTools
{
    public static class DominoSceneBuilder
    {
        private const string SettingsDir = "Assets/Settings";
        private const string MaterialsDir = "Assets/Settings/Materials";
        private const string ScenePath = "Assets/Scenes/DominoSpark.unity";
        private const string LevelsPath = "Assets/Resources/Levels/domino_levels.json";
        public const string BundleId = "in.co.sssss.dominospark";

        [MenuItem("DominoSpark/Build Complete Scene", priority = 1)]
        public static void BuildCompleteScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EnsureFolder(SettingsDir);
            EnsureFolder(MaterialsDir);
            EnsureFolder("Assets/Scenes");

            EnsureUrpAsset();
            var templates = CreateMaterialTemplates();
            var profile = CreateVolumeProfile();
            ConfigurePlayerSettings();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var controller = DominoWorldFactory.Build(templates, profile);
            var levels = AssetDatabase.LoadAssetAtPath<TextAsset>(LevelsPath);
            if (levels != null) controller.LevelFile = levels;
            else Debug.LogWarning("Domino Spark: " + LevelsPath + " not found. Run Tools/generate_domino_levels.py.");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Selection.activeGameObject = controller.gameObject;
            Debug.Log("Domino Spark: scene built at " + ScenePath + ". Press Play.");
        }

        // ------------------------------------------------------------------
        // Render pipeline
        // ------------------------------------------------------------------
        private static RenderPipelineAsset CurrentPipeline
        {
            get
            {
#if UNITY_2022_2_OR_NEWER
                return GraphicsSettings.defaultRenderPipeline;
#else
                return GraphicsSettings.renderPipelineAsset;
#endif
            }
            set
            {
#if UNITY_2022_2_OR_NEWER
                GraphicsSettings.defaultRenderPipeline = value;
#else
                GraphicsSettings.renderPipelineAsset = value;
#endif
            }
        }

        private static void EnsureUrpAsset()
        {
            if (CurrentPipeline is UniversalRenderPipelineAsset existing)
            {
                Tune(existing);
                return;
            }
            const string rendererPath = SettingsDir + "/DominoSpark_Renderer.asset";
            const string assetPath = SettingsDir + "/DominoSpark_URP.asset";
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if (asset == null)
            {
                // Mirrors URP's own "URP Asset (with Universal Renderer)" menu: the renderer
                // needs the package's default PostProcessData or bloom and tonemapping are skipped.
                var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                rendererData.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(
                    "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
                AssetDatabase.CreateAsset(rendererData, rendererPath);
                asset = UniversalRenderPipelineAsset.Create(rendererData);
                AssetDatabase.CreateAsset(asset, assetPath);
            }
            Tune(asset);
            CurrentPipeline = asset;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
            }
            QualitySettings.SetQualityLevel(current, false);
            EditorUtility.SetDirty(asset);
            Debug.Log("Domino Spark: created and assigned " + assetPath);
        }

        private static void Tune(UniversalRenderPipelineAsset asset)
        {
            asset.supportsHDR = true;
            asset.msaaSampleCount = 4;
            asset.renderScale = 1f;
            asset.shadowDistance = 30f;
            asset.shadowCascadeCount = 1;
            asset.supportsCameraDepthTexture = false;
            asset.supportsCameraOpaqueTexture = false;
            EditorUtility.SetDirty(asset);
        }

        // ------------------------------------------------------------------
        // Assets
        // ------------------------------------------------------------------
        private static Material SaveMaterial(string name, Material m)
        {
            string path = MaterialsDir + "/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.shader = m.shader;
                existing.CopyPropertiesFromMaterial(m);
                existing.shaderKeywords = m.shaderKeywords;
                Object.DestroyImmediate(m);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>
        /// Saved materials that reference the URP shaders with the keyword sets
        /// the game uses, so builds keep those shader variants. The builder clones
        /// them at runtime.
        /// </summary>
        private static MaterialTemplates CreateMaterialTemplates()
        {
            var t = new MaterialTemplates();
            t.Lit = SaveMaterial("DS_Lit", MaterialKit.Lit(null, false));
            t.LitEmissive = SaveMaterial("DS_LitEmissive", MaterialKit.Lit(null, true));
            t.Unlit = SaveMaterial("DS_Unlit", MaterialKit.Unlit(null));
            t.Additive = SaveMaterial("DS_Additive", MaterialKit.Additive(null));
            t.Particle = SaveMaterial("DS_Particle", MaterialKit.Particle(null));
            var glass = MaterialKit.Lit(null, true);
            MaterialKit.SetTransparent(glass, true);
            t.LitTransparent = SaveMaterial("DS_LitTransparent", glass);
            return t;
        }

        private static VolumeProfile CreateVolumeProfile()
        {
            const string path = SettingsDir + "/DominoSpark_Post.asset";
            var existing = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (existing != null) return existing;
            var profile = DominoWorldFactory.CreateProfile();
            AssetDatabase.CreateAsset(profile, path);
            foreach (var component in profile.components)
            {
                component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(component, profile);
            }
            AssetDatabase.SaveAssets();
            return profile;
        }

        private static void ConfigurePlayerSettings()
        {
            PlayerSettings.productName = "Domino Spark";
            PlayerSettings.companyName = "sssss";
#if UNITY_2021_2_OR_NEWER
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, BundleId);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, BundleId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
#else
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, BundleId);
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.iOS, BundleId);
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
#endif
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.bundleVersion = "1.0.0";
            PlayerSettings.Android.bundleVersionCode = 1;
            PlayerSettings.iOS.buildNumber = "1";
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = Path.GetFileName(path);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        // ------------------------------------------------------------------
        // Validation
        // ------------------------------------------------------------------
        [MenuItem("DominoSpark/Validate Level File", priority = 20)]
        public static void ValidateLevelFile()
        {
            var text = AssetDatabase.LoadAssetAtPath<TextAsset>(LevelsPath);
            if (text == null)
            {
                Debug.LogError("Domino Spark: " + LevelsPath + " not found.");
                return;
            }
            var catalog = LevelCatalog.Parse(text.text);
            if (!catalog.RulesMatchEngine(out string mismatch))
            {
                Debug.LogError("Domino Spark: rules mismatch: " + mismatch);
                return;
            }
            var engine = new ChainReactionEngine();
            var solver = new CascadeSolver();
            int hashFails = 0, notUnique = 0, failed = 0;
            try
            {
                for (int i = 0; i < catalog.Count; i++)
                {
                    var level = catalog.Levels[i];
                    if (EditorUtility.DisplayCancelableProgressBar("Domino Spark", $"Level {level.Id}/{catalog.Count}", i / (float)catalog.Count))
                    {
                        Debug.LogWarning("Domino Spark: validation cancelled.");
                        return;
                    }
                    var result = engine.Simulate(level.Board, level.SolutionPlacements());
                    if (!result.Success) failed++;
                    if (result.Hash != level.Expect.Hash || result.Events.Count != level.Expect.Events) hashFails++;
                    if (!solver.Solve(level.Board, level.Tray).IsUnique) notUnique++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            if (failed + hashFails + notUnique == 0)
                Debug.Log($"Domino Spark: all {catalog.Count} levels verified (100% clear, hash parity with the generator, unique solution).");
            else
                Debug.LogError($"Domino Spark: {failed} solutions failed, {hashFails} hash mismatches, {notUnique} levels not unique.");
        }

        [MenuItem("DominoSpark/Reset Saved Progress", priority = 40)]
        public static void ResetProgress()
        {
            PlayerPrefs.DeleteKey(DominoSpark.Meta.ProgressStore.PrefsKey);
            PlayerPrefs.Save();
            Debug.Log("Domino Spark: saved progress cleared.");
        }
    }
}
