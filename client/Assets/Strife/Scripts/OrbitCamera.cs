using System.Collections.Generic;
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
        public float Distance = 150, Heading = 20;
        const float Near = 70, Far = 7000;
        public bool Locked; // ignore touches
        public AreaMap Area;
        public Game Game;
        float shown, pressed;
        bool dragging, tapping;
        Vector2 from;
        readonly HashSet<int> elsewhere = new(); // fingers on the joystick or a panel
        readonly List<Touch> fingers = new();

        void Start() => shown = Distance;

        void LateUpdate()
        {
            if (Target == null) return;
            Fingers();
            if (Locked) { }
            else if (fingers.Count >= 2)
            {
                Touch a = fingers[0], b = fingers[1];
                var now = Vector2.Distance(a.position, b.position);
                var before = Vector2.Distance(a.position - a.deltaPosition, b.position - b.deltaPosition);
                if (now > 1 && before > 1) Distance *= before / now;
                dragging = false;
            }
            else if (fingers.Count == 1)
            {
                var t = fingers[0];
                if (t.phase == TouchPhase.Began) dragging = true;
                else if (dragging) Heading += t.deltaPosition.x / Screen.width * 180;
            }
            if (!Locked) Tap();
            Distance = Mathf.Clamp(Distance, Near, Far);
            shown = Mathf.Lerp(shown, Distance, 1 - Mathf.Exp(-12 * Time.deltaTime));

            var rise = Mathf.InverseLerp(Mathf.Log(110), Mathf.Log(3000), Mathf.Log(shown));
            var pitch = Mathf.Lerp(Style.Craft ? 15 : 19, 66, Mathf.SmoothStep(0, 1, rise));
            var turn = Quaternion.Euler(pitch, Heading, 0);
            // Look a little ahead, which keeps the player low on the screen.
            var ahead = Quaternion.Euler(0, Heading, 0) * Vector3.forward * shown * Mathf.Lerp(.26f, 0, rise);
            transform.SetPositionAndRotation(Target.position + ahead + turn * Vector3.back * shown, turn);
            Horizon.Set(GetComponent<Camera>(), Target.position, shown);
        }

        /// Collects the fingers that came down on the map itself.
        void Fingers()
        {
            fingers.Clear();
            if (Input.touchCount == 0) elsewhere.Clear();
            for (var i = 0; i < Input.touchCount; i++)
            {
                var t = Input.GetTouch(i);
                if (t.phase == TouchPhase.Began)
                {
                    elsewhere.Remove(t.fingerId);
                    if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(t.fingerId)) elsewhere.Add(t.fingerId);
                }
                if (!elsewhere.Contains(t.fingerId)) fingers.Add(t);
            }
        }

        /// A short touch in one place chooses a landmark, or lets go of one.
        void Tap()
        {
            if (Input.touchCount > 1) tapping = false;
            if (Input.GetMouseButtonDown(0)) // touches count too
                (tapping, from, pressed) = (!OverPanel(), Input.mousePosition, Time.unscaledTime);
            if (!Input.GetMouseButtonUp(0) || !tapping) return;
            tapping = false;
            if (Time.unscaledTime - pressed < .4f && Vector2.Distance(from, Input.mousePosition) < Screen.width * .03f && Game.Area != null)
                Game.Select(Area.Pick(Input.mousePosition));
        }

        static bool OverPanel() => EventSystem.current != null &&
            (Input.touchCount > 0 ? EventSystem.current.IsPointerOverGameObject(Input.GetTouch(0).fingerId) : EventSystem.current.IsPointerOverGameObject());
    }
}
