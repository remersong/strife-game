using System;
using UnityEngine;

namespace Strife.World
{
    /// Lights the world by the real position of the sun where the player is.
    public class Sky : MonoBehaviour
    {
        public Light Sun;
        public static float Here { get; private set; }
        /// The way toward the sun, or the moon after dark.
        public static Vector3 Light { get; private set; }
        public double Latitude = 34.07, Longitude = -118.26;
        [Tooltip("Local solar hour to show, or below 0 for the real time.")] public float Hour = -1;

        struct Look { public float height; public Color sun, top, side, haze, zenith; public float power, night; }

        static Color C(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);

        // By the sun's height in degrees.
        static readonly Look[] Looks =
        {
            new() { height = -12, sun = C(0xA6BCF5), power = .85f, top = C(0x6478B8), side = C(0x465488), haze = C(0x3A4678), zenith = C(0x141B40), night = 1 },
            new() { height = -3, sun = C(0xD0A6CC), power = .7f, top = C(0x8478B0), side = C(0x72608C), haze = C(0xC08CA0), zenith = C(0x3E447E), night = .8f },
            new() { height = 4, sun = C(0xFFB978), power = 1.2f, top = C(0xB2B0D0), side = C(0xAE9CA4), haze = C(0xFFCDA2), zenith = C(0x7E9CCC), night = .25f },
            new() { height = 18, sun = C(0xFFE9C8), power = 1.32f, top = C(0xBCD0EA), side = C(0xB2B0A8), haze = C(0xDCEAEE), zenith = C(0x72B2E4), night = 0 },
            new() { height = 50, sun = C(0xFFF4DE), power = 1.36f, top = C(0xC4DAF0), side = C(0xB6B4AC), haze = C(0xD2E9F4), zenith = C(0x5CA8E6), night = 0 },
        };

        // For the toy theater: a painted backdrop rather than a real sky.
        static readonly Look[] Painted =
        {
            new() { height = -12, sun = C(0xC2BCFF), power = .85f, top = C(0x8274C4), side = C(0x5E4C8E), haze = C(0x6A5296), zenith = C(0x241C54), night = 1 },
            new() { height = -3, sun = C(0xF0A8C0), power = .8f, top = C(0x9A7CB8), side = C(0x845E90), haze = C(0xE0909C), zenith = C(0x4C3C80), night = .8f },
            new() { height = 4, sun = C(0xFFBE84), power = 1.2f, top = C(0xC8B0CC), side = C(0xB89AA0), haze = C(0xFFC79C), zenith = C(0xC77F9A), night = .25f },
            new() { height = 18, sun = C(0xFFE6C0), power = 1.32f, top = C(0xCAD6DC), side = C(0xBCAEA2), haze = C(0xF9E6C6), zenith = C(0x86C6BC), night = 0 },
            new() { height = 50, sun = C(0xFFF0D6), power = 1.36f, top = C(0xCEDCDE), side = C(0xBEB2A6), haze = C(0xF6EBD2), zenith = C(0x74BEB8), night = 0 },
        };

        static Texture2D noise, leaves;

        void Awake()
        {
            // Held on to, or they would be cleared away when a scene is loaded again.
            noise = noise != null ? noise : Textures.Noise();
            leaves = leaves != null ? leaves : Textures.Leaves();
            Shader.SetGlobalTexture("_WorldNoise", noise);
            Shader.SetGlobalTexture("_Leaves", leaves);
        }

        void Update()
        {
            Here = (float)Latitude;
            var now = DateTime.UtcNow;
            var solar = Hour >= 0 ? Hour : (now.TimeOfDay.TotalHours + Longitude / 15 + 48) % 24;
            var tilt = -23.44 * Math.Cos(2 * Math.PI * (now.DayOfYear + 10) / 365.0) * Math.PI / 180;
            double lat = Latitude * Math.PI / 180, angle = (solar - 12) * Math.PI / 12;
            var up = Math.Sin(lat) * Math.Sin(tilt) + Math.Cos(lat) * Math.Cos(tilt) * Math.Cos(angle);
            var north = Math.Cos(lat) * Math.Sin(tilt) - Math.Sin(lat) * Math.Cos(tilt) * Math.Cos(angle);
            var east = -Math.Cos(tilt) * Math.Sin(angle);
            var height = (float)(Math.Asin(up) * 180 / Math.PI);

            var i = 1;
            var looks = Style.Craft ? Painted : Looks;
            while (i < looks.Length - 1 && looks[i].height < height) i++;
            Look a = looks[i - 1], b = looks[i];
            var t = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a.height, b.height, height));

            // After dark the moon lights from where the sun would be, never from below
            // or so low that shadows run forever.
            var flat = new Vector3((float)east, 0, (float)north).normalized;
            var shown = Mathf.Clamp(Mathf.Abs(height), 28, 58) * Mathf.Deg2Rad;
            Sun.transform.rotation = Quaternion.LookRotation(-(flat * Mathf.Cos(shown) + Vector3.up * Mathf.Sin(shown)));
            Light = -Sun.transform.forward;
            Sun.color = Color.Lerp(a.sun, b.sun, t);
            Sun.intensity = Mathf.Lerp(a.power, b.power, t);
            Color haze = Color.Lerp(a.haze, b.haze, t);
            Shader.SetGlobalColor("_AmbientTop", Color.Lerp(a.top, b.top, t));
            Shader.SetGlobalColor("_AmbientSide", Color.Lerp(a.side, b.side, t));
            Shader.SetGlobalColor("_Haze", haze);
            Shader.SetGlobalFloat("_Night", Mathf.Lerp(a.night, b.night, t));
            Shader.SetGlobalColor("_Zenith", Color.Lerp(a.zenith, b.zenith, t));
        }
    }
}
