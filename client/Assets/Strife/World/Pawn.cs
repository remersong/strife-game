using UnityEngine;

namespace Strife.World
{
    /// The player's game piece, and the ring showing how far they can act.
    public class Pawn : MonoBehaviour
    {
        const float Reach = 60; // matches ReachMeters in the server's rules

        public Transform Follow;
        public Material Material, RingMaterial;
        Transform ring;
        Vector3 last;
        float walked, moving;

        void Start()
        {
            Show(gameObject, Models.Pawn(new Color32(255, 250, 240, 255)), Material);
            transform.localScale = Vector3.one * 1.25f;
            ring = new GameObject("Reach").transform;
            Show(ring.gameObject, Models.Patch(), RingMaterial);
        }

        static void Show(GameObject on, Mesh mesh, Material material)
        {
            on.AddComponent<MeshFilter>().sharedMesh = mesh;
            on.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        void LateUpdate()
        {
            transform.position = Follow.position;
            if (Style.Board)
            {
                // Hops along like a piece being moved.
                var step = (Follow.position - last).magnitude;
                last = Follow.position;
                if (step > 20) step = 0; // the map recentered
                walked += step;
                moving = Mathf.Lerp(moving, step > .002f ? 1 : 0, 1 - Mathf.Exp(-8 * Time.deltaTime));
                transform.position += Vector3.up * (Mathf.Abs(Mathf.Sin(walked / 7 * Mathf.PI)) * 2.4f * moving);
            }
            var stretch = 1 / Mathf.Cos(Sky.Here * Mathf.Deg2Rad);
            ring.position = Follow.position + Vector3.up * .8f;
            ring.localScale = new Vector3(Reach * stretch, 1, Reach * stretch);
        }
    }
}
