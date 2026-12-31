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

        public void OnPointerDown(PointerEventData e)
        {
            if (finger != int.MinValue) return;
            finger = e.pointerId;
            OnDrag(e);
        }

        public void OnDrag(PointerEventData e)
        {
            if (e.pointerId != finger) return;
            var r = (RectTransform)transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(r, e.position, e.pressEventCamera, out var at);
            Set((at - r.rect.center) / (r.rect.width * .36f));
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.pointerId == finger) Release();
        }

        void OnDisable() => Release();

        void Release()
        {
            finger = int.MinValue;
            Set(Vector2.zero);
        }

        void Set(Vector2 push)
        {
            Push = Vector2.ClampMagnitude(push, 1);
            Knob.anchoredPosition = Push * ((RectTransform)transform).rect.width * .3f;
        }
    }
}
