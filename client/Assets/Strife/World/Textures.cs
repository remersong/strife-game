using UnityEngine;

namespace Strife.World
{
    /// The few textures the world needs, painted by code when the app starts.
    public static class Textures
    {
        const int Size = 256;

        /// Repeating noise: broad, fine, grass blades, clouds.
        public static Texture2D Noise()
        {
            var random = new System.Random(7);
            float[][] grids = { Grid(random), Grid(random), Grid(random) };
            var blades = new float[Size * Size];
            for (var n = 0; n < 5200; n++)
            {
                float x = random.Next(Size), y = random.Next(Size), lean = (float)random.NextDouble() * .8f - .4f, light = (float)random.NextDouble();
                var length = random.Next(5, 13);
                for (var i = 0; i < length; i++)
                {
                    var at = (((int)y + i) % Size) * Size + (((int)(x + lean * i) % Size) + Size) % Size;
                    blades[at] = Mathf.Lerp(blades[at], light * (.45f + .55f * i / length), .8f);
                }
            }
            var pixels = new Color[Size * Size];
            for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                pixels[y * Size + x] = new Color(Layers(grids[0], x, y, 4, 4), Layers(grids[1], x, y, 16, 3), blades[y * Size + x], Layers(grids[2], x, y, 4, 5));
            return Make(pixels, true);
        }

        /// A clump of leaves, with see-through gaps around it.
        public static Texture2D Leaves()
        {
            var random = new System.Random(3);
            var pixels = new Color[Size * Size];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = new Color(.55f, .55f, .55f, 0);
            for (var n = 0; n < 210; n++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2, far = Mathf.Sqrt((float)random.NextDouble()) * .39f;
                var center = new Vector2(.5f + Mathf.Cos(angle) * far, .5f + Mathf.Sin(angle) * far) * Size;
                var turn = angle + ((float)random.NextDouble() - .5f) * 1.6f;
                var along = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn));
                float length = random.Next(15, 24), width = length * .42f, light = .62f + .38f * n / 210 + ((float)random.NextDouble() - .5f) * .16f;
                for (var y = -25; y <= 25; y++)
                for (var x = -25; x <= 25; x++)
                {
                    var p = new Vector2(x, y);
                    float u = Vector2.Dot(p, along) / length, v = (p.x * -along.y + p.y * along.x) / width;
                    if (Mathf.Abs(v) > 1 - u * u || Mathf.Abs(u) > 1) continue;
                    int px = (int)center.x + x, py = (int)center.y + y;
                    if (px < 0 || py < 0 || px >= Size || py >= Size) continue;
                    var shade = light * (Mathf.Abs(v) < .12f ? .88f : 1) * (v > 0 ? 1 : .93f);
                    pixels[py * Size + px] = new Color(shade, shade, shade, 1);
                }
            }
            return Make(pixels, false);
        }

        static Texture2D Make(Color[] pixels, bool repeat)
        {
            var t = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            t.SetPixels(pixels);
            t.Apply(true, true);
            return t;
        }

        static float[] Grid(System.Random random)
        {
            var g = new float[Size * Size];
            for (var i = 0; i < g.Length; i++) g[i] = (float)random.NextDouble();
            return g;
        }

        static float Layers(float[] grid, int x, int y, int cells, int count)
        {
            float sum = 0, weight = .5f, total = 0;
            for (var o = 0; o < count; o++, cells *= 2, weight *= .5f)
            {
                float fx = x * cells / (float)Size, fy = y * cells / (float)Size;
                int ix = (int)fx, iy = (int)fy;
                float At(int a, int b) => grid[(b % cells + o * 37) % Size * Size + a % cells + o * 11];
                float sx = Mathf.SmoothStep(0, 1, fx - ix), sy = Mathf.SmoothStep(0, 1, fy - iy);
                sum += weight * Mathf.Lerp(Mathf.Lerp(At(ix, iy), At(ix + 1, iy), sx), Mathf.Lerp(At(ix, iy + 1), At(ix + 1, iy + 1), sx), sy);
                total += weight;
            }
            return Mathf.Clamp01((sum / total - .5f) * 1.7f + .5f);
        }
    }
}
