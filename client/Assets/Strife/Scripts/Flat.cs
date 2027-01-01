using System;
using UnityEngine;
using UnityEngine.UI;

namespace Strife
{
    /// The interface kit: words and toys laid straight on the scene, which darkens
    /// a little behind them. There are no panels. Sizes are in points.
    public static class Flat
    {
        public static readonly Color32 White = new(255, 255, 255, 255), Ink = White, Soft = new(255, 255, 255, 205), Mist = new(255, 255, 255, 46), Line = new(255, 255, 255, 105),
            Deep = new(18, 58, 70, 255), Red = new(194, 63, 48, 255), Green = new(52, 112, 46, 255), Gray = new(255, 255, 255, 120), Bad = new(255, 176, 156, 255),
            Main = White, Plain = Mist; // the one button that matters, and the others
        public static Font Bold, Medium;

        static Sprite corner, glow;

        static Sprite Corner(float blur)
        {
            const int size = 200;
            var (t, pixels) = (new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp }, new Color32[size * size]);
            var radius = size / 2f - blur - 1;
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var outside = new Vector2(x + .5f - size / 2f, y + .5f - size / 2f).magnitude - radius;
                var a = blur > 0 ? Mathf.SmoothStep(1, 0, (outside + blur) / (2 * blur)) : Mathf.Clamp01(.5f - outside);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            t.SetPixels32(pixels);
            t.Apply(false, true);
            return Sprite.Create(t, new Rect(0, 0, size, size), Vector2.one / 2, 100, 0, SpriteMeshType.FullRect, Vector4.one * (size / 2 - 1));
        }

        /// A white round shape to stretch, for signs on the map.
        public static Sprite Blob => corner ??= Corner(0);

        static Sprite fade;

        /// Darkens the scene from one edge of the screen, so that white words can be read on it.
        public static void Fade(RectTransform on, bool down, float most)
        {
            if (fade == null)
            {
                var t = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (var y = 0; y < 64; y++) t.SetPixel(0, y, new Color(1, 1, 1, Mathf.SmoothStep(1, 0, y / 63f)));
                t.Apply(false, true);
                fade = Sprite.Create(t, new Rect(0, 0, 1, 64), Vector2.one / 2);
            }
            var i = on.gameObject.AddComponent<Image>();
            (i.sprite, i.color, i.raycastTarget) = (fade, new Color32(Deep.r, Deep.g, Deep.b, (byte)(most * 255)), false);
            if (down) on.localScale = new(1, -1, 1);
        }

        static Image Lay(RectTransform on, Sprite sprite, Color32 color, float scale)
        {
            var i = on.gameObject.AddComponent<Image>();
            (i.sprite, i.color, i.type, i.pixelsPerUnitMultiplier, i.raycastTarget) = (sprite, color, Image.Type.Sliced, scale, false);
            return i;
        }

        /// A rounded shape filling a box. Returns the part to recolor.
        public static Image Round(RectTransform on, Color32 color, float radius, bool shadow = false, bool touch = true)
        {
            corner ??= Corner(0);
            if (shadow)
            {
                glow ??= Corner(34);
                // The blur reaches as far out as it does in.
                var scale = 65 / (radius + 2);
                var out_ = 35 / scale;
                Lay(Paper.Box("Shadow", on, Vector2.zero, Vector2.one, new(-out_, -out_ - 3), new(out_, out_ - 3)), glow, new(18, 30, 48, 70), scale);
            }
            var i = Lay(Paper.Box("Shape", on, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), corner, color, 99 / radius);
            i.raycastTarget = touch;
            return i;
        }

        public static Text Write(Transform on, float x, float y, float width, float height, int size, Color32 color, bool bold = false, TextAnchor place = TextAnchor.MiddleLeft)
        {
            var t = Paper.At(on, x, y, width, height, "Text").gameObject.AddComponent<Text>();
            (t.font, t.fontSize, t.color, t.alignment, t.raycastTarget) = (bold ? Bold : Medium, size, color, place, false);
            (t.horizontalOverflow, t.verticalOverflow) = (HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow);
            return t;
        }

        /// Keeps words on one line, smaller if they have to be.
        public static Text OneLine(Text t, int least = 11)
        {
            (t.resizeTextForBestFit, t.resizeTextMinSize, t.resizeTextMaxSize, t.verticalOverflow) = (true, least, t.fontSize, VerticalWrapMode.Truncate);
            return t;
        }

        /// A button that shrinks a little under the finger.
        public class Push : Button
        {
            public Text Words;
            public Image Face;
            public bool Counts; // whether it is the one that matters

            public void Allow(bool yes)
            {
                interactable = yes;
                Face.color = yes && Counts ? Main : Plain;
                Words.color = !yes ? Gray : Counts ? Deep : White;
            }

            protected override void DoStateTransition(SelectionState state, bool instant) =>
                transform.localScale = Vector3.one * (state == SelectionState.Pressed ? .94f : 1);
        }

