using System;
using UnityEngine;
using UnityEngine.UI;

namespace Strife
{
    /// Interface parts that look made in the same workshop as the world: paper
    /// cards edged in wood, and thick painted buttons. Sizes are in points.
    public static class Paper
    {
        public static readonly Color32 Ink = new(74, 52, 40, 255), Faint = new(138, 112, 90, 255), Sheet = new(253, 245, 226, 255),
            Wood = new(176, 124, 80, 255), Red = new(200, 88, 72, 255), Blue = new(70, 128, 182, 255), Green = new(104, 152, 92, 255), Gold = new(222, 164, 66, 255);

        public static Font Bold, Plain;
        static Sprite round, disc, shade;

        /// A white rounded square, stretched from its middle. Three pixels to a point.
        static Sprite Rounded(int size, float radius, float blur)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                float half = size / 2f - blur, qx = Mathf.Max(0, Mathf.Abs(x + .5f - size / 2f) - half + radius), qy = Mathf.Max(0, Mathf.Abs(y + .5f - size / 2f) - half + radius);
                var outside = Mathf.Sqrt(qx * qx + qy * qy) - radius;
                var a = blur > 1 ? Mathf.SmoothStep(1, 0, (outside + blur) / (2 * blur)) : Mathf.Clamp01(.5f - outside);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            t.SetPixels32(pixels);
            t.Apply(false, true);
            var edge = size / 2 - 1;
            return Sprite.Create(t, new Rect(0, 0, size, size), Vector2.one / 2, 300, 0, SpriteMeshType.FullRect, Vector4.one * edge);
        }

