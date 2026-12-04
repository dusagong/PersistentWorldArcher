using System;
using System.Collections.Generic;
using System.Linq;

namespace PersistentWorld.Networking
{
    // 순서를 바꾸지 않는다 (구역 번호가 좌표·통신에 쓰인다). 새 구역은 끝에 붙인다.
    public enum GameArea { Town, Field, BossArena, Field2, Tutorial, WolfArena, CaveFloor1, CaveFloor2, CaveFloor3 }
    public static class GameAreas
    {
        // 보스방: 골렘방(BossArena)과 늑대방(WolfArena). 방마다 한 파티만 들어간다.
        public static readonly GameArea[] BossRooms = { GameArea.BossArena, GameArea.WolfArena };
        public static bool IsBoss(this GameArea area) => area == GameArea.BossArena || area == GameArea.WolfArena;
        public static bool IsBoss(int area) => ((GameArea)area).IsBoss();
        public static bool IsDungeon(this GameArea area) => area == GameArea.CaveFloor1 || area == GameArea.CaveFloor2 || area == GameArea.CaveFloor3;
        public static bool IsPartyRoom(this GameArea area) => area.IsBoss() || area.IsDungeon();
    }
    public sealed class PartyMember
    {
        public ulong Id;
        public string Name;
        public int Party;
        public GameArea Area;
        public bool Alive = true;
    }
    public sealed class PartyInvitation
    {
        public ulong From, To;
        public int Party;
        public double Expires;
    }
    // Server-owned state. No client can assign party membership or room ownership.
    public sealed class PartyState
    {
        public const int Capacity = 4;
        public readonly Dictionary<ulong, PartyMember> Members = new Dictionary<ulong, PartyMember>();
        public readonly Dictionary<ulong, PartyInvitation> Invitations = new Dictionary<ulong, PartyInvitation>();
        private readonly Dictionary<int, ulong> leaders = new Dictionary<int, ulong>();
        private int nextParty;
        private readonly Dictionary<GameArea, int> rooms = new Dictionary<GameArea, int>();
        // 골렘방을 쓰는 파티 (예전 이름 그대로 둔다)
        public int BossParty => RoomParty(GameArea.BossArena);
        public int RoomParty(GameArea room) => rooms.TryGetValue(room.IsDungeon() ? GameArea.CaveFloor1 : room, out int party) ? party : 0;
        public ulong Leader(int party) => leaders.TryGetValue(party, out ulong id) ? id : ulong.MaxValue;
        public PartyMember[] Group(int party) => Members.Values.Where(p => party != 0 && p.Party == party).OrderBy(p => p.Id).ToArray();
        public void Add(ulong id, string name) => Members[id] = new PartyMember { Id = id, Name = name, Area = GameArea.Town };
        public bool Create(ulong id, out string reason)
        {
            reason = "보스 룸에서는 파티를 편성할 수 없습니다.";
            if (!Members.TryGetValue(id, out PartyMember player) || player.Area.IsPartyRoom()) return false;
            if (player.Party != 0) { reason = "이미 파티에 속해 있습니다."; return false; }
            player.Party = ++nextParty; leaders[player.Party] = id; reason = "1인 파티를 만들었습니다."; return true;
        }
        public bool Invite(ulong from, ulong to, double now, out string reason)
        {
            Expire(now); reason = "초대할 수 없는 대상입니다.";
            if (from == to || !Members.TryGetValue(from, out PartyMember source) || !Members.TryGetValue(to, out PartyMember target)) return false;
            if (source.Area.IsPartyRoom() || target.Area.IsPartyRoom()) { reason = "보스 룸에서는 파티 초대가 불가능합니다."; return false; }
            if (source.Area != target.Area) { reason = "같은 맵의 캐릭터를 선택해주세요."; return false; }
            if (target.Party != 0) { reason = "상대는 이미 파티에 속해 있습니다."; return false; }
            if (source.Party == 0) Create(from, out _);
            if (Group(source.Party).Length >= Capacity) { reason = "파티 정원은 4명입니다."; return false; }
            if (Invitations.ContainsKey(to)) { reason = "상대가 다른 초대에 응답 중입니다."; return false; }
            Invitations[to] = new PartyInvitation { From = from, To = to, Party = source.Party, Expires = now + 30 };
            reason = "파티 초대를 보냈습니다."; return true;
        }
        public bool Respond(ulong to, bool accept, double now, out string reason)
        {
            Expire(now); reason = "만료되거나 취소된 초대입니다.";
            if (!Invitations.TryGetValue(to, out PartyInvitation invitation)) return false;
            Invitations.Remove(to);
            if (!accept) { reason = "파티 초대를 거절했습니다."; return true; }
            if (!Members.TryGetValue(to, out PartyMember target) || !Members.TryGetValue(invitation.From, out PartyMember source) ||
                source.Party != invitation.Party || source.Party == 0 || target.Party != 0 ||
                source.Area.IsPartyRoom() || target.Area.IsPartyRoom() || source.Area != target.Area)
                return false;
            if (Group(invitation.Party).Length >= Capacity) { reason = "이미 파티 정원이 찼습니다."; return false; }
            target.Party = invitation.Party; reason = "파티에 참가했습니다."; return true;
        }
        public bool Leave(ulong id, out string reason)
        {
            reason = "소속된 파티가 없습니다.";
            if (!Members.TryGetValue(id, out PartyMember member) || member.Party == 0) return false;
            int party = member.Party; member.Party = 0;
            if (member.Area.IsPartyRoom()) member.Area = GameArea.Town;
            CancelInvites(id);
            PartyMember[] remaining = Group(party);
            if (remaining.Length == 0) leaders.Remove(party);
            else if (Leader(party) == id) leaders[party] = remaining[0].Id;
            ReleaseEmptyRoom(); reason = "파티에서 탈퇴했습니다."; return true;
        }
        public bool EnterBoss(ulong id, out ulong[] entering, out string reason) => EnterBoss(id, GameArea.BossArena, out entering, out reason);
        public bool EnterBoss(ulong id, GameArea room, out ulong[] entering, out string reason)
            => EnterRoom(id, room, false, out entering, out reason);
        public bool EnterDungeon(ulong id, out ulong[] entering, out string reason)
            => EnterRoom(id, GameArea.CaveFloor1, true, out entering, out reason);
        public bool CanChangeDungeonFloor(ulong id, GameArea source, out ulong[] moving, out string reason)
        {
            moving = Array.Empty<ulong>(); reason = "동굴 안에서만 층을 이동할 수 있습니다.";
            if (!source.IsDungeon() || !Members.TryGetValue(id, out PartyMember requester) || requester.Area != source) return false;
            int party = RoomParty(GameArea.CaveFloor1);
            if (party == 0 || requester.Party != party) return false;
            if (Leader(party) != id) { reason = "파티장만 층 이동을 요청할 수 있습니다."; return false; }
            PartyMember[] group = Group(party);
            if (group.Any(m => m.Area != source || !m.Alive)) { reason = "남은 파티원 전원이 같은 층에 살아 있어야 합니다."; return false; }
            moving = group.Select(m => m.Id).ToArray(); reason = "파티가 층을 이동했습니다."; return true;
        }
        private bool EnterRoom(ulong id, GameArea room, bool dungeon, out ulong[] entering, out string reason)
        {
            entering = Array.Empty<ulong>(); reason = dungeon ? "필드의 동굴 입구에서 입장해주세요." : "필드의 보스 입구에서 입장해주세요.";
            if (!Members.TryGetValue(id, out PartyMember requester) ||
                (requester.Area != GameArea.Field && requester.Area != GameArea.Field2) || !requester.Alive) return false;
            if (dungeon ? !room.IsDungeon() : !room.IsBoss()) return false;
            if (RoomParty(room) != 0) { reason = dungeon ? "다른 파티가 동굴을 사용 중입니다." : "다른 파티가 보스 룸을 사용 중입니다."; return false; }
            if (requester.Party == 0) { reason = "파티에 가입하거나 1인 파티를 먼저 만들어주세요."; return false; }
            if (Leader(requester.Party) != id) { reason = dungeon ? "파티장만 동굴 입장을 요청할 수 있습니다." : "파티장만 보스 입장을 요청할 수 있습니다."; return false; }
            PartyMember[] group = Group(requester.Party);
            if (group.Length < 1 || group.Length > Capacity) { reason = "입장 인원은 1~4명입니다."; return false; }
            if (group.Any(p => p.Area != requester.Area || !p.Alive)) { reason = "파티원 전원이 같은 필드에 살아 있어야 합니다."; return false; }
            rooms[room] = requester.Party;
            entering = group.Select(p => p.Id).ToArray();
            foreach (PartyMember player in group) { player.Area = room; CancelInvites(player.Id); }
            reason = dungeon ? "파티가 동굴에 입장했습니다." : "파티가 보스 룸에 입장했습니다."; return true;
        }
        public void Move(ulong id, GameArea area)
        {
            if (Members.TryGetValue(id, out PartyMember player)) player.Area = area;
            CancelInvites(id); ReleaseEmptyRoom();
        }
        public void Remove(ulong id)
        {
            Leave(id, out _); CancelInvites(id); Members.Remove(id); ReleaseEmptyRoom();
        }
        public void Expire(double now)
        {
            foreach (ulong id in Invitations.Where(p => p.Value.Expires <= now).Select(p => p.Key).ToArray()) Invitations.Remove(id);
        }
        private void CancelInvites(ulong id)
        {
            foreach (ulong key in Invitations.Where(p => p.Key == id || p.Value.From == id).Select(p => p.Key).ToArray()) Invitations.Remove(key);
        }
        private void ReleaseEmptyRoom()
        {
            foreach (GameArea room in GameAreas.BossRooms)
            {
                int party = RoomParty(room);
                if (party != 0 && !Members.Values.Any(p => p.Party == party && p.Area == room)) rooms[room] = 0;
            }
            int caveParty = RoomParty(GameArea.CaveFloor1);
            if (caveParty != 0 && !Members.Values.Any(p => p.Party == caveParty && p.Area.IsDungeon())) rooms[GameArea.CaveFloor1] = 0;
        }
    }
}
