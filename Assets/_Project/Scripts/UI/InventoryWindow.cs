using System.Collections;
using System.Collections.Generic;
using PersistentWorld.Combat;
using PersistentWorld.Items;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using UnityEngine;
using UnityEngine.UIElements;

namespace PersistentWorld.UI
{
    [DefaultExecutionOrder(-100)]
    public sealed partial class InventoryWindow : MonoBehaviour
    {
        private static InventoryWindow active;
        public static bool IsOpen => active != null && active.visible;
        private static readonly EquipmentSlot[] Slots = { EquipmentSlot.Head, EquipmentSlot.Chest,
            EquipmentSlot.Legs, EquipmentSlot.Weapon, EquipmentSlot.Hands, EquipmentSlot.Feet };
        private static readonly string[] Categories = { "장비", "소모품", "재료", "퀘스트" };
        private readonly Dictionary<EquipmentSlot, Button> equipmentButtons = new Dictionary<EquipmentSlot, Button>();
        private readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();
        private ItemSession session;
        private NetworkGameWorld network;
        private PlayerInventoryProfile Profile => network != null ? network.ClientInventory : session?.Profile;
        private PanelSettings settings;
        private UIDocument document;
        private Font font;
        private bool ownsFont;
        private VisualElement screen, menu, panel, grid, questList, selectionPanel;
        private ScrollView bagScroll;
        private Label capacity, title, description, message, setStatus, hoverHint;
        private Image preview;
        private Button action;
        private readonly Button[] potionButtons = new Button[2];
        private readonly List<Button> tabs = new List<Button>();
        private GameObject actor;
        private ItemCategory category;
        private string selectedId;
        private EquipmentSlot selectedSlot;
        private bool visible, dirty;
        private PlayerInventoryProfile observedProfile;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => active = null;

        private void OnEnable() => StartCoroutine(InitializeWhenReady());

        private IEnumerator InitializeWhenReady()
        {
            session = GetComponent<ItemSession>();
            network = GetComponent<NetworkGameWorld>();
            while (session != null && Profile == null) yield return null;
            if (session != null || network != null) Initialize();
        }

