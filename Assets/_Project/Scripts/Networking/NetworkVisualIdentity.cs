using UnityEngine;

namespace PersistentWorld.Networking
{
    [DisallowMultipleComponent]
    public sealed class NetworkVisualIdentity : MonoBehaviour
    {
        private void OnEnable()
        {
            if (TryGetComponent(out SpriteRenderer sprite)) NetworkVisualRegistry.Track(sprite);
            if (TryGetComponent(out LineRenderer line)) NetworkVisualRegistry.Track(line);
        }
        private void OnDisable() => NetworkVisualRegistry.Remove(gameObject);
        private void OnDestroy() => NetworkVisualRegistry.Remove(gameObject);
    }
}
