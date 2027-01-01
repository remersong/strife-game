using System;
using UnityEngine;
using UnityEngine.UI;

namespace Strife
{
    /// The carved pieces the interface shows, cut from one sheet. It is drawn by
    /// client/pieces/draw.sh.
    public static class Pieces
    {
        public enum Kind { Wood, Stone, Iron, Power, House, Walls, Mortar, Mill, Rail, Mine, Red, Blue, Free, Map, City, Blank,
            Attack, Build, Chart, Walker, Cross, Flag, Lock, Troop, TroopEdge }

        static Texture2D sheet;
        static readonly Sprite[] cut = new Sprite[Enum.GetValues(typeof(Kind)).Length];

        public static Sprite Get(Kind kind)
        {
            if (cut[(int)kind] != null) return cut[(int)kind];
            sheet ??= Resources.Load<Texture2D>("pieces");
            float size = sheet.width / 8f, x = (int)kind % 8 * size, y = sheet.height - ((int)kind / 8 + 1) * size;
            // Some are drawn smaller than others. Side by side they should look alike.
            var trim = size * kind switch { Kind.Wood => .05f, Kind.Stone => .12f, Kind.Iron => .2f, Kind.Power => .04f, _ => 0 };
            return cut[(int)kind] = Sprite.Create(sheet, new Rect(x + trim, y + trim, size - 2 * trim, size - 2 * trim), Vector2.one / 2, size - 2 * trim, 0, SpriteMeshType.FullRect);
        }

        public static Kind Goods(int makes) => Kind.Wood + makes;

        /// Placed from the top left, in points.
        public static Image Put(Transform on, Kind kind, float x, float y, float size)
        {
            var i = Paper.At(on, x, y, size, size, kind.ToString()).gameObject.AddComponent<Image>();
            (i.sprite, i.raycastTarget) = (Get(kind), false);
            return i;
        }
    }
}
