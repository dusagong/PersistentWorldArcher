using UnityEngine;
namespace PersistentWorld.UI
{
    [CreateAssetMenu(menuName = "Persistent World/Quest Portrait Settings")]
    public sealed class QuestPortraitSettings : ScriptableObject
    {
        [Tooltip("Save this asset as Resources/Quests/PortraitSettings to replace the temporary pixel portrait.")]
        public Sprite npcPortrait;
        [Min(1)] public float charactersPerSecond = 38;
    }
}