        public static RectTransform Box(string name, Transform parent, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false);
            (r.anchorMin, r.anchorMax, r.offsetMin, r.offsetMax) = (min, max, offsetMin, offsetMax);
            return r;
        }

        /// Placed from the top left of its parent, stretching to the right edge if the width is 0 or less.
        public static RectTransform At(Transform parent, float x, float y, float width, float height, string name = "Box") => width > 0
            ? Box(name, parent, new(0, 1), new(0, 1), new(x, -y - height), new(x + width, -y))
            : Box(name, parent, new(0, 1), new(1, 1), new(x, -y - height), new(width, -y));

        static Image Fill(RectTransform on, Sprite sprite, Color32 color, bool touch = false)
        {
            var i = on.gameObject.AddComponent<Image>();
            (i.sprite, i.color, i.type, i.raycastTarget) = (sprite, color, Image.Type.Sliced, touch);
            return i;
        }

        static RectTransform Inset(Transform parent, float left, float bottom, float right, float top) =>
            Box("Fill", parent, Vector2.zero, Vector2.one, new(left, bottom), new(-right, -top));

        /// Turns a box into a card. Touches do not pass through it.
        public static void Card(RectTransform on)
        {
            round ??= Rounded(98, 48, 0);
            shade ??= Rounded(140, 50, 20);
            Fill(Inset(on, -7, -12, -7, -3), shade, new(48, 30, 20, 105));
            Fill(Inset(on, 0, 0, 0, 0), round, Wood, true);
            Fill(Inset(on, 3, 4, 3, 3), round, Sheet);
        }

        public static Image Disc(Transform parent, float x, float y, float size, Color32 color)
        {
            disc ??= Rounded(98, 48.5f, 0);
            Fill(At(parent, x - 1.5f, y - 1.5f, size + 3, size + 3), disc, Wood).type = Image.Type.Simple;
            var i = Fill(At(parent, x, y, size, size), disc, color);
            i.type = Image.Type.Simple;
            return i;
        }

        public static Text Write(RectTransform on, int size, Color32 color, TextAnchor place = TextAnchor.UpperLeft, bool bold = false)
        {
            var t = on.gameObject.AddComponent<Text>();
            (t.font, t.fontSize, t.color, t.alignment, t.raycastTarget) = (bold ? Bold : Plain, size, color, place, false);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        /// A painted block with some thickness, which sinks when pressed.
        public class Push : Button
        {
            public Text Words;
            public Image Face, Side;
            Color32 paint;

            public void Paint(Color32 color)
            {
                paint = color;
                Refresh();
            }

            public void Allow(bool yes)
            {
                interactable = yes;
                Refresh();
            }

            void Refresh()
            {
                var c = interactable ? paint : new Color32(205, 188, 164, 255);
                Face.color = c;
                Side.color = Color32.Lerp(c, new(52, 30, 22, 255), .38f);
            }

            protected override void DoStateTransition(SelectionState state, bool instant)
            {
                if (Face == null) return;
                var down = state == SelectionState.Pressed ? 3 : 0;
                (Face.rectTransform.offsetMin, Face.rectTransform.offsetMax) = (new(0, 4 - down), new(0, -down));
            }
        }

        public static Push Button(RectTransform on, string words, Color32 color, Action press, int size = 18)
        {
            round ??= Rounded(98, 48, 0);
            var side = Fill(Inset(on, 0, 0, 0, 4), round, color, true);
            var face = Fill(Inset(on, 0, 4, 0, 0), round, color, true);
            var push = on.gameObject.AddComponent<Push>();
            (push.Side, push.Face, push.transition) = (side, face, Selectable.Transition.None);
            push.Words = Write(Inset(face.transform, 6, 0, 6, 0), size, new(255, 250, 238, 255), TextAnchor.MiddleCenter, true);
            push.Words.text = words;
            push.Paint(color);
            push.onClick.AddListener(() => press());
            return push;
        }

        public static InputField Field(RectTransform on, string hint, int limit)
        {
            round ??= Rounded(98, 48, 0);
            Fill(Inset(on, 0, 0, 0, 0), round, new(214, 190, 156, 255));
            var body = Fill(Inset(on, 2, 2, 2, 2), round, new(255, 252, 242, 255), true);
            var field = on.gameObject.AddComponent<InputField>();
            var words = Write(Inset(on, 16, 0, 16, 0), 19, Ink, TextAnchor.MiddleLeft);
            var empty = Write(Inset(on, 16, 0, 16, 0), 19, Faint, TextAnchor.MiddleLeft);
            words.supportRichText = false;
            words.horizontalOverflow = HorizontalWrapMode.Overflow;
            empty.text = hint;
            (field.targetGraphic, field.textComponent, field.placeholder, field.characterLimit, field.transition) = (body, words, empty, limit, Selectable.Transition.None);
            return field;
        }

        public static Slider Slide(RectTransform on, Color32 color)
        {
            round ??= Rounded(98, 48, 0);
            disc ??= Rounded(98, 48.5f, 0);
            var touch = on.gameObject.AddComponent<Image>();
            touch.color = Color.clear;
            Fill(Box("Track", on, new(0, .5f), new(1, .5f), new(0, -5), new(0, 5)), round, new(222, 200, 166, 255)).pixelsPerUnitMultiplier = 3;
            var filled = Box("Filled", on, new(0, .5f), new(1, .5f), new(0, -5), new(0, 5));
            var fill = Fill(Box("Fill", filled, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), round, color);
            fill.pixelsPerUnitMultiplier = 3;
            var area = Box("Handles", on, Vector2.zero, Vector2.one, new(15, 0), new(-15, 0));
            var handle = Box("Handle", area, new(0, .5f), new(0, .5f), Vector2.zero, Vector2.zero);
            handle.sizeDelta = new(30, 0);
            var knob = Box("Knob", handle, new(.5f, .5f), new(.5f, .5f), new(-15, -15), new(15, 15));
            Fill(knob, disc, Wood, true).type = Image.Type.Simple;
            Fill(Inset(knob, 3, 4, 3, 3), disc, Sheet).type = Image.Type.Simple;
            var s = on.gameObject.AddComponent<Slider>();
            (s.fillRect, s.handleRect, s.transition) = (fill.rectTransform, handle, Selectable.Transition.None);
            return s;
        }
    }
}
