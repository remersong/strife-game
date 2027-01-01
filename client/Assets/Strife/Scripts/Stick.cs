using UnityEngine;
using UnityEngine.EventSystems;

namespace Strife
{
    /// A joystick, for trying the game without walking.
    public class Stick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public RectTransform Knob;
        public Vector2 Push { get; private set; } // up to 1 long
        int finger = int.MinValue;
        RectTransform ring; // if it appears wherever the thumb lands
        CanvasGroup seen;
        System.Action<Vector2> tapped;
        Vector2 from;
        float since;
        bool used;

        /// Appears under the thumb anywhere on a part of the screen. A short
        /// touch there still counts as a tap on the map.
        public static Stick Anywhere(RectTransform on, System.Action<Vector2> tapped)
        {
            var touch = on.gameObject.AddComponent<UnityEngine.UI.Image>();
            touch.color = Color.clear;
            var ring = Paper.Box("Joystick", on, Vector2.zero, Vector2.zero, Vector2.zero, new(112, 112));
            Flat.Round(ring, new(255, 255, 255, 84), 56, false, false);
            var knob = Paper.Box("Knob", ring, new(.5f, .5f), new(.5f, .5f), new(-24, -24), new(24, 24));
            Flat.Round(knob, Flat.White, 24, true, false);
            var stick = on.gameObject.AddComponent<Stick>();
            (stick.Knob, stick.ring, stick.tapped, stick.seen) = (knob, ring, tapped, ring.gameObject.AddComponent<CanvasGroup>());
            stick.Rest();
            return stick;
        }

        /// Waits, faintly, where a thumb would look for it, until it was used once.
        void Rest() => (ring.anchoredPosition, seen.alpha) = (new Vector2(84, 84), used ? 0 : .6f);

        /// Puts one at the bottom left.
        public static Stick Make(RectTransform on)
        {
            var r = Paper.Box("Joystick", on, Vector2.zero, Vector2.zero, new(18, 44), new(134, 160));
            Paper.Disc(r, 0, 0, 116, new(253, 245, 226, 150)).raycastTarget = true;
            var knob = Paper.Box("Knob", r, new(.5f, .5f), new(.5f, .5f), new(-26, -26), new(26, 26));
            Paper.Disc(knob, 0, 0, 52, Paper.Gold);
            var stick = r.gameObject.AddComponent<Stick>();
            stick.Knob = knob;
            return stick;
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (finger != int.MinValue) return;
            finger = e.pointerId;
            if (ring != null)
            {
                (from, since) = (e.position, Time.unscaledTime);
                RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, e.position, e.pressEventCamera, out var at);
                ring.anchoredPosition = at - ((RectTransform)transform).rect.min;
                (seen.alpha, used) = (.8f, true);
            }
            OnDrag(e);
        }

        public void OnDrag(PointerEventData e)
        {
            if (e.pointerId != finger) return;
            var r = ring != null ? ring : (RectTransform)transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(r, e.position, e.pressEventCamera, out var at);
            Set((at - r.rect.center) / (r.rect.width * .36f));
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.pointerId != finger) return;
            Release();
            if (ring != null && Time.unscaledTime - since < .3f && Vector2.Distance(from, e.position) < Screen.width * .025f) tapped(e.position);
        }

        void OnDisable() => Release();

        public void Release()
        {
            finger = int.MinValue;
            Set(Vector2.zero);
            if (ring != null) Rest();
        }

        void Set(Vector2 push)
        {
            Push = Vector2.ClampMagnitude(push, 1);
            Knob.anchoredPosition = Push * (ring != null ? ring : (RectTransform)transform).rect.width * .3f;
        }
    }
}
