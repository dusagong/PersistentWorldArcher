using UnityEngine;
namespace PersistentWorld.Networking
{
    public sealed class ServerWorldEntity : MonoBehaviour
    {
        public GameArea area;
        public MonoBehaviour[] serverBehaviours;
        private void OnEnable()
        {
            foreach (SpriteRenderer renderer in GetComponentsInChildren<SpriteRenderer>(true)) NetworkVisualRegistry.Track(renderer);
            foreach (LineRenderer renderer in GetComponentsInChildren<LineRenderer>(true)) NetworkVisualRegistry.Track(renderer);
        }
        public void SetSimulation(bool active)
        {
            foreach (MonoBehaviour behaviour in serverBehaviours) if (behaviour != null) behaviour.enabled = active;
        }
    }
}