        private void Initialize()
        {
            session = GetComponent<ItemSession>();
            active = this;
            var tree = Resources.Load<VisualTreeAsset>("UI/InventoryScreen");
            var template = Resources.Load<PanelSettings>("UI/BlacksmithPanel");
            if (tree == null || template == null) { Debug.LogError("Inventory UI assets are missing."); return; }
            settings = Instantiate(template);
            settings.screenMatchMode = PanelScreenMatchMode.Expand;
            settings.sortingOrder = 101;
            var ui = new GameObject("Inventory UI");
            ui.transform.SetParent(transform, false);
            ui.SetActive(false);
            document = ui.AddComponent<UIDocument>();
            document.panelSettings = settings;
            document.visualTreeAsset = tree;
            ui.SetActive(true);
            font = Resources.Load<Font>("UI/Fonts/Galmuri11");
            ownsFont = font == null;
            if (ownsFont) font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Arial" }, 16);
            document.rootVisualElement.AddToClassList("inventory-document");
            document.rootVisualElement.style.unityFont = font;
            screen = document.rootVisualElement.Q("inventory-screen");
            UiJuice.Attach(document.rootVisualElement);
            InitializeEquipmentDrag();
            hoverHint = new Label { pickingMode = PickingMode.Ignore };
            hoverHint.style.position = Position.Absolute; hoverHint.style.width = 290;
            hoverHint.style.paddingLeft = hoverHint.style.paddingRight = hoverHint.style.paddingTop = hoverHint.style.paddingBottom = 10;
            hoverHint.style.backgroundColor = new Color(.035f, .05f, .07f, .98f);
            hoverHint.style.color = Color.white; hoverHint.style.whiteSpace = WhiteSpace.Normal;
            hoverHint.style.display = DisplayStyle.None;
            document.rootVisualElement.Add(hoverHint);
            menu = screen.Q("pause-menu");
            panel = screen.Q("inventory-panel");
            RpgUiSurface.AddTo(panel, RpgUiSurface.Finish.Window);
            RpgUiSurface.AddTo(screen.Q(className: "equipment-pane"), RpgUiSurface.Finish.Section);
            RpgUiSurface.AddTo(screen.Q("selection-panel"), RpgUiSurface.Finish.Section);
            grid = screen.Q("bag-grid");
            grid.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                if (!Mathf.Approximately(evt.oldRect.width, evt.newRect.width)) ResizeBagCells();
            });
            bagScroll = screen.Q<ScrollView>("bag-scroll");
            questList = screen.Q("quest-list");
            selectionPanel = screen.Q("selection-panel");
            capacity = screen.Q<Label>("bag-capacity");
            title = screen.Q<Label>("selection-title");
            description = screen.Q<Label>("selection-description");
            message = screen.Q<Label>("inventory-message");
            setStatus = screen.Q<Label>("set-status");
            preview = screen.Q<Image>("character-preview");
            preview.scaleMode = ScaleMode.ScaleToFit;
            action = screen.Q<Button>("equipment-action");
            RpgUiSurface.AddTo(action, RpgUiSurface.Finish.Button);
            action.clicked += ApplySelection;
            for (int i = 0; i < potionButtons.Length; i++)
            {
                int slot = i;
                var button = new Button(() =>
                {
                    if (NetworkGameWorld.IsPotion(selectedId))
                        NetworkSandboxPlayer.LocalPlayer?.ItemRpc((byte)ItemCommand.AssignPotion, selectedId, slot);
                });
                button.AddToClassList("hidden");
                action.parent.Add(button);
                potionButtons[i] = button;
            }
            screen.Q<Button>("open-inventory").clicked += () => Open(actor);
            screen.Q<Button>("resume-game").clicked += Close;
            screen.Q<Button>("close-inventory").clicked += Close;
            RpgUiSurface.AddTo(screen.Q<Button>("close-inventory"), RpgUiSurface.Finish.Button);
            foreach (EquipmentSlot slot in Slots)
            {
                var button = new Button(() => SelectEquipped(slot));
                button.name = "equipment-" + slot.ToString().ToLowerInvariant();
                button.AddToClassList("equipment-slot");
                RpgUiSurface.AddTo(button, RpgUiSurface.Finish.Slot);
                button.Add(new UpgradeItemIcon());
                button.Add(new Label(SlotName(slot)) { pickingMode = PickingMode.Ignore });
                screen.Q(SlotsIndex(slot) < 3 ? "equipment-left" : "equipment-right").Add(button);
                equipmentButtons.Add(slot, button);
                BindEquipmentDrag(button, () => Profile?.GetEquipped(slot), slot);
                BindTooltip(button);
            }
            for (int i = 0; i < Categories.Length; i++)
            {
                var value = (ItemCategory)i;
                var button = new Button(() => SelectCategory(value)) { text = Categories[i] };
                button.AddToClassList("category-tab");
                RpgUiSurface.AddTo(button, RpgUiSurface.Finish.Button);
                screen.Q("category-tabs").Add(button);
                tabs.Add(button);
            }
            if (session != null) session.ProfileChanged += BindProfile;
            if (network != null) network.ClientInventoryChanged += BindProfile;
            BindProfile();
        }

        private void BindProfile()
        {
            CancelEquipmentDrag();
            if (observedProfile != null) observedProfile.Changed -= MarkDirty;
            observedProfile = Profile;
            if (observedProfile != null) observedProfile.Changed += MarkDirty;
            dirty = true;
        }

        private static int SlotsIndex(EquipmentSlot slot) => System.Array.IndexOf(Slots, slot);
        private void MarkDirty() => dirty = true;

        private void Update()
        {
            if (screen == null) return;
            if (visible)
            {
                var health = actor != null ? actor.GetComponent<Health>() : null;
                bool alive = network != null ? network.Local?.hp > 0 : health != null && !health.IsDead;
                if (!alive || Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.I)) { hoverHint.style.display = DisplayStyle.None; Close(); return; }
                if (network != null) message.text = network.Frame.message;
                if (network != null && NetworkGameWorld.IsPotion(selectedId)) RefreshPotionButtons();
                if (dirty) Refresh();
                return;
            }
        }

        public void Open(GameObject player)
        {
            if (screen == null || player == null) return;
            ArcherController controller = player.GetComponent<ArcherController>();
            if (controller == null || controller.Health.IsDead) return;
            controller.SetMenuOpen(false);
            controller.Skills.Cancel();
            Show(player);
        }

        public void OpenOnline()
        {
            if (screen == null || Profile == null || network.Local?.hp <= 0) return;
            Show(null);
        }

        private void Show(GameObject player)
        {
            GetComponent<BlacksmithWindow>()?.Close();
            actor = player;
            visible = true;
            selectedId = null;
            selectedSlot = EquipmentSlot.None;
            category = ItemCategory.Equipment;
            bagScroll.scrollOffset = Vector2.zero;
            screen.RemoveFromClassList("hidden");
            menu.AddToClassList("hidden");
            panel.RemoveFromClassList("hidden");
            message.text = "아이템을 선택하면 아래에서 정보를 확인할 수 있습니다.";
            Refresh();
            UiJuice.PopIn(screen.Q("inventory-panel"));
        }

        public void Close()
        {
            CancelEquipmentDrag();
            if (!visible) return;
            UiSound.Close();
            visible = false;
            ItemWindows.ConsumeClose();
            screen?.AddToClassList("hidden");
            actor = null;
        }

        private void SelectCategory(ItemCategory value)
        {
            category = value;
            selectedId = null;
            selectedSlot = EquipmentSlot.None;
            bagScroll.scrollOffset = Vector2.zero;
            Refresh();
        }

        private void SelectEquipped(EquipmentSlot slot)
        {
            selectedSlot = slot;
            selectedId = Profile.GetEquipped(slot);
            Refresh();
        }

        private Sprite Icon(ItemDefinition item)
        {
            if (!icons.TryGetValue(item.Id, out Sprite sprite))
            { sprite = Resources.Load<Sprite>(item.IconPath); icons.Add(item.Id, sprite); }
            return sprite;
        }

        private void Refresh()
        {
            CancelEquipmentDrag();
            dirty = false;
            var profile = Profile;
            screen.Q<Label>("class-label").text = ClassName(profile.Class) + " · 장착 장비";
            preview.sprite = FourDirectionCharacterArt.Frame(ItemSession.ToCharacterClass(profile.Class), CharacterMotion.Idle, 0, 0);
            var inventory = profile.Inventory;
            bool showingQuests = category == ItemCategory.Quest;
            bagScroll.EnableInClassList("hidden", showingQuests);
            capacity.EnableInClassList("hidden", showingQuests);
            questList.EnableInClassList("hidden", !showingQuests);
            selectionPanel.RemoveFromClassList("hidden");
            selectionPanel.style.visibility = showingQuests && selectedSlot == EquipmentSlot.None ? Visibility.Hidden : Visibility.Visible;
            message.RemoveFromClassList("hidden");
            message.style.visibility = showingQuests && string.IsNullOrEmpty(session?.SaveError) ? Visibility.Hidden : Visibility.Visible;
            if (selectedSlot != EquipmentSlot.None) selectedId = profile.GetEquipped(selectedSlot);
            else if (selectedId != null && inventory.GetCount(selectedId) == 0) selectedId = null;
            capacity.text = $"전체 가방 {inventory.UsedSlots} / {inventory.Capacity}칸 · 장착 장비 제외";
            for (int i = 0; i < tabs.Count; i++)
            {
                tabs[i].EnableInClassList("selected", i == (int)category);
                RpgUiSurface.Repaint(tabs[i]);
            }
            foreach (var pair in equipmentButtons)
            {
                ItemCatalog.TryGet(profile.GetEquipped(pair.Key), out ItemDefinition equipped);
                pair.Value.Q<UpgradeItemIcon>().SetItem(equipped == null ? null : Icon(equipped), equipped == null ? 0 : profile.GetUpgradeLevel(equipped.Id));
                pair.Value.Q<Label>().text = SlotName(pair.Key) + (equipped != null && profile.GetUpgradeLevel(equipped.Id) > 0 ? " +" + profile.GetUpgradeLevel(equipped.Id) : "");
                pair.Value.tooltip = equipped == null ? SlotName(pair.Key) + " · 비어 있음" : ItemHint(equipped);
                pair.Value.EnableInClassList("selected", selectedSlot == pair.Key);
                RpgUiSurface.Repaint(pair.Value);
            }
            int pieces = profile.GetBonuses().SetPieces;
            setStatus.text = $"세트 {pieces}/6\n" +
                $"3부위: 일반 몬스터 피해 +20% {(pieces >= 3 ? "[적용]" : "")}\n" +
                $"5부위: 보스 피격 피해 -20% {(pieces >= 5 ? "[적용]" : "")}\n" +
                $"6부위: 보스에게 주는 피해 +30% {(pieces >= 6 ? "[적용]" : "")}";
            grid.Clear();
            RefreshSelection();
            if (!string.IsNullOrEmpty(session?.SaveError)) message.text = "저장할 수 없습니다. 저장 위치를 확인해주세요.";
            if (showingQuests) return;
            int cells = 0;
            foreach (ItemDefinition item in ItemCatalog.All)
            {
                if (item.Category != category) continue;
                int remaining = inventory.GetCount(item.Id);
                int limit = item.IsEquipment ? 1 : inventory.StackLimit;
                while (remaining > 0)
                {
                    int quantity = System.Math.Min(remaining, limit);
                    var cell = new Button(() => { selectedId = item.Id; selectedSlot = EquipmentSlot.None; Refresh(); });
                    cell.AddToClassList("bag-cell");
                    RpgUiSurface.AddTo(cell, RpgUiSurface.Finish.Slot);
                    if (item.IsEquipment) BindEquipmentDrag(cell, () => item.Id, EquipmentSlot.None);
                    cell.tooltip = ItemHint(item);
                    BindTooltip(cell);
                    var icon = new UpgradeItemIcon();
                    icon.SetItem(Icon(item), profile.GetUpgradeLevel(item.Id));
                    cell.Add(icon);
                    if (profile.GetUpgradeLevel(item.Id) > 0)
                    {
                        var upgrade = new Label("+" + profile.GetUpgradeLevel(item.Id)) { pickingMode = PickingMode.Ignore };
                        upgrade.AddToClassList("upgrade-level");
                        cell.Add(upgrade);
                    }
                    if (!item.IsEquipment)
                    {
                        var count = new Label(quantity.ToString()) { pickingMode = PickingMode.Ignore };
                        count.AddToClassList("stack-count");
                        cell.Add(count);
                    }
                    cell.EnableInClassList("selected", selectedSlot == EquipmentSlot.None && selectedId == item.Id);
                    grid.Add(cell);
                    remaining -= quantity;
                    cells++;
                }
            }
            while (cells++ < inventory.Capacity)
            {
                var empty = new Button(() => { selectedId = null; selectedSlot = EquipmentSlot.None; Refresh(); });
                empty.AddToClassList("bag-cell");
                RpgUiSurface.AddTo(empty, RpgUiSurface.Finish.Slot);
                grid.Add(empty);
            }
            ResizeBagCells();
        }

        private void ResizeBagCells()
        {
            if (grid == null) return;
            float width = grid.contentRect.width;
            if (!(width > 0f)) return;
            int columns = Mathf.Clamp(Mathf.FloorToInt(width / 98f), 1, 8);
            float size = Mathf.Max(1f, Mathf.Floor(width / columns) - 2f);
            foreach (VisualElement cell in grid.Children())
            {
                cell.style.width = size;
                cell.style.height = size;
            }
        }

        private void BindTooltip(VisualElement element)
        {
            element.RegisterCallback<PointerEnterEvent>(evt =>
            {
                if (!visible || draggingEquipment || string.IsNullOrEmpty(element.tooltip)) return;
                hoverHint.text = element.tooltip; hoverHint.style.display = DisplayStyle.Flex;
                TooltipLayout.Show(hoverHint, Mathf.Min(290, screen.worldBound.width - 8),
                    new Vector2(evt.position.x + 12, evt.position.y - 8), document.rootVisualElement.worldBound);
                hoverHint.BringToFront();
            });
            element.RegisterCallback<PointerLeaveEvent>(_ => hoverHint.style.display = DisplayStyle.None);
        }
        private string ItemHint(ItemDefinition item)
        {
            if (NetworkGameWorld.IsPotion(item.Id)) return Profile.DisplayName(item) +
                (item.Id == PersistentWorld.World.MonsterDropTable.HealthPotion ? "\nHP 30 회복" : "\nMP 30 회복") +
                "\n1·2번에 장착 후 사용 · 재사용 10초 · 마나 소모 없음";
            if (item.IsEquipment) return Profile.DisplayName(item) +
                $"\n공격력 +{item.Attack + Profile.GetUpgradeLevel(item.Id)} · 방어력 +{item.Defense}\n이동속도 +{item.MoveSpeed:0.0}";
            return Profile.DisplayName(item) + "\n장비 제작·강화에 사용하는 재료";
        }
        private void RefreshSelection()
        {
            action.AddToClassList("hidden");
            foreach (Button button in potionButtons) button.AddToClassList("hidden");
            if (!ItemCatalog.TryGet(selectedId, out ItemDefinition item))
            {
                title.text = selectedSlot == EquipmentSlot.None ? "선택한 아이템 없음" : SlotName(selectedSlot) + " · 비어 있음";
                description.text = "왼쪽 장착 장비 또는 오른쪽 가방의 아이템을 선택하세요.";
                return;
            }
            bool equipped = selectedSlot != EquipmentSlot.None;
            title.text = Profile.DisplayName(item) + (equipped ? " · 장착 중" : "");
            if (!item.IsEquipment)
            {
                description.text = Categories[(int)item.Category] + $" · 총 보유 {Profile.Inventory.GetCount(item.Id)}개";
                if (network != null && NetworkGameWorld.IsPotion(item.Id))
                {
                    description.text += "\n1·2번에 장착한 뒤 전투 중 해당 키를 눌러 사용하세요.";
                    RefreshPotionButtons();
                    foreach (Button button in potionButtons) button.RemoveFromClassList("hidden");
                }
                return;
            }
            string stats = "";
            if (item.Attack != 0) stats += $"공격력 +{item.Attack + Profile.GetUpgradeLevel(item.Id)}  ";
            if (item.Defense != 0) stats += $"방어력 +{item.Defense}  ";
            if (item.MoveSpeed != 0) stats += $"이동속도 +{item.MoveSpeed:0.0}";
            bool allowed = item.CanEquip(Profile.Class);
            description.text = SlotName(item.Slot) + " · " + (item.RequiredClass.HasValue ? ClassName(item.RequiredClass.Value) + " 전용" : "전 직업 공용") +
                "\n" + stats + (allowed ? "" : "\n현재 직업으로 장착할 수 없습니다.");
            action.text = equipped ? "해제" : "장착";
            action.RemoveFromClassList("hidden");
            bool sameEquipped = !equipped && Profile.GetEquipped(item.Slot) == item.Id;
            action.SetEnabled(allowed && !sameEquipped);
            if (sameEquipped) description.text += "\n같은 장비를 이미 장착하고 있습니다.";
        }

        private void RefreshPotionButtons()
        {
            string[] assigned = network.Frame?.potionSlots;
            for (int i = 0; i < potionButtons.Length; i++)
                potionButtons[i].text = $"{i + 1}번 " + (assigned != null && i < assigned.Length && assigned[i] == selectedId ? "해제" : "장착");
        }

        private void ApplySelection()
        {
            if (selectedId == null) return;
            bool removing = selectedSlot != EquipmentSlot.None;
            if (network != null)
            {
                ItemCommand command = removing ? ItemCommand.Unequip : ItemCatalog.TryGet(selectedId, out var selected) && selected.IsEquipment
                    ? ItemCommand.Equip : ItemCommand.Use;
                NetworkSandboxPlayer.LocalPlayer?.ItemRpc((byte)command, selectedId, (int)selectedSlot);
                return;
            }
            string reason;
            bool success = removing ? Profile.TryUnequip(selectedSlot, out reason) : Profile.TryEquip(selectedId, out reason);
            if (success && !removing && ItemCatalog.TryGet(selectedId, out ItemDefinition item)) selectedSlot = item.Slot;
            message.text = success ? (removing ? "장비를 해제했습니다." : "장비를 장착했습니다.") : reason;
            Refresh();
        }

        private static string ClassName(PlayerClass value) => value == PlayerClass.Warrior ? "전사" : value == PlayerClass.Archer ? "궁수" : "힐러";
        private static string SlotName(EquipmentSlot value)
        {
            switch (value)
            {
                case EquipmentSlot.Weapon: return "무기";
                case EquipmentSlot.Head: return "모자";
                case EquipmentSlot.Chest: return "상의";
                case EquipmentSlot.Legs: return "하의";
                case EquipmentSlot.Hands: return "장갑";
                case EquipmentSlot.Feet: return "신발";
                default: return "";
            }
        }

        private void OnDisable()
        {
            StopAllCoroutines();
            Close();
            if (observedProfile != null) observedProfile.Changed -= MarkDirty;
            if (session != null) session.ProfileChanged -= BindProfile;
            if (network != null) network.ClientInventoryChanged -= BindProfile;
            observedProfile = null;
            if (active == this) active = null;
            if (document != null) Destroy(document.gameObject);
            if (settings != null) Destroy(settings);
            if (font != null && ownsFont) Destroy(font);
            document = null;
            settings = null;
            font = null;
            ownsFont = false;
            dragGhost = null;
            dragIcon = null;
            screen = null;
            menu = null;
            panel = null;
            grid = null;
            bagScroll = null;
            questList = null;
            selectionPanel = null;
            equipmentButtons.Clear();
            tabs.Clear();
            icons.Clear();
            selectedId = null;
            selectedSlot = EquipmentSlot.None;
            dirty = false;
        }
    }
}
