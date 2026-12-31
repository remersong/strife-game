using System;
using UnityEngine;

namespace Strife.World
{
    /// Lights the world by the real position of the sun where the player is.
    public class Sky : MonoBehaviour
    {
        public Light Sun;
        public double Latitude = 34.07, Longitude = -118.26;
        [Tooltip("Local solar hour to show, or below 0 for the real time.")] public float Hour = -1;

        struct Look { public float height; public Color sun, top, side, haze; public float power, night; }

        static Color C(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);

        // By the sun's height in degrees.
        static readonly Look[] Looks =
        {
            new() { height = -12, sun = C(0x9DB6F2), power = .8f, top = C(0x5A70AE), side = C(0x3E4C80), haze = C(0x26315C), night = 1 },
            new() { height = -3, sun = C(0xC79BC4), power = .5f, top = C(0x7468A0), side = C(0x6A527C), haze = C(0x8C6690), night = .85f },
            new() { height = 4, sun = C(0xFFB26E), power = 1.5f, top = C(0xA9A6C8), side = C(0xA8949C), haze = C(0xF2B58C), night = .3f },
            new() { height = 18, sun = C(0xFFEACC), power = 1.95f, top = C(0xA9B9D6), side = C(0x9C9C9A), haze = C(0xEFE0C8), night = 0 },
            new() { height = 50, sun = C(0xFFF0D2), power = 2f, top = C(0xB4C8E2), side = C(0xA29D92), haze = C(0xDCE6EA), night = 0 },
        };

        void Update()
        {
            var now = DateTime.UtcNow;
            var solar = Hour >= 0 ? Hour : (now.TimeOfDay.TotalHours + Longitude / 15 + 48) % 24;
            var tilt = -23.44 * Math.Cos(2 * Math.PI * (now.DayOfYear + 10) / 365.0) * Math.PI / 180;
            double lat = Latitude * Math.PI / 180, angle = (solar - 12) * Math.PI / 12;
            var up = Math.Sin(lat) * Math.Sin(tilt) + Math.Cos(lat) * Math.Cos(tilt) * Math.Cos(angle);
            var north = Math.Cos(lat) * Math.Sin(tilt) - Math.Sin(lat) * Math.Cos(tilt) * Math.Cos(angle);
            var east = -Math.Cos(tilt) * Math.Sin(angle);
            var height = (float)(Math.Asin(up) * 180 / Math.PI);

            var i = 1;
            while (i < Looks.Length - 1 && Looks[i].height < height) i++;
            Look a = Looks[i - 1], b = Looks[i];
            var t = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a.height, b.height, height));

            // After dark the moon lights from where the sun would be, never from below
            // or so low that shadows run forever.
            var flat = new Vector3((float)east, 0, (float)north).normalized;
            var shown = Mathf.Clamp(Mathf.Abs(height), 24, 58) * Mathf.Deg2Rad;
            Sun.transform.rotation = Quaternion.LookRotation(-(flat * Mathf.Cos(shown) + Vector3.up * Mathf.Sin(shown)));
            Sun.color = Color.Lerp(a.sun, b.sun, t);
            Sun.intensity = Mathf.Lerp(a.power, b.power, t);
            Color haze = Color.Lerp(a.haze, b.haze, t);
            Shader.SetGlobalColor("_AmbientTop", Color.Lerp(a.top, b.top, t));
            Shader.SetGlobalColor("_AmbientSide", Color.Lerp(a.side, b.side, t));
            Shader.SetGlobalColor("_Haze", haze);
            Shader.SetGlobalFloat("_Night", Mathf.Lerp(a.night, b.night, t));
            if (Camera.main != null) Camera.main.backgroundColor = haze;
        }
    }
}
