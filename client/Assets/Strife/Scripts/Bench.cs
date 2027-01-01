using System;
using System.Collections;
using System.Collections.Generic;
using Strife.World;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Strife
{
    /// Times each part of the picture on a real phone. Only runs in development
    /// builds started with STRIFE_BENCH set; see client/bench.sh.
    public class Bench : MonoBehaviour
    {
        static bool Battle => Debug.isDebugBuild && Environment.GetEnvironmentVariable("STRIFE_BENCH") == "battle";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Prepare()
        {
            if (Battle) PracticeRound.StartWith();
        }

        [RuntimeInitializeOnLoadMethod]
        static void Begin()
        {
            if (Debug.isDebugBuild && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STRIFE_BENCH")))
                new GameObject("Bench").AddComponent<Bench>();
        }

        IEnumerator Start()
        {
            Say($"{SystemInfo.deviceModel} {Screen.width}x{Screen.height}");
            yield return new WaitForSeconds(14);
            var orbit = FindFirstObjectByType<OrbitCamera>();
            var sky = FindFirstObjectByType<Sky>();
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var data = Camera.main.GetUniversalAdditionalCameraData();
            var far = 3200f;
            var close = orbit.Distance;
            Say($"asked for {Application.targetFrameRate} fps, vsync {QualitySettings.vSyncCount}, low power mode {UnityEngine.iOS.Device.lowPowerModeEnabled}, screen {Screen.currentResolution.refreshRateRatio.value:0} Hz");
            FindFirstObjectByType<OrbitCamera>().Locked = true;

            if (Battle)
            {
                yield return Fight(orbit, sky);
                Say("done");
                yield break;
            }

            foreach (var (label, distance, hour) in new[] { ("near", orbit.Distance, 15f), ("far", far, 10f), ("night", orbit.Distance, 21f) })
            {
                (orbit.Distance, sky.Hour) = (distance, hour);
                yield return new WaitForSeconds(2);
                yield return Time(label);
                ScreenCapture.CaptureScreenshot($"bench-{label}.png");
                yield return new WaitForSeconds(1.5f);
            }
            (orbit.Distance, sky.Hour) = (close, 15);
            yield return new WaitForSeconds(1.5f);

            void Parts(string name, bool on)
            {
                foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (r.name == name) r.enabled = on;
            }
            var tests = new List<(string, Action<bool>)>
            {
                ("without shadows", off => data.renderShadows = !off),
                ("without post effects", off => data.renderPostProcessing = !off),
                ("without smooth edges", off => pipeline.msaaSampleCount = off ? 1 : 4),
                ("at 70% resolution", off => pipeline.renderScale = off ? .7f : 1),
                ("without buildings", off => Parts("Buildings", !off)),
                ("without ground", off => Parts("Ground", !off)),
                ("without plants", off => TileView.ShowPlants = !off),
            };
            foreach (var (label, set) in tests)
            {
                set(true);
                yield return new WaitForSeconds(.7f);
                yield return Time(label);
                set(false);
            }
            Say("done");
        }

        /// A battle played by itself, looking for stutters as well as speed.
        static IEnumerator Fight(OrbitCamera orbit, Sky sky)
        {
            var round = FindFirstObjectByType<PracticeRound>();
            sky.Hour = 15;
            round.PlayItself();
            foreach (var (label, distance, speed) in new[] { ("near", 150f, 1f), ("board", 6400f, 4f), ("near", 150f, 4f) })
            {
                (orbit.Distance, round.Speed) = (distance, speed);
                yield return new WaitForSeconds(2);
                int frames = 0, late = 0;
                float worst = 0, start = UnityEngine.Time.realtimeSinceStartup;
                while (UnityEngine.Time.realtimeSinceStartup - start < 12)
                {
                    yield return null;
                    frames++;
                    worst = Mathf.Max(worst, UnityEngine.Time.unscaledDeltaTime);
                    if (UnityEngine.Time.unscaledDeltaTime > .025f) late++;
                }
                Say($"battle {label} at {speed}x: {frames / 12f:0} fps, {late} late frames, worst {worst * 1000:0} ms{Phone}");
                yield return Time("battle " + label);
                if (label == "board")
                {
                    var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
                    var data = Camera.main.GetUniversalAdditionalCameraData();
                    void Parts(bool on)
                    {
                        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                            if (r.name == "Buildings") r.enabled = on;
                    }
                    foreach (var (name, set) in new (string, Action<bool>)[]
                    {
                        ("without plants", off => TileView.ShowPlants = !off), ("without buildings", off => Parts(!off)),
                        ("at 70% resolution", off => pipeline.renderScale = off ? .7f : 1), ("without post effects", off => data.renderPostProcessing = !off),
                    })
                    {
                        set(true);
                        yield return new WaitForSeconds(.5f);
                        yield return Time("board " + name);
                        set(false);
                    }
                }
                ScreenCapture.CaptureScreenshot(label == "near" ? "bench-near.png" : "bench-far.png");
                yield return new WaitForSeconds(1);
            }
        }

        static IEnumerator Time(string label)
        {
            const int frames = 90;
            double cpu = 0, gpu = 0;
            var got = 0;
            var timing = new FrameTiming[1];
            var start = UnityEngine.Time.realtimeSinceStartup;
            for (var i = 0; i < frames; i++)
            {
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                if (FrameTimingManager.GetLatestTimings(1, timing) == 0) continue;
                cpu += timing[0].cpuMainThreadFrameTime;
                gpu += timing[0].gpuFrameTime;
                got++;
            }
            var each = (UnityEngine.Time.realtimeSinceStartup - start) / frames * 1000;
            Say($"{label}: {1000 / each:0} fps, frame {each:0.0} ms, cpu {cpu / Math.Max(1, got):0.0}, gpu {gpu / Math.Max(1, got):0.0}{Phone}");
        }

        #if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int StrifeHeat();
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern float StrifePace();
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int StrifeAsked();
        static string Phone => $", heat {StrifeHeat()}, iOS offers a frame every {StrifePace():0.0} ms (asked {StrifeAsked()})";
        #else
        static string Phone => "";
        #endif

        static void Say(string text) => Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "BENCH {0}", text);
    }
}
