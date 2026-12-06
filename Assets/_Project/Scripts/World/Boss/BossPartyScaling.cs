using UnityEngine;

namespace PersistentWorld.World
{
    // 보스방에 들어온 파티 인원에 따른 보스 체력 배율. 던전 3층 보스(심연의 감시자)와 같은 값이다.
    // 1인 1.0 / 2인 1.4 / 3인 1.8 / 4인 2.2: 인원이 늘수록 한 사람이 맡는 체력은 조금씩 줄어든다.
    public static class BossPartyScaling
    {
        private static readonly float[] HealthScales = { 1f, 1.4f, 1.8f, 2.2f };

        public static float Health(int partySize) => HealthScales[Mathf.Clamp(partySize, 1, HealthScales.Length) - 1];

        public static int Scale(int solo, int partySize) => Mathf.Max(1, Mathf.RoundToInt(solo * Health(partySize)));
    }
}
