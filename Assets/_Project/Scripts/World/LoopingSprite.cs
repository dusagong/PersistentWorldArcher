using UnityEngine;

namespace PersistentWorld.World
{
    // 분수처럼 씬에 놓인 장식의 프레임 그림을 계속 돌린다.
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class LoopingSprite : MonoBehaviour
    {
        [SerializeField] private Sprite[] frames;
        [SerializeField] private float secondsPerFrame = .16f;

        private SpriteRenderer visual;

        private void Awake()
        {
            visual = GetComponent<SpriteRenderer>();
            if (GetComponent<NpcDialogue>() != null)
            {
                Sprite[] replacement = PersistentWorld.Player.SteamCharacterArt.Frames("GuideIdle");
                if (replacement != null)
                {
                    frames = replacement;
                    visual.sprite = frames[0]; visual.color = Color.white; visual.flipX = false;
                    secondsPerFrame = .11f;
                }
            }
        }

        // 온라인 서버에서 클라이언트에 보내지 않는 배경 장식이면 끈다. 클라이언트는 같은 장식을 자기 화면에서 직접 움직인다.
        // (보내는 그림에는 NetworkVisualIdentity가 붙는다. 서버 시작 때 Awake에서 붙으므로 Start에서 본다.)
        private void Start()
        {
            if (PersistentWorld.Networking.NetworkVisualRegistry.Active && GetComponent<PersistentWorld.Networking.NetworkVisualIdentity>() == null) enabled = false;
        }

        private void Update()
        {
            if (frames == null || frames.Length == 0) return;
            visual.sprite = frames[Mathf.FloorToInt(Time.time / Mathf.Max(.01f, secondsPerFrame)) % frames.Length];
        }
    }
}
