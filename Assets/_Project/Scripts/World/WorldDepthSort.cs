using UnityEngine;

namespace PersistentWorld.World
{
    // Sort at the feet so actors can walk in front of and behind scenery.
    public sealed class WorldDepthSort : MonoBehaviour
    {
        private SpriteRenderer[] renderers;
        private bool sorted;

        private void Awake() => renderers = GetComponentsInChildren<SpriteRenderer>();

        // Most users are static scenery (1,500+ in the cooperative world): sort once, then only after a move.
        // Recomputing every frame allocated a scene-name string per object per frame and caused GC hitches.
        private void LateUpdate()
        {
            if (sorted && !transform.hasChanged) return;
            sorted = true;
            transform.hasChanged = false;
            int order = OrderAt(transform.position, 0, gameObject.scene.name);
            foreach (SpriteRenderer renderer in renderers)
                renderer.sortingOrder = order;
        }

        // Actors and their attacks must share the same depth origin, including remote snapshots.
        public static int OrderAt(Vector3 position, int offset = 0, string sceneName = null)
        {
            sceneName ??= UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            bool cave = sceneName == "CaveFloor1" || sceneName == "CaveFloor2" || sceneName == "CaveFloor3" ||
                (PersistentWorld.Networking.NetworkGameWorld.Instance != null &&
                 PersistentWorld.Networking.GameAreas.IsDungeon(PersistentWorld.Networking.NetworkGameWorld.AreaAt(position)));
            return (cave ? 10000 : 1000) + offset - Mathf.RoundToInt(position.y * 100f);
        }
    }
}
