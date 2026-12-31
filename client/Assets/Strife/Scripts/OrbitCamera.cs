using UnityEngine;
using UnityEngine.EventSystems;

namespace Strife
{
    /// Follows the player. Drag to turn, pinch to zoom; zooming out looks down.
    public class OrbitCamera : MonoBehaviour
    {
        public Transform Target;
        public float Distance = 620, Heading = 20;
        const float Near = 160, Far = 7000;
        float shown;
        bool dragging;

        void Start() => shown = Distance;

        void LateUpdate()
        {
            if (Target == null) return;
            if (Input.touchCount >= 2)
            {
                Touch a = Input.GetTouch(0), b = Input.GetTouch(1);
                var now = Vector2.Distance(a.position, b.position);
                var before = Vector2.Distance(a.position - a.deltaPosition, b.position - b.deltaPosition);
                if (now > 1 && before > 1) Distance *= before / now;
                dragging = false;
            }
            else if (Input.touchCount == 1)
            {
                var t = Input.GetTouch(0);
                if (t.phase == TouchPhase.Began)
                    dragging = EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject(t.fingerId);
                else if (dragging) Heading += t.deltaPosition.x / Screen.width * 180;
            }
            Distance = Mathf.Clamp(Distance, Near, Far);
            shown = Mathf.Lerp(shown, Distance, 1 - Mathf.Exp(-12 * Time.deltaTime));

            var zoom = Mathf.InverseLerp(Mathf.Log(Near), Mathf.Log(Far), Mathf.Log(shown));
            var turn = Quaternion.Euler(Mathf.Lerp(26, 68, zoom), Heading, 0);
            transform.SetPositionAndRotation(Target.position + turn * Vector3.back * shown, turn);
        }
    }
}
