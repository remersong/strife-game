using UnityEngine;

namespace Strife.World
{
    /// The player's game piece. Glides after the position the map reports.
    public class Pawn : MonoBehaviour
    {
        public Transform Follow;
        public Material Material;

        void Start()
        {
            gameObject.AddComponent<MeshFilter>().sharedMesh = PlantMeshes.Pawn(new Color32(255, 250, 240, 255));
            gameObject.AddComponent<MeshRenderer>().sharedMaterial = Material;
            transform.localScale = Vector3.one * 1.9f;
        }

        void LateUpdate() => transform.position = Follow.position;
    }
}
