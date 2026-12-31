using System;
using System.IO;
using System.Linq;
using Mapbox.BaseModule.Data.Interfaces;
using Mapbox.Example.Scripts.Map;
using Mapbox.Example.Scripts.ModuleBehaviours;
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

        public static void Setup()
        {
            Settings();
            Scene();
            AssetDatabase.SaveAssets();
        }

        static void Settings()
        {
            PlayerSettings.companyName = "Strife";
            PlayerSettings.productName = "Strife";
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
            pipeline.shadowDistance = 800;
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

        static Material Unlit(string name, Color color)
        {
            var path = $"{Own}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Cull", 0); // lines are seen from both sides
            EditorUtility.SetDirty(m);
            return m;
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
            var area = JsonUtility.FromJson<AreaMap.Area>(areaFile.text);
            var start = area.sites.First(s => s.name == "Echo Park Lake");
            // Beside the landmark, inside its reach but not in its pillar.
            var at = FormattableString.Invariant($"{start.lat - .0003},{start.lng}");

            // Map: dark style, starting at the lake.
            map.MapInformation = new Mapbox.BaseModule.Map.MapInformation(at, 45, 1, 15);
            map.GetComponent<StaticApiLayerModuleScript>().Settings.SourceType = ImagerySourceType.MapboxDark;
            EditorUtility.SetDirty(map);
            var factory = new SerializedObject(locations);
            factory.FindProperty("EditorLatitudeLongitude").stringValue = at;
            factory.ApplyModifiedPropertiesWithoutUndo();

            // Neutral light, so buildings read as gray and landmarks stand out.
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.20f, .23f, .29f);
            var sun = Find("Directional Light").GetComponent<Light>();
            sun.color = new Color(.80f, .87f, 1);
            sun.intensity = .35f;

            // Camera: ours instead of the sample's rig.
            var camera = Find("MapCamera").GetComponent<Camera>();
            camera.transform.SetParent(null);
            camera.tag = "MainCamera";
            camera.nearClipPlane = 2;
            camera.farClipPlane = 9000;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.05f, .06f, .08f);
            camera.gameObject.AddComponent<OrbitCamera>().Target = player;
            recenter.TransformsToShift = recenter.TransformsToShift.Where(t => t != null && t.name != "CameraRoot").ToArray();
            foreach (var name in new[] { "CameraRoot", "Plane", "Minimap", "Infobox1", "Loading screen", "MaxRange", "Quad (1)", "Sphere" })
                UnityEngine.Object.DestroyImmediate(Find(name));
            Find("Attribution").SetActive(true); // required by Mapbox and OpenStreetMap

            var ours = new GameObject("Area").AddComponent<AreaMap>();
            ours.Map = map;
            ours.Recenter = recenter;
            ours.AreaFile = areaFile;
            ours.CityMaterial = Unlit("City", new Color(.95f, .70f, .22f));
            ours.BlockMaterial = Unlit("Block", new Color(.30f, .62f, .96f));
            ours.ZoneMaterial = Unlit("Zone", new Color(.35f, .48f, .66f));

            AddHud(map, locations, area.name);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        static void AddHud(MapboxMapBehaviour map, LocationProviderFactory locations, string areaName)
        {
            var canvas = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(390, 844);
            var safe = Child("Safe area", canvas.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var bar = Child("Status", safe, new Vector2(0, 1), Vector2.one, new Vector2(16, -52), new Vector2(-16, -12));
            bar.gameObject.AddComponent<Image>().color = new Color(.08f, .09f, .11f, .85f);
            var status = Label(bar, 15);

            var button = Child("Switch", safe, Vector2.zero, new Vector2(1, 0), new Vector2(72, 40), new Vector2(-72, 90));
            button.gameObject.AddComponent<Image>().color = new Color(.95f, .70f, .22f);
            var label = Label(button, 17);
            label.color = new Color(.08f, .09f, .11f);

            var hud = canvas.AddComponent<Hud>();
            hud.Map = map;
            hud.Location = locations;
            hud.AreaName = areaName;
            hud.Safe = safe;
            hud.Status = status;
            hud.ButtonLabel = label;
            hud.Switch = button.gameObject.AddComponent<Button>();
        }

        static RectTransform Child(string name, Transform parent, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false);
            (r.anchorMin, r.anchorMax, r.offsetMin, r.offsetMax) = (min, max, offsetMin, offsetMax);
            return r;
        }

        static Text Label(RectTransform parent, int size)
        {
            var t = Child("Label", parent, Vector2.zero, Vector2.one, new Vector2(8, 0), new Vector2(-8, 0)).gameObject.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = size;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }

        public static void Build()
        {
            WriteToken();
            AssetDatabase.Refresh();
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
        static readonly (float distance, float heading)[] Shots = { (420, 0), (3200, 0) };
        static double next;
        static int shot;

        static Preview()
        {
            if (!SessionState.GetBool(Key, false)) return;
            EditorApplication.update += Tick;
            next = EditorApplication.timeSinceStartup + 25;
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
            if (shot < Shots.Length) (orbit.Distance, orbit.Heading) = Shots[shot];
            if (EditorApplication.timeSinceStartup < next) return;
            var target = new RenderTexture(780, 1688, 24);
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
