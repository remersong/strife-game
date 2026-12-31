using Strife.World;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Strife
{
    /// Stays low behind the player, with the horizon in view. Drag to turn,
    /// pinch to rise until the whole board is laid out below.
    public class OrbitCamera : MonoBehaviour
    {
        public Transform Target;
        public float Distance = 210, Heading = 20;
        const float Near = 110, Far = 7000;
        public bool Locked; // ignore touches
        float shown;
        bool dragging;

        void Start() => shown = Distance;

        void LateUpdate()
        {
            if (Target == null) return;
            if (Locked) { }
            else if (Input.touchCount >= 2)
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

            var rise = Mathf.InverseLerp(Mathf.Log(Near), Mathf.Log(3000), Mathf.Log(shown));
            var pitch = Mathf.Lerp(Style.Craft ? 15 : 19, 66, Mathf.SmoothStep(0, 1, rise));
            var turn = Quaternion.Euler(pitch, Heading, 0);
            // Look a little ahead, which keeps the player low on the screen.
            var ahead = Quaternion.Euler(0, Heading, 0) * Vector3.forward * shown * Mathf.Lerp(.26f, 0, rise);
            transform.SetPositionAndRotation(Target.position + ahead + turn * Vector3.back * shown, turn);
            Horizon.Set(GetComponent<Camera>(), Target.position, shown);
        }
    }
}
