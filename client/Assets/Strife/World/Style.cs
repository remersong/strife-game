using System;
using UnityEngine;

namespace Strife.World
{
    /// Which look the world is drawn in: the detailed miniature, a simpler one
    /// of painted game pieces, or a hand-carved toy theater.
    public static class Style
    {
        public enum Look { Miniature, Board, Workshop }

        const string Key = "look";
        /// Whether players can switch between looks in the app.
        public static readonly bool Picker = false;

        public static Look Now { get; private set; } = Look.Workshop;
        /// Simple pieces that pop up from a board, whether painted or carved.
        public static bool Board => Now != Look.Miniature;
        /// Carved by hand.
        public static bool Craft => Now == Look.Workshop;
        public static string Name => Now switch { Look.Miniature => "Miniature", Look.Board => "Board game", _ => "Workshop" };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Load()
        {
            var asked = Environment.GetEnvironmentVariable("STRIFE_LOOK");
            // Only a choice made with the picker counts, and that is hidden for now.
            if (string.IsNullOrEmpty(asked) && Picker) asked = PlayerPrefs.GetString(Key, "");
            Now = Enum.TryParse<Look>(asked, true, out var look) ? look : Look.Workshop;
            Rise(0);
        }

        /// Takes effect when the scene is loaded again.
        public static void Switch()
        {
            Now = (Look)(((int)Now + 1) % 3);
            PlayerPrefs.SetString(Key, Now.ToString());
            Rise(0);
        }

        /// How far from the player pieces stand up from the board.
        public static void Rise(float reach) => Shader.SetGlobalVector("_Board", new Vector4(Board ? 1 : 0, reach, Craft ? 1 : 0, 0));
    }
}
