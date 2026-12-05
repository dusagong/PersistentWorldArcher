using System.Collections.Generic;
using UnityEngine;

namespace PersistentWorld.Networking
{
    public sealed partial class NetworkGameWorld
    {
        private readonly Dictionary<GameArea, float> emptyAreas = new();
        private void WakeArea(GameArea area)
        {
            emptyAreas.Remove(area);
            if (maps[(int)area] != null && !maps[(int)area].gameObject.activeSelf)
            { maps[(int)area].gameObject.SetActive(true); Physics2D.SyncTransforms(); }
        }
        private void UpdateAreaActivity()
        {
            for (int i = 0; i < maps.Length; i++)
            {
                GameArea area = (GameArea)i;
                bool occupied = false;
                foreach (var member in Parties.Members.Values)
                    if (Actors.ContainsKey(member.Id) && member.Area == area) { occupied = true; break; }
                if (occupied) { WakeArea(area); continue; }
                if (!maps[i].gameObject.activeSelf) continue;
                // Retreat to 2F preserves this encounter. Disabling its map would stop
                // the boss coroutine, while re-entry deliberately does not StartRun again.
                if (area == GameArea.CaveFloor3 && CaveBossRoom != null && CaveBossRoom.Active) continue;
                // Give AI its existing empty-area reset before suspending behaviours/physics.
                if (!emptyAreas.TryGetValue(area, out float since)) emptyAreas[area] = Time.unscaledTime;
                else if (Time.unscaledTime - since > .25f) maps[i].gameObject.SetActive(false);
            }
        }
    }
}
