using Mapbox.LocationModule.Helpers;
using UnityEngine;

namespace Strife.World
{
    /// The player's puppet. This object glides along the ground, which the
    /// camera follows; the puppet turns, swings its limbs and bobs as it goes.
    public class Pawn : MonoBehaviour
    {
        const float Stride = 5; // meters for two steps

        public Transform Follow;
        public ShiftMapForDistance Recenter;
        public Material Material, RingMaterial;
        /// Keep up closely, for moving by hand rather than by GPS.
        public bool Quick;
        Transform puppet, ring;
        readonly Transform[] legs = new Transform[2], arms = new Transform[2];
        MeshFilter body, leftArm, rightArm;
        float walked, moving;
        bool placed;

        void Awake()
        {
            puppet = Part("Puppet", transform, Vector3.zero, null).transform;
            body = Part("Body", puppet, Vector3.zero, null);
            for (var i = 0; i < 2; i++) legs[i] = Part("Leg", puppet, new(i == 0 ? -.45f : .45f, 1.9f, 0), Models.PuppetLeg()).transform;
            leftArm = Part("Arm", puppet, new(-.8f, 3.55f, 0), null);
            rightArm = Part("Arm", puppet, new(.8f, 3.55f, 0), null);
            (arms[0], arms[1]) = (leftArm.transform, rightArm.transform);
            Paint(new Color32(214, 172, 124, 255));
            ring = Part("Ring", transform, Vector3.up * .3f, Models.Patch()).transform;
            ring.GetComponent<MeshRenderer>().sharedMaterial = RingMaterial;
            Recenter.OnRecentered += moved => transform.position -= moved.WorldOffset;
        }

        public void Paint(Color32 color)
        {
            body.sharedMesh = Models.PuppetBody(color);
            leftArm.sharedMesh = rightArm.sharedMesh = Models.PuppetArm(color);
        }

        MeshFilter Part(string name, Transform on, Vector3 at, Mesh mesh)
        {
            var part = new GameObject(name, typeof(MeshRenderer)).AddComponent<MeshFilter>();
            part.transform.SetParent(on, false);
            part.transform.localPosition = at;
            part.sharedMesh = mesh;
            part.GetComponent<MeshRenderer>().sharedMaterial = Material;
            return part;
        }

        void LateUpdate()
        {
            // GPS moves in jumps about once a second, so catch up smoothly.
            var before = transform.position;
            if (!placed || (Follow.position - before).magnitude > 400) before = transform.position = Follow.position;
            placed = true;
            transform.position = Vector3.Lerp(before, Follow.position, 1 - Mathf.Exp((Quick ? -9 : -2.5f) * Time.deltaTime));

            var step = Vector3.ProjectOnPlane(transform.position - before, Vector3.up);
            walked += Mathf.Min(step.magnitude, Time.deltaTime * Stride * 2.6f);
            var going = step.magnitude > Time.deltaTime * .3f;
            moving = Mathf.Lerp(moving, going ? 1 : 0, 1 - Mathf.Exp(-8 * Time.deltaTime));
            if (going) puppet.rotation = Quaternion.Slerp(puppet.rotation, Quaternion.LookRotation(step), 1 - Mathf.Exp(-10 * Time.deltaTime));

            var swing = Mathf.Sin(walked / Stride * 2 * Mathf.PI) * moving;
            for (var i = 0; i < 2; i++)
            {
                var side = i == 0 ? 1 : -1;
                legs[i].localRotation = Quaternion.Euler(swing * side * 38, 0, 0);
                arms[i].localRotation = Quaternion.Euler(-swing * side * 34, 0, -side * 12);
            }
            // Tips from foot to foot like a toy on a string, and breathes when still.
            puppet.localPosition = Vector3.up * (Mathf.Abs(swing) * .35f);
            body.transform.localRotation = Quaternion.Euler(moving * 7, 0, swing * 5);
            body.transform.localScale = new Vector3(1, 1 + .012f * Mathf.Sin(Time.time * 2.4f) * (1 - moving), 1);
            // Grows when seen from above, so you can find yourself.
            transform.localScale = Vector3.one * (1 + Horizon.Overview * Mathf.Clamp(Horizon.Distance / 220, 0, 16));
            ring.localScale = Vector3.one * 4;
        }
    }
}