        public static Push Button(RectTransform on, string words, Color32 color, Action press, int size = 19)
        {
            var push = on.gameObject.AddComponent<Push>();
            (push.Face, push.Counts, push.transition) = (Round(on, color, on.rect.height / 2), color.Equals(Main), Selectable.Transition.None);
            push.Words = Paper.Box("Words", on, Vector2.zero, Vector2.one, new(8, 0), new(-8, 0)).gameObject.AddComponent<Text>();
            (push.Words.font, push.Words.fontSize, push.Words.alignment, push.Words.raycastTarget, push.Words.text) = (Bold, size, TextAnchor.MiddleCenter, false, words);
            push.Allow(true);
            push.onClick.AddListener(() => press());
            return push;
        }

        /// A place to write in.
        public static InputField Field(RectTransform on, string hint, int limit)
        {
            var face = Round(on, Mist, on.rect.height / 2);
            var field = on.gameObject.AddComponent<InputField>();
            var (words, empty) = (Write(on, 20, 0, -20, on.rect.height, 20, Ink, true), Write(on, 20, 0, -20, on.rect.height, 20, Gray));
            (words.supportRichText, words.horizontalOverflow, empty.text) = (false, HorizontalWrapMode.Overflow, hint);
            (field.targetGraphic, field.textComponent, field.placeholder, field.characterLimit, field.transition) = (face, words, empty, limit, Selectable.Transition.None);
            return field;
        }

        /// A toy to press, with its name underneath.
        public class Toy : Button
        {
            public Image Picture;
            public Text Number, Name;

            public void Look(Pieces.Kind kind, string name, bool on = true)
            {
                if (Picture != null && Picture.sprite != Pieces.Get(kind)) Picture.sprite = Pieces.Get(kind);
                if (Name.text != name) Name.text = name;
                interactable = on;
                var color = new Color(1, 1, 1, on ? 1 : .45f);
                if (Picture != null) Picture.color = color;
                Name.color = color;
            }

            protected override void DoStateTransition(SelectionState state, bool instant) =>
                transform.localScale = Vector3.one * (state == SelectionState.Pressed ? .93f : 1);
        }

        /// The picture may be bigger than the part that feels touches.
        public static Toy Piece(RectTransform on, Action press, float size, int words)
        {
            var toy = on.gameObject.AddComponent<Toy>();
            toy.transition = Selectable.Transition.None;
            on.gameObject.AddComponent<Image>().color = Color.clear;
            if (size > 0)
            {
                toy.Picture = Pieces.Put(on, Pieces.Kind.House, (on.rect.width - size) / 2, on.rect.height - size, size);
                Shade(toy.Picture);
            }
            else toy.Number = Afloat(Paper.Box("Number", on, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), 46);
            toy.Name = Afloat(Paper.Box("Name", on, new(.5f, 0), new(.5f, 0), new(-70, -24), new(70, 0)), words);
            toy.onClick.AddListener(() => press());
            return toy;
        }

        public static void Shade(Graphic what)
        {
            var shade = what.gameObject.AddComponent<Shadow>();
            (shade.effectColor, shade.effectDistance) = (new Color32(8, 30, 38, 90), new Vector2(0, -2.5f));
        }

        /// White words that can be read on any part of the map.
        public static Text Afloat(RectTransform on, int size)
        {
            var t = on.gameObject.AddComponent<Text>();
            (t.font, t.fontSize, t.color, t.alignment, t.raycastTarget, t.horizontalOverflow, t.verticalOverflow) = (Bold, size, White, TextAnchor.MiddleCenter, false, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow);
            return Afloat(t);
        }

        public static Text Afloat(Text t)
        {
            var edge = t.gameObject.AddComponent<Outline>();
            (edge.effectColor, edge.effectDistance) = (new Color32(12, 42, 52, 70), new Vector2(.8f, .8f));
            var shade = t.gameObject.AddComponent<Shadow>();
            (shade.effectColor, shade.effectDistance) = (new Color32(12, 42, 52, 150), new Vector2(0, -1.5f));
            return t;
        }

        /// A number of troops, which always looks like this: a pawn and the number, in the color of whose they are.
        public class Squad
        {
            public RectTransform At;
            public Image Pawn;
            public Text Number;
            public Outline Edge;

            public void Tell(string number, Color32 color)
            {
                if (Number.text != number) Number.text = number;
                (Pawn.color, Edge.effectColor) = (color, color);
            }

            public float Wide => Number.rectTransform.offsetMin.x + Number.preferredWidth;
        }

        public static Squad Troops(Transform on, float x, float y, float high)
        {
            var at = Paper.At(on, x, y, high * 2.4f, high, "Troops here");
            Pieces.Put(at, Pieces.Kind.TroopEdge, -high * .12f, 0, high);
            var pawn = Pieces.Put(at, Pieces.Kind.Troop, -high * .12f, 0, high);
            var number = Write(at, high * .76f, 0, high * 1.6f, high, Mathf.RoundToInt(high * .78f), White, true);
            number.horizontalOverflow = HorizontalWrapMode.Overflow;
            var edge = number.gameObject.AddComponent<Outline>();
            edge.effectDistance = Vector2.one * Mathf.Max(1.2f, high * .04f);
            return new Squad { At = at, Pawn = pawn, Number = number, Edge = edge };
        }
    }
}
