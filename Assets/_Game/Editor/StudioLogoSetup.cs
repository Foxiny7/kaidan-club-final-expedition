using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HakoOnna.Multiplayer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.EditorTools
{
    // The studio logo scene that opens the game (StudioLogo; the art in Assets/_Art/UI/Logo, its spec and reference in
    // Assets/_Art/UI/Logo/Source~). Hako/Art/Studio logo:
    //   Create scene             the layers' import settings, Assets/_Game/Scenes/StudioLogo.unity, and the build
    //                            scenes with it first (LocalMultiplayer, the house and the rest after it)
    //   Play the full cut again  forgets that this editor has seen it, so the next Play from the scene is the full cut
    // Batch mode, -executeMethod HakoOnna.EditorTools.StudioLogoSetup.
    //   CreateScene              as the menu
    //   RenderShots              frames of both cuts, the Play-free way, to -hakoLogoShots <folder> (default
    //                            Temp/StudioLogoShots): every 40 ms at 960×540 (fold.mp4's size and rate) and a few
    //                            moments at 1920×1080, 1920×1200 and 2560×1080
    // and -hakoLogoCheck <report> with the editor in batch mode plays the scene for real (StudioLogoCheckRunner below,
    // StudioLogo.Check.cs for the other arguments).
    public static class StudioLogoSetup
    {
        public const string ScenePath = "Assets/_Game/Scenes/StudioLogo.unity";
        private const string LayerFolder = "Assets/_Art/UI/Logo/Layers/";

        // Each layer's file and its pivot on the 1920×1080 canvas, from the top left (layers.json pivot_px_topleft).
        private static readonly (string file, float x, float y)[] Layers =
        {
            ("00_head.png", 960f, 266f),         // the head's top point: it unfolds downward
            ("01_ear_left.png", 838.5f, 356f),   // the ears' bases
            ("02_ear_right.png", 1081.5f, 356f),
            ("03_eye_left.png", 881f, 427.5f),   // the eyes' and the words' centres
            ("04_eye_right.png", 1039f, 427.5f),
            ("05_title_name.png", 961.5f, 811.5f),
            ("06_title_studio.png", 959.5f, 896.5f),
        };

        private static readonly string[] Fields = { "head", "earLeft", "earRight", "eyeLeft", "eyeRight", "titleName", "titleStudio" };

        [MenuItem("Hako/Art/Studio logo/Create scene")]
        public static void CreateScene()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var sprites = ImportLayers();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var holder = new GameObject("StudioLogo");
            holder.transform.position = new Vector3(0f, 0f, -10f);
            var view = holder.AddComponent<Camera>();
            view.orthographic = true;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = StudioLogo.Background;
            view.nearClipPlane = .3f;
            view.farClipPlane = 100f;
            view.allowHDR = false;
            view.allowMSAA = false;
            view.useOcclusionCulling = false;
            var data = view.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;
            holder.AddComponent<AudioListener>();
            var sound = holder.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.spatialBlend = 0f;
            var logo = holder.AddComponent<StudioLogo>();
            var serialized = new SerializedObject(logo);
            serialized.FindProperty("view").objectReferenceValue = view;
            for (int i = 0; i < Fields.Length; i++)
                serialized.FindProperty(Fields[i]).objectReferenceValue = sprites[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EnsureBuildScenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[Hako Logo] " + ScenePath + " made; build scenes: " +
                      string.Join(", ", Array.ConvertAll(EditorBuildSettings.scenes, s => s.path)));
        }

        // The logo first, then the scenes the game had (PhaseOneSetup puts LocalMultiplayer and the house after it).
        internal static void EnsureBuildScenes()
        {
            if (!File.Exists(ScenePath)) return;
            var scenes = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
            foreach (var scene in EditorBuildSettings.scenes)
                if (scene.path != ScenePath)
                    scenes.Add(scene);
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // The scenes a player build ships: the logo (when it has been made) before the given ones.
        internal static string[] WithLogo(params string[] scenes)
        {
            if (!File.Exists(ScenePath)) return scenes;
            var all = new List<string> { ScenePath };
            all.AddRange(scenes);
            return all.ToArray();
        }

        [MenuItem("Hako/Art/Studio logo/Play the full cut again")]
        public static void ForgetSeen()
        {
            PlayerPrefs.DeleteKey(StudioLogo.SeenKey);
            PlayerPrefs.Save();
            Debug.Log("[Hako Logo] The next Play from " + ScenePath + " shows the full cut.");
        }

        // Sprite (2D and UI), no compression, no mip maps, 2048 at most, one canvas pixel to a unit, pivot per layer.
        private static Sprite[] ImportLayers()
        {
            var sprites = new Sprite[Layers.Length];
            for (int i = 0; i < Layers.Length; i++)
            {
                var path = LayerFolder + Layers[i].file;
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                if (importer == null) throw new InvalidOperationException("[Hako Logo] Missing " + path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 1f;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.sRGBTexture = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                settings.spritePivot = new Vector2(Layers[i].x / StudioLogo.Canvas.x, 1f - Layers[i].y / StudioLogo.Canvas.y);
                settings.spriteGenerateFallbackPhysicsShape = false;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
                sprites[i] = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            }
            return sprites;
        }

        public static void RenderShots()
        {
            var folder = LocalSession.Argument("-hakoLogoShots");
            if (folder.Length == 0) folder = "Temp/StudioLogoShots";
            Directory.CreateDirectory(folder);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var logo = UnityEngine.Object.FindFirstObjectByType<StudioLogo>();
            var view = logo.GetComponent<Camera>();
            logo.Build();
            int count = 0;
            foreach (bool quick in new[] { false, true })
            {
                float length = StudioLogoTimeline.FadeAt(quick) + StudioLogoTimeline.FadeLength;
                for (float ms = 0f; ms <= length + .5f; ms += 40f)
                    count += Shot(logo, view, folder, 960, 540, ms, quick);
                foreach (var (w, h) in new[] { (1920, 1080), (1920, 1200), (2560, 1080) })
                    foreach (float ms in quick ? new[] { 0f, 100f, 200f, 700f, 1450f } : new[] { 300f, 560f, 800f, 1150f, 1600f, 3000f, 3250f })
                        count += Shot(logo, view, folder, w, h, ms, quick);
            }
            Debug.Log("[Hako Logo] " + count + " frames in " + Path.GetFullPath(folder));
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static int Shot(StudioLogo logo, Camera view, string folder, int width, int height, float ms, bool quick)
        {
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            target.Create();
            view.targetTexture = target;
            float fadeAt = StudioLogoTimeline.FadeAt(quick);
            logo.Fit();
            logo.Show(Mathf.Min(ms, fadeAt), quick, ms > fadeAt ? StudioLogoTimeline.Fade(ms - fadeAt) : 0f);
            var request = new RenderPipeline.StandardRequest { destination = target };
            if (RenderPipeline.SupportsRenderRequest(view, request)) RenderPipeline.SubmitRenderRequest(view, request);
            else view.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var picture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            picture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            picture.Apply();
            RenderTexture.active = previous;
            view.targetTexture = null;
            var name = string.Format(CultureInfo.InvariantCulture, "{0}_{1}x{2}_{3:0000}.png", quick ? "quick" : "full", width, height, ms);
            File.WriteAllBytes(Path.Combine(folder, name), picture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(picture);
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
            return 1;
        }
    }

    // -hakoLogoCheck <report> with the editor in batch mode: open the logo scene, press Play, and quit once the report
    // ends (StudioLogo.Check.cs writes END when LocalSession is ready) or after three minutes.
    [InitializeOnLoad]
    internal static class StudioLogoCheckRunner
    {
        private const string Started = "HakoOnna.StudioLogoCheck.Started", Since = "HakoOnna.StudioLogoCheck.Since";

        static StudioLogoCheckRunner()
        {
            if (!Application.isBatchMode || LocalSession.Argument("-hakoLogoCheck").Length == 0) return;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            var report = LocalSession.Argument("-hakoLogoCheck");
            if (!SessionState.GetBool(Started, false))
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                SessionState.SetBool(Started, true);
                SessionState.SetFloat(Since, (float)EditorApplication.timeSinceStartup);
                if (File.Exists(report)) File.Delete(report);
                EditorSceneManager.OpenScene(StudioLogoSetup.ScenePath, OpenSceneMode.Single);
                EditorApplication.isPlaying = true;
                return;
            }
            float waited = (float)(EditorApplication.timeSinceStartup - SessionState.GetFloat(Since, 0f));
            if (Mathf.FloorToInt(waited / 5f) != SessionState.GetInt(Since + ".Log", -1))
            {
                SessionState.SetInt(Since + ".Log", Mathf.FloorToInt(waited / 5f));
                Debug.Log("[Hako Logo] check: " + waited.ToString("0") + " s, playing " + EditorApplication.isPlaying +
                          ", scene " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path +
                          ", frame " + Time.frameCount);
            }
            if (File.Exists(report) && File.ReadAllText(report).Contains("\nEND"))
            {
                EditorApplication.update -= Tick;
                EditorApplication.Exit(0);
            }
            else if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Since, 0f) > 180f)
            {
                Debug.LogError("[Hako Logo] The check did not finish in three minutes.");
                EditorApplication.Exit(2);
            }
        }
    }
}
