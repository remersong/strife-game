using UnityEngine;

namespace Strife.World
{
    /// Curves the world down with distance, like the top of a small globe. The
    /// shaders do the same as Bend, for things placed by code.
    public static class Horizon
    {
        static Vector3 center;
        static float curve;

        public static Camera Camera { get; private set; }
        public static float Distance { get; private set; }
        public static Vector3 Center => center; // where the player is
        /// 0 at street level, 1 looking down on the whole board.
        public static float Overview { get; private set; }

        public static void Set(Camera camera, Vector3 around, float distance)
        {
            (Camera, center, Distance) = (camera, around, distance);
            Overview = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(700, 2400, distance));
            curve = Mathf.Lerp(1 / 5200f, 1 / 90000f, Overview);
            Shader.SetGlobalVector("_Horizon", new Vector4(center.x, center.z, curve, Overview));
        }

        public static Vector3 Bend(Vector3 p)
        {
            float x = p.x - center.x, z = p.z - center.z;
            return p + Vector3.down * ((x * x + z * z) * curve);
        }
    }
}
