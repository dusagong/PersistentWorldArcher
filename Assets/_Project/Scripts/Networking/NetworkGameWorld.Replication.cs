using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace PersistentWorld.Networking
{
    [Serializable] public sealed class PersonalGameFrame
    {
        public string inventory, message, inviterName, prompt;
        public double messageUntil, inviteExpires;
        public ulong inviter = ulong.MaxValue;
        public string[] potionSlots;
        public long[] potionReadyTicks;
        public int tutorial, smithRequest;
        public QuestFrame quest;
        public PracticeFrame[] practice;
        public BossResultFrame bossResult;
        public long utcTicks;
        public double time;
    }
    public sealed partial class NetworkGameWorld
    {
        private readonly Dictionary<GameArea, WorldFrameEncoder> encoders = new();
        private readonly WorldFrameDecoder decoder = new();
        private readonly Dictionary<ulong, GameArea> recipientAreas = new();
        private readonly Dictionary<ulong, string> personalState = new();
        private readonly Dictionary<ulong, double> personalSent = new();
        private readonly HashSet<GameArea> fullFrames = new();
        private readonly Dictionary<ulong, double> resyncRequests = new();
        private PersonalGameFrame personal;
        private float nextResync;
        private void SendPacket(string name, ulong recipient, byte[] data)
        {
            if (data.Length > 100000) throw new InvalidOperationException("Game snapshot exceeded packet budget.");
            using var writer = new FastBufferWriter(data.Length + 4, Allocator.Temp);
            writer.WriteValueSafe(data.Length); writer.WriteBytesSafe(data);
            manager.CustomMessagingManager.SendNamedMessage(name, recipient, writer, NetworkDelivery.ReliableFragmentedSequenced);
            ProfileWire(data.Length, name == "GamePrivate");
        }
        private bool NeedsFull(GameArea area)
        {
            if (fullFrames.Contains(area)) return true;
            foreach (ulong id in Actors.Keys)
                if (Parties.Members[id].Area == area && (!recipientAreas.TryGetValue(id, out var previous) || previous != area)) return true;
            return false;
        }
        private void SendPersonal(ulong id, GameArea area)
        {
            Character character = characters[id];
            var state = new PersonalGameFrame
            {
                inventory = character.Encode(Actors[id].Loadout.Class), potionSlots = character.PotionSlots, potionReadyTicks = character.PotionReadyTicks,
                message = messages.TryGetValue(id, out var text) ? text : "", messageUntil = messageTimes.TryGetValue(id, out float until) ? until : 0,
                tutorial = tutorialProgress.TryGetValue(id, out int progress) ? progress : 0,
                practice = PracticeTargets(id), quest = CaptureQuest(id),
                prompt = NearbyPrompt(Actors[id]),
                bossResult = bossResult != null && area == bossResultArea && bossResult.rows.Any(r => r.id == id) ? bossResult : null,
                smithRequest = smithRequests.TryGetValue(id, out int request) ? request : 0
            };
            if (Parties.Invitations.TryGetValue(id, out PartyInvitation invitation))
            {
                state.inviter = invitation.From; state.inviterName = Parties.Members[invitation.From].Name;
                state.inviteExpires = invitation.Expires;
            }
            string signature = JsonUtility.ToJson(state);
            if (personalState.TryGetValue(id, out string old) && old == signature && personalSent.TryGetValue(id, out double at) && Time.unscaledTimeAsDouble - at < 5) return;
            state.utcTicks = DateTime.UtcNow.Ticks; state.time = Time.unscaledTimeAsDouble;
            SendPacket("GamePrivate", id, Compress(JsonUtility.ToJson(state)));
            personalState[id] = signature; personalSent[id] = Time.unscaledTimeAsDouble;
        }
        private void ApplyPersonal(GameFrame frame)
        {
            if (personal == null) return;
            frame.inventory = personal.inventory; frame.potionSlots = personal.potionSlots;
            frame.potionCooldowns = new float[2];
            double nowTicks = personal.utcTicks + (frame.time - personal.time) * TimeSpan.TicksPerSecond;
            for (int i = 0; i < 2 && i < (personal.potionReadyTicks?.Length ?? 0); i++)
                frame.potionCooldowns[i] = (float)Math.Max(0, (personal.potionReadyTicks[i] - nowTicks) / TimeSpan.TicksPerSecond);
            frame.message = frame.time < personal.messageUntil ? personal.message : "";
            frame.inviter = personal.inviter; frame.inviterName = personal.inviterName;
            frame.inviteRemaining = (float)Math.Max(0, personal.inviteExpires - frame.time);
            frame.quest = personal.quest; frame.tutorial = personal.tutorial; frame.practice = personal.practice;
            frame.prompt = personal.prompt;
            frame.smithRequest = personal.smithRequest; frame.bossResult = personal.bossResult;
        }
        private void ReceivePersonal(ulong sender, FastBufferReader reader)
        {
            if (sender != NetworkManager.ServerClientId || manager.IsServer) return;
            reader.ReadValueSafe(out int size);
            if (size <= 0 || size > 100000 || reader.Length - reader.Position < size) return;
            var data = new byte[size]; reader.ReadBytesSafe(ref data, size);
            try { personal = JsonUtility.FromJson<PersonalGameFrame>(Decompress(data)); }
            catch (Exception error) { Debug.LogWarning("Invalid private state: " + error.Message); }
        }
        private void RequestResync(ulong sender, FastBufferReader reader)
        {
            if (!Actors.ContainsKey(sender)) return;
            if (resyncRequests.TryGetValue(sender, out double at) && Time.unscaledTimeAsDouble - at < .5) return;
            resyncRequests[sender] = Time.unscaledTimeAsDouble;
            personalState.Remove(sender);
            fullFrames.Add(Parties.Members[sender].Area);
        }
        private void Resync()
        {
            if (Time.unscaledTime < nextResync || !manager.IsListening) return;
            nextResync = Time.unscaledTime + .5f;
            using var writer = new FastBufferWriter(1, Allocator.Temp);
            writer.WriteValueSafe((byte)1);
            manager.CustomMessagingManager.SendNamedMessage("GameResync", NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
        }
    }
}
