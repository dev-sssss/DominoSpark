// Domino Spark: DominoWorldFactory. Creates the scene's objects: camera, sun,
// post-processing volume, event system and the game root with every manager
// wired together. The editor menu (DominoSpark -> Build Complete Scene) calls
// this to author a saved scene. If you press Play in an empty, unsaved scene
// (or any scene whose name starts with "DominoSpark") that has no level
// controller, the same factory builds the game at runtime, so the project runs
// even before the scene has been built.

using DominoSpark.Audio;
using DominoSpark.UI;
using DominoSpark.Visuals;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DominoSpark.Gameplay
{
    public static class DominoWorldFactory
    {
        /// <summary>Builds the world. Safe in edit mode: it only creates objects and wires
        /// references; meshes, UI and the level are built when the scene plays.</summary>
        public static DominoLevelController Build(MaterialTemplates templates, VolumeProfile profile)
        {
            // Camera
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 7f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.86f, 0.52f, 0.42f);
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 80f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            camGo.AddComponent<AudioListener>();
            var tracker = camGo.AddComponent<CascadeCameraTracker>();
            camGo.transform.rotation = Quaternion.Euler(tracker.Pitch, tracker.Yaw, 0f);
            camGo.transform.position = camGo.transform.rotation * new Vector3(0f, 0f, -tracker.Distance);
            var camData = cam.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = true;
            camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            camData.renderShadows = true;

            // Sun
            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.72f;
            sun.shadowBias = 0.04f;
            sun.shadowNormalBias = 0.3f;
            sun.intensity = 1.25f;
            sun.color = new Color(1f, 0.93f, 0.8f);
            sunGo.transform.rotation = Quaternion.Euler(52f, -38f, 0f);

            // Post-processing
            var volGo = new GameObject("Post Volume");
            var volume = volGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 0f;
            volume.sharedProfile = profile != null ? profile : CreateProfile();

            DominoHUD.EnsureEventSystem();

            // Game root
            var root = new GameObject("DominoSpark");
            var builder = root.AddComponent<ProceduralDominoBuilder>();
            builder.Templates = templates ?? new MaterialTemplates();
            var fx = root.AddComponent<CascadeFx>();
            var sound = root.AddComponent<ProceduralDominoAudio>();
            var board = root.AddComponent<BoardGridManager>();
            board.Builder = builder;
            var tray = root.AddComponent<TrayDragController>();
            tray.Board = board;
            tray.Cam = cam;
            var director = root.AddComponent<CascadeDirector>();
            director.Board = board;
            director.Fx = fx;
            director.CameraTracker = tracker;
            var controller = root.AddComponent<DominoLevelController>();
            controller.Builder = builder;
            controller.Board = board;
            controller.Tray = tray;
            controller.Director = director;
            controller.CameraTracker = tracker;
            controller.Fx = fx;
            controller.Sound = sound;
            controller.Sun = sun;
            controller.PostVolume = volume;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fog = false;
            return controller;
        }

        /// <summary>Bloom for the glowing pips and sparks, neutral tonemapping and a soft vignette.</summary>
        public static VolumeProfile CreateProfile()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "DominoSparkPost";
            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(0.95f);
            bloom.intensity.Override(0.8f);
            bloom.scatter.Override(0.62f);
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.2f);
            vignette.smoothness.Override(0.45f);
            var color = profile.Add<ColorAdjustments>(true);
            color.saturation.Override(8f);
            color.contrast.Override(6f);
            return profile;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            if (Application.isBatchMode) return;
#if UNITY_2023_1_OR_NEWER
            if (Object.FindFirstObjectByType<DominoLevelController>() != null) return;
#else
            if (Object.FindObjectOfType<DominoLevelController>() != null) return;
#endif
            var scene = SceneManager.GetActiveScene();
            bool eligible = string.IsNullOrEmpty(scene.path) || scene.name.StartsWith("DominoSpark");
            if (!eligible) return;

            // Stand down a default camera and light so they do not double-render.
            foreach (var c in Camera.allCameras) c.gameObject.SetActive(false);
#if UNITY_2023_1_OR_NEWER
            var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
#else
            var lights = Object.FindObjectsOfType<Light>();
#endif
            foreach (var l in lights)
                if (l.type == LightType.Directional) l.gameObject.SetActive(false);

            Debug.Log("Domino Spark: no level controller in the scene, building the game at runtime. " +
                      "Use DominoSpark -> Build Complete Scene to author a saved scene.");
            Build(null, null);
        }
    }
}
