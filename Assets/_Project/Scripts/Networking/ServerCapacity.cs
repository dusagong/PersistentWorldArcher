using System;

namespace PersistentWorld.Networking
{
    // Admission limits are configuration, not a claim of measured hardware capacity.
    public sealed class ServerCapacity
    {
        public const int Maximum = 100;
        public readonly int Total, Town, Field;
        public ServerCapacity(int total = Maximum, int town = Maximum, int field = Maximum)
        { Total = total; Town = town; Field = field; }
        public static int Read(string name)
        {
            string raw = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(raw)) return Maximum;
            if (!int.TryParse(raw, out int value) || value < 1 || value > Maximum)
                throw new ArgumentException("Invalid server setting: " + name + " (1..100)");
            return value;
        }
        public static ServerCapacity FromEnvironment() => new ServerCapacity(
            Read("PWA_MAX_PLAYERS"), Read("PWA_TOWN_CAPACITY"), Read("PWA_FIELD_CAPACITY"));
        public bool CanAdmit(int admitted, int town, int pending, out string reason)
        {
            reason = "서버 정원이 찼습니다. (" + Total + "명)";
            if (admitted >= Total) return false;
            return CanEnter(GameArea.Town, town + pending, out reason);
        }
        public bool CanEnter(GameArea area, int occupants, out string reason)
        {
            int limit = area == GameArea.Town ? Town : area == GameArea.Field || area == GameArea.Field2 ? Field : int.MaxValue;
            reason = occupants < limit ? "" : (area == GameArea.Town ? "마을" : "필드") + " 정원이 찼습니다. (" + limit + "명)";
            return occupants < limit;
        }
    }
}
