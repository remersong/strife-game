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
            var stretch = 1 / Mathf.Cos(Sky.Here * Mathf.Deg2Rad);
            ring.position = Follow.position + Vector3.up * .8f;
            ring.localScale = new Vector3(Reach * stretch, 1, Reach * stretch);
        }
    }
}
