using System;
using System.IO;
using System.Linq;
using Mapbox.BaseModule.Data.Interfaces;
using Mapbox.Example.Scripts.Map;
using Mapbox.Example.Scripts.ModuleBehaviours;
using Strife.World;
using Mapbox.LocationModule;
using Mapbox.LocationModule.Helpers;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Strife.Editor
{
    /// Builds the scene and settings from code, so they can be recreated and
    /// reviewed as text. Run Copy, then Setup, then Build.
    public static class ProjectSetup
    {
        const string Sample = "Assets/MapboxSample", Own = "Assets/Strife", ScenePath = Own + "/Game.unity";

        /// Copies the pieces of Mapbox's sample that the scene is based on.
        public static void Copy()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.mapbox.sdk").resolvedPath;
            FileUtil.DeleteFileOrDirectory(Sample);
            FileUtil.CopyFileOrDirectory(package + "/Samples~/LocationBasedGame", Sample);
            WriteToken();
            WriteServer();
            AssetDatabase.Refresh();
        }

        static void WriteToken()
        {
            const string key = "MAPBOX_PUBLIC_TOKEN=";
            var token = File.ReadLines("../.env").FirstOrDefault(l => l.StartsWith(key))?.Substring(key.Length).Trim();
            if (token == null || !token.StartsWith("pk.")) throw new Exception("MAPBOX_PUBLIC_TOKEN is missing from .env");
            Directory.CreateDirectory("Assets/Resources/Mapbox");
            // Telemetry would send players' locations to Mapbox.
            File.WriteAllText("Assets/Resources/Mapbox/MapboxConfiguration.txt",
                $"{{\"AccessToken\":\"{token}\",\"TelemetryEnabled\":false}}");
        }

        /// Where the practice server is, and the key for signing in to it. Kept
        /// out of git; see play.sh.
        static void WriteServer()
        {
            const string key = "STRIFE_DEV_KEY=";
            var secret = File.ReadLines("../.env").FirstOrDefault(l => l.StartsWith(key))?.Substring(key.Length).Trim();
            if (secret == null) throw new Exception("STRIFE_DEV_KEY is missing from .env; run play.sh once");
            var ask = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/sbin/scutil", "--get LocalHostName") { RedirectStandardOutput = true, UseShellExecute = false });
            var host = ask.StandardOutput.ReadToEnd().Trim();
            Directory.CreateDirectory("Assets/Resources/Local");
            File.WriteAllText("Assets/Resources/Local/server.txt", $"http://{host}.local:8090\n{secret}\n");
            // The match server, once there is one; see matches/README.md.
            string Setting(string name) => File.ReadLines("../.env").FirstOrDefault(l => l.StartsWith(name + "="))?.Substring(name.Length + 1).Trim() ?? "";
            File.WriteAllText("Assets/Resources/Local/matches.txt", $"{Setting("STRIFE_MATCHES")}\n{Setting("STRIFE_KEY")}\n");
        }

        /// Lets the app reach a server on the same Wi-Fi.
        [UnityEditor.Callbacks.PostProcessBuild]
        static void Permissions(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;
            var plist = new UnityEditor.iOS.Xcode.PlistDocument();
            plist.ReadFromFile(path + "/Info.plist");
            plist.root.SetString("NSLocalNetworkUsageDescription", "This practice version of Strife plays through a server on your Wi-Fi.");
            plist.WriteToFile(path + "/Info.plist");
        }

        public static void Setup()
        {
            WriteServer();
            AssetDatabase.Refresh();
            Settings();
            Scene();
            AssetDatabase.SaveAssets();
        }

        static void Settings()
        {
            PlayerSettings.companyName = "Strife";
            PlayerSettings.productName = "Strife";
            PlayerSettings.enableFrameTimingStats = true;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.DevelopmentOnly; // the practice server has no certificate
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.playstrife.app");
            PlayerSettings.iOS.targetOSVersionString = "16.0";
            PlayerSettings.iOS.locationUsageDescription = "Strife shows you on the map and lets you act at places you are near.";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            settings.FindProperty("activeInputHandler").intValue = 0; // the Mapbox SDK uses the classic input system
            settings.ApplyModifiedPropertiesWithoutUndo();

            var path = Own + "/Pipeline.asset";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (pipeline == null)
            {
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, Own + "/Renderer.asset");
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, path);
            }
            pipeline.msaaSampleCount = 4;
            pipeline.shadowDistance = 700;
            pipeline.shadowCascadeCount = 2;
            pipeline.mainLightShadowmapResolution = 2048;
            pipeline.supportsHDR = true;
            var pipelineFields = new SerializedObject(pipeline);
            pipelineFields.FindProperty("m_SoftShadowsSupported").boolValue = true;
            pipelineFields.ApplyModifiedPropertiesWithoutUndo();
            Lens(AssetDatabase.LoadAssetAtPath<UniversalRendererData>(Own + "/Renderer.asset"));
            EditorUtility.SetDirty(pipeline);
            GraphicsSettings.defaultRenderPipeline = pipeline;

            // Unity otherwise picks up the Mapbox SDK's own copy of these settings,
            // which turns on an old rendering path that Unity 6.3 refuses to build.
            var globalPath = Own + "/UrpGlobalSettings.asset";
            if (AssetDatabase.LoadMainAssetAtPath(globalPath) == null)
                AssetDatabase.CopyAsset("Packages/com.mapbox.sdk/Runtime/Mapbox/Example/URP/UniversalRenderPipelineGlobalSettings.asset", globalPath);
            var global = AssetDatabase.LoadAssetAtPath<RenderPipelineGlobalSettings>(globalPath);
            var values = new SerializedObject(global);
            for (var p = values.GetIterator(); p.Next(true);)
                if (p.name == "m_EnableRenderCompatibilityMode") p.boolValue = false;
            values.ApplyModifiedPropertiesWithoutUndo();
            EditorGraphicsSettings.SetRenderPipelineGlobalSettingsAsset<UniversalRenderPipeline>(global);
        }

        /// Adds the close-up lens blur to the renderer.
        static void Lens(UniversalRendererData renderer)
        {
            if (renderer.rendererFeatures.Any(f => f is FullScreenPassRendererFeature)) return;
            var lens = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
            lens.name = "Tilt shift";
            lens.passMaterial = Paint("TiltShift", "Strife/TiltShift");
            lens.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing;
            AssetDatabase.AddObjectToAsset(lens, renderer);
            renderer.rendererFeatures.Add(lens);
            renderer.SetDirty();
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
        }

        static Material Paint(string name, string shader, string keyword = null)
        {
            var path = $"{Own}/World/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find(shader));
                AssetDatabase.CreateAsset(m, path);
            }
            m.shaderKeywords = keyword == null ? Array.Empty<string>() : new[] { keyword };
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        static VolumeProfile Grade()
        {
            const string path = Own + "/World/Grade.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            T Add<T>() where T : VolumeComponent
            {
                var c = profile.Add<T>(true);
                AssetDatabase.AddObjectToAsset(c, profile);
                return c;
            }
            Add<Tonemapping>().mode.value = TonemappingMode.Neutral;
            var bloom = Add<Bloom>();
            (bloom.threshold.value, bloom.intensity.value, bloom.scatter.value) = (1.05f, .55f, .6f);
            var color = Add<ColorAdjustments>();
            (color.postExposure.value, color.contrast.value, color.saturation.value) = (.05f, 7, 3);
            var vignette = Add<Vignette>();
            (vignette.intensity.value, vignette.smoothness.value) = (.2f, .5f);
            return profile;
        }

        static void Scene()
        {
            var scene = EditorSceneManager.OpenScene(Sample + "/LocationGame.unity");
            GameObject Find(string name) => scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true))
                .FirstOrDefault(t => t.name == name)?.gameObject ?? throw new Exception(name + " is missing from the sample scene");

            var map = Find("Map").GetComponent<MapboxMapBehaviour>();
            var player = Find("MapboxAstronaut").transform;
            var locations = Find("LocationModule").GetComponent<LocationProviderFactory>();
            var recenter = locations.GetComponent<ShiftMapForDistance>();
            var areaFile = AssetDatabase.LoadAssetAtPath<TextAsset>(Own + "/Resources/echo-park.json");
            var area = JsonUtility.FromJson<AreaMap.File>(areaFile.text);
            var start = area.sites.First(s => s.name == "Echo Park Lake");
            // Beside the landmark, inside its reach but not in its pillar.
            var at = FormattableString.Invariant($"{start.lat - .0003},{start.lng}");

            // Map: drawn by us, starting at the lake.
            map.MapInformation = new Mapbox.BaseModule.Map.MapInformation(at, 45, 1, 15);
            UnityEngine.Object.DestroyImmediate(map.GetComponent<StaticApiLayerModuleScript>());
            UnityEngine.Object.DestroyImmediate(map.GetComponent<Mapbox.VectorModule.Unity.VectorLayerModuleScript>());
            var world = map.gameObject.AddComponent<MiniatureMap>();
            world.Settings.DataSettings = new() { CacheSize = 100, ClampDataLevelToMax = 15 };
            world.GroundMaterial = Paint("Ground", "Strife/Miniature", "_KIND_GROUND");
            world.BuildingMaterial = Paint("Building", "Strife/Miniature", "_KIND_BUILDING");
            world.WaterMaterial = Paint("Water", "Strife/Miniature", "_KIND_WATER");
            world.PlantMaterial = Paint("Plant", "Strife/Miniature", "_KIND_PLANT");
            var pieces = world.PieceMaterial = Paint("Piece", "Strife/Miniature", "_KIND_PIECE");
            world.GlowMaterial = Paint("Glow", "Strife/Glow");
            var life = map.gameObject.AddComponent<Life>();
            life.Look = world;
            life.Around = player;
            var hidden = new SerializedObject(map);
            hidden.FindProperty("_tileCreatorBehaviour").objectReferenceValue = null;
            hidden.FindProperty("_defaultTileMaterial").objectReferenceValue = Paint("Nothing", "Strife/Nothing");
            hidden.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(map);
            var factory = new SerializedObject(locations);
            factory.FindProperty("EditorLatitudeLongitude").stringValue = at;
            factory.ApplyModifiedPropertiesWithoutUndo();

            var sun = Find("Directional Light").GetComponent<Light>();
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1;
            var sky = new GameObject("Sky").AddComponent<Sky>();
            sky.Sun = sun;
            (sky.Latitude, sky.Longitude) = (area.lat, area.lng);
            var grade = new GameObject("Grade").AddComponent<Volume>();
            grade.isGlobal = true;
            grade.sharedProfile = Grade();

            // Camera: ours instead of the sample's rig.
            var camera = Find("MapCamera").GetComponent<Camera>();
            camera.transform.SetParent(null);
            camera.tag = "MainCamera";
            camera.fieldOfView = 40;
            camera.nearClipPlane = 8;
            camera.farClipPlane = 14000;
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.renderShadows = true;
            camera.clearFlags = CameraClearFlags.Skybox;
            RenderSettings.skybox = Paint("Sky", "Strife/Sky");
            var orbit = camera.gameObject.AddComponent<OrbitCamera>();
            // The location moves the player itself. Our Pawn does the walking, so the sample's walker goes.
            UnityEngine.Object.DestroyImmediate(player.GetComponent<Mapbox.Examples.CharacterMovement>());
            UnityEngine.Object.DestroyImmediate(player.GetComponent<Animator>());
            locations.GetComponent<SnapTransformToLocationProvider>()._transform = player;
            recenter.TransformsToShift = new[] { player };
            foreach (var name in new[] { "CameraRoot", "Plane", "Minimap", "Infobox1", "Loading screen", "MaxRange", "Quad (1)", "Sphere" })
                UnityEngine.Object.DestroyImmediate(Find(name));
            Find("Attribution").SetActive(true); // required by Mapbox and OpenStreetMap

            var bold = AssetDatabase.LoadAssetAtPath<Font>(Own + "/Fonts/Sansita-Bold.ttf");
            var game = new GameObject("Game").AddComponent<Game>();
            (game.Map, game.Location, game.Player, game.AreaName) = (map, locations, player, area.name);

            var ours = new GameObject("Area").AddComponent<AreaMap>();
            (ours.Map, ours.Recenter, ours.AreaFile, ours.PieceMaterial, ours.RingMaterial, ours.Font, ours.Game) = (map, recenter, areaFile, pieces, Paint("Ring", "Strife/Glow", "_RING"), bold, game);

            var pawn = new GameObject("Player").AddComponent<Pawn>();
            (pawn.Follow, pawn.Recenter, pawn.Material, pawn.RingMaterial) = (player, recenter, pieces, Paint("Ring", "Strife/Glow", "_RING"));
            foreach (var part in player.GetComponentsInChildren<Renderer>(true)) part.enabled = false;
            (orbit.Target, orbit.Area, orbit.Game) = (pawn.transform, ours, game);

            var canvas = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(390, 844);
            var hud = canvas.AddComponent<Hud>();
            (hud.Game, hud.Pawn, hud.Bold, hud.Plain) = (game, pawn, bold, AssetDatabase.LoadAssetAtPath<Font>(Own + "/Fonts/Sansita-Regular.ttf"));

            var practice = new GameObject("Practice").AddComponent<PracticeRound>();
            (practice.Game, practice.Pawn, practice.Recenter, practice.Orbit, practice.Canvas) = (game, pawn, recenter, orbit, canvas.transform);
            (practice.Blocks, practice.Piece, practice.Ring) = (AssetDatabase.LoadAssetAtPath<TextAsset>(Own + "/Resources/practice.json"), pieces, pawn.RingMaterial);
            (practice.Bold, practice.Clean, practice.Medium) = (hud.Bold, AssetDatabase.LoadAssetAtPath<Font>(Own + "/Fonts/FamiljenGrotesk-Bold.ttf"), AssetDatabase.LoadAssetAtPath<Font>(Own + "/Fonts/FamiljenGrotesk-SemiBold.ttf"));
            var sheet = (TextureImporter)AssetImporter.GetAtPath(Own + "/Resources/pieces.png");
            (sheet.alphaIsTransparency, sheet.wrapMode, sheet.textureCompression) = (true, TextureWrapMode.Clamp, TextureImporterCompression.CompressedHQ);
            sheet.SaveAndReimport();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        public static void Build()
        {
            WriteToken();
            WriteServer();
            AssetDatabase.Refresh();
            foreach (var guid in AssetDatabase.FindAssets("t:Shader", new[] { Own }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                // Unity would otherwise ship it and draw it in pink.
                if (ShaderUtil.ShaderHasError(AssetDatabase.LoadAssetAtPath<Shader>(path))) throw new Exception("Broken shader: " + path);
            }
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = "Build/iOS", target = BuildTarget.iOS, options = BuildOptions.Development,
            });
            if (report.summary.result != BuildResult.Succeeded) throw new Exception("Build " + report.summary.result);
        }
    }

    /// Plays the scene without a window and saves pictures of it.
    [InitializeOnLoad]
    public static class Preview
    {
        const string Key = "strife-preview";
static readonly (float distance, float heading, float hour)[] Shots = { (150, 20, 15), (420, -30, 16.2f), (210, 95, 12), (210, 268, 20.5f), (170, 215, 14.5f), (3200, 0, 11) };
        static double next;
        static int shot;

        static Preview()
        {
            if (!SessionState.GetBool(Key, false)) return;
            EditorApplication.update += Tick;
            next = EditorApplication.timeSinceStartup + 25;
        }

        /// Plays a short game against the server on this Mac; see Rehearsal.
        public static void Play()
        {
            EditorSceneManager.OpenScene("Assets/Strife/Game.unity");
            SessionState.SetBool(Rehearsal.Key, true);
            EditorApplication.EnterPlaymode();
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/Strife/Game.unity");
            SessionState.SetBool(Key, true);
            EditorApplication.EnterPlaymode();
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            var camera = Camera.main;
            var orbit = camera.GetComponent<OrbitCamera>();
            if (shot < Shots.Length) (orbit.Distance, orbit.Heading, UnityEngine.Object.FindFirstObjectByType<Sky>().Hour) = Shots[shot];
            if (EditorApplication.timeSinceStartup < next) return;
            var target = new RenderTexture(1170, 2532, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            camera.targetTexture = null;
            Directory.CreateDirectory("Build");
            File.WriteAllBytes($"Build/preview{shot}.png", image.EncodeToPNG());
            next = EditorApplication.timeSinceStartup + 8;
            if (++shot < Shots.Length) return;
            SessionState.SetBool(Key, false);
            EditorApplication.Exit(0);
        }
    }
}
