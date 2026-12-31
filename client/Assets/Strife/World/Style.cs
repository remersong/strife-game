using System;
using UnityEngine;

namespace Strife.World
{
    /// Which of the two looks the world is drawn in: the detailed miniature,
    /// or a simpler one made of painted wooden game pieces.
    public static class Style
    {
        const string Key = "look";

        public static bool Board { get; private set; } = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Load()
        {
            var asked = Environment.GetEnvironmentVariable("STRIFE_LOOK");
            Board = (string.IsNullOrEmpty(asked) ? PlayerPrefs.GetString(Key, "board") : asked) == "board";
            Rise(0);
        }

        /// Takes effect when the scene is loaded again.
        public static void Switch()
        {
            Board = !Board;
            PlayerPrefs.SetString(Key, Board ? "board" : "miniature");
            Rise(0);
        }

        /// How far from the player pieces stand up from the board.
        public static void Rise(float reach) => Shader.SetGlobalVector("_Board", new Vector4(Board ? 1 : 0, reach, 0, 0));
    }
}
