using UnityEngine;
namespace PersistentWorld.UI
{
    [CreateAssetMenu(menuName = "Persistent World/Quest Portrait Settings")]
    public sealed class QuestPortraitSettings : ScriptableObject
    {
        [Tooltip("Save this asset as Resources/Quests/PortraitSettings to replace the temporary pixel portrait.")]
        public Sprite npcPortrait;
        [Tooltip("Optional replacement illustrations. Empty slots use the selected class's pixel sprite.")]
        public Sprite archerPortrait, warriorPortrait, healerPortrait;
        [Min(1)] public float charactersPerSecond = 38;
    }
}
