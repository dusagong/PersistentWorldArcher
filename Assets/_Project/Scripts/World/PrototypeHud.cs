using PersistentWorld.Player;
using PersistentWorld.Items;
using PersistentWorld.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PersistentWorld.World
{
    public sealed class PrototypeHud : MonoBehaviour
    {
        private ArcherController player;
        private enum MenuPage { Main, Skills, Classes }
        private MenuPage menuPage;
        private Vector2 scroll;
        private string message = "";
        private static readonly string[] Keys = { "Q", "E", "Shift" };
        private CombatHud combatHud;

        private void Awake() => combatHud = GetComponent<CombatHud>() ?? gameObject.AddComponent<CombatHud>();

        private void Update()
        {
            if (player != null && !player.MenuOpen) menuPage = MenuPage.Main;
        }

        private void OnGUI()
        {
            if (ItemWindows.BlocksGameplay) return;
            if (player == null) player = FindFirstObjectByType<ArcherController>();
            if (player == null) return;
            GUI.Label(new Rect(Screen.width - 370, 18, 360, 90), "WASD 이동 | 우클릭 평타 | 좌클릭 직업 특수\nQ/E 장착 스킬 | Space 회피 | Shift 보스 스킬\nESC 메뉴 | F 상호작용");
            if (player.Health.IsDead)
            {
                GUI.Box(new Rect(Screen.width / 2f - 240, Screen.height / 2f - 65, 480, 130), "사망");
                var context = player.GetComponent<PersistentWorld.Networking.NetworkActorContext>();
                float countdown = context != null && PersistentWorld.Networking.NetworkGameWorld.Instance != null
                    ? PersistentWorld.Networking.NetworkGameWorld.Instance.DefeatRemaining(context.Area) : 0;
                string status = countdown > 0 ? $"토벌 실패 · {Mathf.CeilToInt(countdown)}초 뒤 마을로 귀환합니다."
                    : player.WaitingForBoss ? "보스전 종료까지 대기 중 · 힐러가 부활시킬 수 있습니다." : $"{Mathf.CeilToInt(player.ReturnRemaining)}초 뒤 마을로 귀환합니다.";
                GUI.Label(new Rect(Screen.width / 2f - 220, Screen.height / 2f - 10, 450, 60), status);
                return;
            }
            combatHud.GetGuideRects(new Vector2(Screen.width, Screen.height), out Rect chargeGuide, out Rect interactionGuide, out Rect dialogueGuide);
            if (player.Skills.IsHolding)
                GUI.Box(chargeGuide, $"{SkillCatalog.Name(player.Skills.HoldingSkill)} · 키를 놓으면 발동  {player.Skills.Charge:P0}");
            if (player.MenuOpen) { DrawMenu(); return; }
            if (!string.IsNullOrEmpty(player.NearbyPrompt))
                GUI.Box(interactionGuide, player.NearbyPrompt);
            if (!string.IsNullOrEmpty(DialogueState.Line))
                GUI.Box(dialogueGuide, DialogueState.Speaker + "\n" + DialogueState.Line);
        }

        private void DrawMenu()
        {
            if (menuPage == MenuPage.Main) { DrawMainMenu(); return; }
            float scale = Mathf.Min(1, Screen.width / 760f, Screen.height / 580f);
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 720 * scale) / 2, (Screen.height - 540 * scale) / 2), Quaternion.identity, Vector3.one * scale);
            GUILayout.BeginArea(new Rect(0, 0, 720, 540), GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(menuPage == MenuPage.Skills ? "스킬" : "직업 선택", GUILayout.Height(30));
            if (GUILayout.Button("닫기 (ESC)", GUILayout.Width(120))) player.SetMenuOpen(false);
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            scroll = GUILayout.BeginScrollView(scroll);
            if (menuPage == MenuPage.Skills) DrawSkills();
            else DrawClasses();
            GUILayout.EndScrollView();
            GUILayout.Label(message, GUILayout.Height(30));
            GUILayout.EndArea();
            GUI.matrix = previous;
        }

        private void DrawMainMenu()
        {
            float scale = Mathf.Min(1, Screen.width / 400f, Screen.height / 300f);
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 360 * scale) / 2,
                (Screen.height - 260 * scale) / 2), Quaternion.identity, Vector3.one * scale);
            GUI.Box(new Rect(0, 0, 360, 260), "메뉴");
            if (GUI.Button(new Rect(20, 42, 320, 50), "장비 · 인벤토리"))
                OpenInventory();
            if (GUI.Button(new Rect(20, 106, 320, 50), "스킬")) OpenPage(MenuPage.Skills);
            if (GUI.Button(new Rect(20, 170, 320, 50), "직업 선택")) OpenPage(MenuPage.Classes);
            GUI.Label(new Rect(20, 232, 320, 20), "ESC · 메뉴 닫기");
            GUI.matrix = previous;
        }

        private void OpenPage(MenuPage page)
        {
            menuPage = page;
            scroll = Vector2.zero;
            message = "";
        }

        private void OpenInventory() => ItemSession.Instance?.GetComponent<InventoryWindow>()?.Open(player.gameObject);

        private void DrawSkills()
        {
            SkillLoadout loadout = player.Loadout;
            GUILayout.Label("일반 스킬 2개 · 보스 스킬 1개 | 특수 스킬은 직업 고정");
            bool canEquip = loadout.CanChangeSkills;
            if (!canEquip) GUILayout.Label("스킬 장착·해제는 마을에서만 가능합니다.");
            for (int slot = 0; slot < 3; slot++)
            {
                GUILayout.BeginHorizontal(GUI.skin.box);
                GUILayout.Label(Keys[slot] + "  " + SkillCatalog.Name(loadout.Slots[slot]), GUILayout.Height(28));
                GUI.enabled = canEquip && loadout.Slots[slot] != SkillId.None;
                if (GUILayout.Button("해제", GUILayout.Width(70))) { loadout.Equip(slot, SkillId.None); message = "스킬을 해제했습니다."; }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(8);
            foreach (SkillId id in SkillCatalog.ForClass(loadout.Class))
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(SkillCatalog.Name(id) + " · MP " + PrototypeManaBalance.Cost(id) +
                    (id == SkillId.ComboSlash ? "/타" : "") + " · " + Cooldown(player.Skills.Cooldown(id)));
                GUILayout.Label(SkillCatalog.Description(id));
                GUILayout.BeginHorizontal();
                GUI.enabled = canEquip;
                for (int slot = 0; slot < 2; slot++)
                    if (GUILayout.Button(Keys[slot] + " 장착")) message = loadout.Equip(slot, id) ? "장착했습니다." : "다른 슬롯에 이미 장착돼 있습니다. 먼저 해제하세요.";
                GUILayout.EndHorizontal();
                GUI.enabled = true;
                GUILayout.EndVertical();
            }
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label((loadout.BossLearned ? "보스 스킬 습득 완료" : $"보스 스킬 북: {loadout.BossSkillBooks}개") + " · MP " + PrototypeManaBalance.Cost(SkillId.BossBlast));
            GUI.enabled = !loadout.BossLearned && loadout.BossSkillBooks > 0;
            if (GUILayout.Button("스킬 북 사용")) loadout.UseBossSkillBook();
            GUI.enabled = canEquip && loadout.BossLearned;
            if (GUILayout.Button("Shift 장착")) loadout.Equip(2, SkillId.BossBlast);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            string special = loadout.Class switch { CharacterClass.Warrior => "패링: 전방 탄막 반사 (원래 피해의 500%)", CharacterClass.Healer => "부활: 근처 아군 HP 70%로 부활 · 3초 무적", _ => "일석이조: 5초간 버프 · 지속 중 우클릭 평타 2연사/공속 증가" };
            GUILayout.Label("좌클릭 " + special + " · MP " + PrototypeManaBalance.SpecialCost(loadout.Class));
            GUILayout.Label("Space 회피 MP " + PrototypeManaBalance.DodgeCost + " · 평타 무료 · MP 즉시 초당 " + PrototypeManaBalance.RecoveryPerSecond + " 회복 (임시)");
        }

        private void DrawClasses()
        {
            bool inTown = SceneManager.GetActiveScene().name == "Town";
            GUILayout.Label("마을에서 직업을 선택할 수 있습니다.");
            GUI.enabled = inTown;
            foreach (CharacterClass type in System.Enum.GetValues(typeof(CharacterClass)))
                if (GUILayout.Button(SkillCatalog.ClassName(type) + (player.Loadout.Class == type ? " (선택됨)" : ""), GUILayout.Height(45)))
                { player.Loadout.SelectClass(type); message = SkillCatalog.ClassName(type) + " 선택 완료"; }
            GUI.enabled = true;
#if UNITY_EDITOR
            GUILayout.Space(15);
            GUILayout.Label("에디터 연습 도구");
            if (GUILayout.Button("연습용 보스 스킬 북 생성")) BossSkillBook.Spawn((Vector2)player.transform.position + Vector2.right);
            if (GUILayout.Button("연습용 부상 아군 생성")) CreateAlly(false);
            if (GUILayout.Button("연습용 사망 아군 생성")) CreateAlly(true);
#endif
        }

#if UNITY_EDITOR
        private void CreateAlly(bool dead)
        {
            GameObject ally = new GameObject(dead ? "Practice Fallen Ally" : "Practice Ally");
            ally.transform.position = player.transform.position + Vector3.right * 1.5f;
            ally.AddComponent<Core.PlaceholderVisual>().Configure(dead ? Color.gray : Color.green, new Vector2(.5f, .7f));
            Combat.Health health = ally.AddComponent<Combat.Health>();
            health.Configure(Combat.Faction.Player, 100, false);
            ally.AddComponent<Combat.CombatStatus>().ApplyVulnerability();
            ally.AddComponent<CircleCollider2D>();
            health.TryDamage(dead ? 100 : 30, Combat.Faction.Enemy);
        }
#endif
        private static string Cooldown(float value) => value <= 0 ? "준비" : $"{value:F1}s";
    }
}
