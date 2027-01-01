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
        public bool Roams; // high up, dragging moves over the map instead of turning
        public Stick Thumb; // a joystick under the map's own touches
        public System.Func<Touch[]> Touches; // for tests
        /// High enough that dragging moves the view.
        public bool Aloft => Roams && Distance > 1400;
        public bool Locked; // ignore touches
        public System.Action<Vector2> Tapped; // used instead of choosing landmarks
        public AreaMap Area;
        public Game Game;
        float shown, pressed;
        bool dragging, tapping;
        Vector2 from;
        Vector3 pan; // how far the view was dragged from the player
        enum On { Map, Stick, Panel }
        readonly Dictionary<int, (On on, float since)> down = new();
        readonly List<RaycastResult> under = new();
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
                else if (dragging && Aloft)
                {
                    var meters = 2 * shown * Mathf.Tan(GetComponent<Camera>().fieldOfView * Mathf.Deg2Rad / 2) / GetComponent<Camera>().pixelHeight;
                    pan -= Quaternion.Euler(0, Heading, 0) * new Vector3(t.deltaPosition.x, 0, t.deltaPosition.y) * meters;
                    pan = Vector3.ClampMagnitude(pan, 3500);
                }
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
            // Always around the player. A view dragged away comes back on the way down.
            if (Distance < 900) pan = Vector3.Lerp(pan, Vector3.zero, 1 - Mathf.Exp(-9 * Time.deltaTime));
            var at = Target.position + pan * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(700, 1400, shown));
            transform.SetPositionAndRotation(at + ahead + turn * Vector3.back * shown, turn);
            Horizon.Set(GetComponent<Camera>(), Target.position, shown);
        }

        /// Looks straight at the player again.
        public void Center() => pan = Vector3.zero;

        /// Collects the fingers that are moving the view: those that came down on
        /// the map itself, or two that came down together, even on the joystick.
        void Fingers()
        {
            fingers.Clear();
            var touches = Touches != null ? Touches() : Input.touches;
            if (touches.Length == 0) down.Clear();
            foreach (var t in touches)
            {
                if (t.phase == TouchPhase.Began || !down.ContainsKey(t.fingerId)) down[t.fingerId] = (Under(t.position), Time.unscaledTime);
                if (down[t.fingerId].on == On.Map) fingers.Add(t);
            }
            if (touches.Length != 2 || fingers.Count == 2) return;
            var (a, b) = (down[touches[0].fingerId], down[touches[1].fingerId]);
            if (a.on == On.Panel || b.on == On.Panel || Mathf.Abs(a.since - b.since) > .35f) return;
            fingers.Clear();
            fingers.AddRange(touches);
            Thumb.Release();
        }

        On Under(Vector2 at)
        {
            if (EventSystem.current == null) return On.Map;
            under.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = at }, under);
            return under.Count == 0 ? On.Map : Thumb != null && under[0].gameObject == Thumb.gameObject ? On.Stick : On.Panel;
        }

        /// A short touch in one place chooses a landmark, or lets go of one.
        void Tap()
        {
            if (Input.touchCount > 1) tapping = false;
            if (Input.GetMouseButtonDown(0)) // touches count too
                (tapping, from, pressed) = (!OverPanel(), Input.mousePosition, Time.unscaledTime);
            if (!Input.GetMouseButtonUp(0) || !tapping) return;
            tapping = false;
            if (Time.unscaledTime - pressed > .4f || Vector2.Distance(from, Input.mousePosition) > Screen.width * .03f) return;
            if (Tapped != null) Tapped(Input.mousePosition);
            else if (Game.Area != null) Game.Select(Area.Pick(Input.mousePosition));
        }

        static bool OverPanel() => EventSystem.current != null &&
            (Input.touchCount > 0 ? EventSystem.current.IsPointerOverGameObject(Input.GetTouch(0).fingerId) : EventSystem.current.IsPointerOverGameObject());
    }
}
