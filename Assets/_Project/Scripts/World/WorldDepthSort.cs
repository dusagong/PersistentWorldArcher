using UnityEngine;

namespace PersistentWorld.World
{
    // Sort at the feet so actors can walk in front of and behind scenery.
    public sealed class WorldDepthSort : MonoBehaviour
    {
        private SpriteRenderer[] renderers;

        private void Awake() => renderers = GetComponentsInChildren<SpriteRenderer>();

        private void LateUpdate()
        {
            // Cave rooms reach Y=30: retain feet sorting above their fixed ground tilemaps.
            bool cave = gameObject.scene.name == "CaveFloor1" || gameObject.scene.name == "CaveFloor2" || gameObject.scene.name == "CaveFloor3" ||
                (PersistentWorld.Networking.NetworkGameWorld.Instance != null &&
                 PersistentWorld.Networking.GameAreas.IsDungeon(PersistentWorld.Networking.NetworkGameWorld.AreaAt(transform.position)));
            int order = (cave ? 10000 : 1000) - Mathf.RoundToInt(transform.position.y * 100f);
            foreach (SpriteRenderer renderer in renderers)
                renderer.sortingOrder = order;
        }
    }
}
