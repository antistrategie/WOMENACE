using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Items;
using Il2CppMenace.UI.Strategy;
using Jiangyu.Game;
using Jiangyu.Game.Audio;
using Jiangyu.Game.Ui.Components;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The Loadout on a support team's unit window, on the armoury and mission-prep screens alike.
//
// The team's special-weapon slot is retitled LOADOUT and a row of four square tiles covers its
// pickable area, each showing its box's icon, name and the uses it adds. The row follows the
// weapons bay's equip surface (BayEquipUISystem): a tile opens vanilla's own list for the
// special-weapon slot, which for a team lists only its ammo boxes (SupportTeamEquipSystem cuts
// it), and a row picked while a tile is open goes to the Loadout and never to the slot. A free
// copy of the picked box is found, so a second copy of a box can fill a second tile. A right
// click empties a tile.
//
// The row is a sibling of the slot floated over it, never a child, since the game resolves
// clicked elements from their ancestry and a child would open the list for the slot beneath.
public sealed class AmmoLoadoutUISystem : JiangyuSystem
{
    private const string RowName = "wmgfl-ammo-row";
    private const float TileGap = 4f;

    private int _pickSlot = -1;
    private VisualElement _pickWindow;
    private int _pickEpoch;

    public override void OnInit()
    {
        AmmoLoadout.Context = Context;
        Context.Patches.Prefix(VanillaUi.Targets.EquipmentAlternativePicked.Type, VanillaUi.Targets.EquipmentAlternativePicked.Method, OnAlternativePicked);
        Context.Patches.Postfix(VanillaUi.Targets.UnitWindowSetLeader.Type, VanillaUi.Targets.UnitWindowSetLeader.Method, OnWindowChanged);
        Context.Patches.Postfix(VanillaUi.Targets.UnitWindowRefresh.Type, VanillaUi.Targets.UnitWindowRefresh.Method, OnWindowChanged);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => ForgetPick();

    private void ForgetPick()
    {
        _pickSlot = -1;
        _pickWindow = null;
        _pickEpoch++;
    }

    private static SupportTeams.Team TeamOf(VisualElement window)
    {
        var team = SupportTeams.Of(Affinity.LeaderOf(window));
        return team is { HasAmmoLoadout: true } ? team : null;
    }

    private void OnWindowChanged(PatchInfo info)
    {
        if (info.Instance is VisualElement window)
            EnsureUi(window);
    }

    // BayEquipUISystem hides the special-weapon box of every team and puts back the box's vanilla
    // header for anyone but OTs-14, from the same window postfixes as this one, in an order
    // neither controls. So a team with a Loadout is shown and titled a frame later, once both
    // postfixes have run, and its header text is put back here for a plain leader.
    private int _showEpoch;
    private string _vanillaHeader;

    private void EnsureUi(VisualElement window)
    {
        try
        {
            var epoch = ++_showEpoch;
            var leader = Affinity.LeaderOf(window);
            if (TeamOf(window) != null)
            {
                Context.Coroutines.Start(ShowLoadOut(window, epoch));
                return;
            }
            UI.Find(window, UiSelector.Name(RowName))?.SetVisible(false);
            // OTs-14's header is the bay's to write, and a team without a Loadout has no box.
            if (SupportTeams.Of(leader) == null && Affinity.CharacterTag(leader) != Bay.CharacterTag)
            {
                var label = HeaderLabel(FindSpecialSlot(window));
                if (label != null && _vanillaHeader != null)
                    label.text = _vanillaHeader;
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"loadout ui: update failed: {ex.Message}");
        }
    }

    private System.Collections.IEnumerator ShowLoadOut(VisualElement window, int epoch)
    {
        yield return null;
        if (epoch != _showEpoch || window.panel == null)
            yield break;
        try
        {
            var team = TeamOf(window);
            var slot = FindSpecialSlot(window);
            if (team == null || slot == null)
                yield break;
            slot.SetVisible(true);
            var label = HeaderLabel(slot);
            if (label != null)
            {
                // The bay has put the vanilla text back by now, so this is never its own title.
                _vanillaHeader ??= label.text;
                label.text = Locale.Text("WOMENACE::ui/load_out", "LOADOUT") + $" X{AmmoLoadout.SlotCount}";
            }
            var row = UI.Find(window, UiSelector.Name(RowName));
            if (row == null || row.parent != slot.parent)
            {
                row?.RemoveFromHierarchy();
                row = BuildRow(window);
                slot.parent.Add(row);
            }
            PositionRow(row, slot);
            row.SetVisible(true);
            RebuildTiles(row, team, Affinity.LeaderOf(window));
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"loadout ui: showing the Loadout failed: {ex.Message}");
        }
    }

    private static Label HeaderLabel(VisualElement slot)
        => slot == null ? null : UI.Find(slot, UiSelector.Name("SlotHeaderText"))?.TryCast<Label>();

    // The special-weapon EquipmentSlot in the window's loadout column, not one of the entries
    // of the alternatives list, which reuse the same element type.
    private static VisualElement FindSpecialSlot(VisualElement window)
    {
        foreach (var element in UI.FindAll(window, UiSelector.TypeName("EquipmentSlot")))
        {
            var slot = element.TryCast<EquipmentSlot>();
            if (slot == null || slot.GetItemSlotType() != ItemSlot.InfantrySpecial)
                continue;
            if (!AppearanceSlotUi.InsideAlternatives(element, window))
                return element;
        }
        return null;
    }

    // -- the tile row -------------------------------------------------------

    private static readonly Color NameColour = new(228f / 255f, 225f / 255f, 180f / 255f);
    private static readonly Color UsesColour = new(214f / 255f, 178f / 255f, 96f / 255f);
    private static readonly Color DimColour = new(140f / 255f, 133f / 255f, 116f / 255f);

    // Every style is inline: the tiles are built in the equipment column, where no stylesheet
    // of the mod's is attached.
    private VisualElement BuildRow(VisualElement window)
    {
        var row = new VisualElement { name = RowName };
        row.style.position = new StyleEnum<Position>(Position.Absolute);
        for (var i = 0; i < AmmoLoadout.SlotCount; i++)
        {
            var tile = new Button { name = $"wmgfl-ammo-tile-{i}", focusable = false };
            tile.AddToClassList("unit-equipment-slot");
            tile.style.position = new StyleEnum<Position>(Position.Absolute);
            tile.style.paddingLeft = new StyleLength(0f);
            tile.style.paddingRight = new StyleLength(0f);
            tile.style.paddingTop = new StyleLength(0f);
            tile.style.paddingBottom = new StyleLength(0f);
            tile.style.marginLeft = new StyleLength(0f);
            tile.style.marginRight = new StyleLength(0f);
            tile.style.marginTop = new StyleLength(0f);
            tile.style.marginBottom = new StyleLength(0f);
            tile.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);

            // The box icon is square, so it is fitted whole between the number line and the
            // name line rather than filling the tile.
            var art = new VisualElement { name = "Art", pickingMode = PickingMode.Ignore };
            art.style.position = new StyleEnum<Position>(Position.Absolute);
            art.style.left = new StyleLength(4f);
            art.style.right = new StyleLength(4f);
            art.style.top = new StyleLength(16f);
            art.style.bottom = new StyleLength(18f);
            art.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Contain));
            tile.Add(art);

            var border = new VisualElement { name = "Border", pickingMode = PickingMode.Ignore };
            border.AddToClassList("unit-equipment-slot-border");
            UiLayout.Fill(border);
            tile.Add(border);

            var selected = new VisualElement { name = "Selected", pickingMode = PickingMode.Ignore };
            selected.AddToClassList("slot-selected-border");
            UiLayout.Fill(selected);
            selected.SetVisible(false);
            tile.Add(selected);

            var uses = CornerLabel("Uses", UsesColour);
            uses.style.left = new StyleLength(5f);
            tile.Add(uses);

            var number = CornerLabel("Num", DimColour);
            number.text = $"{i + 1:00}";
            number.style.right = new StyleLength(5f);
            tile.Add(number);

            var name = new Label { name = "ItemName", pickingMode = PickingMode.Ignore };
            name.style.position = new StyleEnum<Position>(Position.Absolute);
            name.style.left = new StyleLength(4f);
            name.style.right = new StyleLength(4f);
            name.style.bottom = new StyleLength(3f);
            name.style.fontSize = new StyleLength(9f);
            name.style.color = new StyleColor(NameColour);
            name.style.paddingLeft = new StyleLength(0f);
            name.style.paddingTop = new StyleLength(0f);
            name.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            name.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            name.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            name.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            tile.Add(name);

            var plus = new Label("+") { name = "Plus", pickingMode = PickingMode.Ignore };
            UiLayout.Fill(plus);
            plus.style.fontSize = new StyleLength(20f);
            plus.style.color = new StyleColor(DimColour);
            plus.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            tile.Add(plus);

            var slotIndex = i;
            tile.clickable.clicked += (Action)(() => OnTileClicked(window, slotIndex));
            tile.RegisterCallback(
                Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
                    (Action<PointerDownEvent>)(evt =>
                    {
                        if (evt.button == 1)
                            OnTileCleared(window, slotIndex);
                    })));
            Tooltip.OnHover(tile, () => TileTooltip(window, slotIndex));
            row.Add(tile);
        }
        return row;
    }

    // A label on the tile's top line. The uses and the slot number share one size and no margin
    // or padding, so a label's default spacing never puts them on different lines.
    private static Label CornerLabel(string name, Color colour)
    {
        var label = new Label { name = name, pickingMode = PickingMode.Ignore };
        label.style.position = new StyleEnum<Position>(Position.Absolute);
        label.style.top = new StyleLength(4f);
        label.style.fontSize = new StyleLength(10f);
        label.style.color = new StyleColor(colour);
        label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = new StyleLength(0f);
        label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = new StyleLength(0f);
        return label;
    }

    private Tooltip TileTooltip(VisualElement window, int slotIndex)
    {
        var team = TeamOf(window);
        var slots = team == null ? null : AmmoLoadout.LoadoutOrNull(Context, team);
        var item = slots == null ? null : AmmoLoadout.ResolveItem(slots[slotIndex]);
        var box = AmmoLoadout.BoxOf(item);
        if (item == null || box == null)
            return new Tooltip("wm-ammo-box", 240)
                .Subheading(Locale.Text("WOMENACE::ui/load_out_empty", "EMPTY AMMO SLOT"))
                .Line()
                .Paragraph(Locale.Text("WOMENACE::ui/load_out_empty_body",
                    "Load an ammo box to add its uses to the fire skill it loads. Two copies of one box load it twice."));
        var template = item.GetTemplate();
        var skill = Templates.ById<Il2CppMenace.Tactical.Skills.SkillTemplate>(box.FireSkillId);
        var skillName = box.FireSkillIds.Length > 1
            ? Templates.DefaultText(template?.ShortName, Templates.DefaultText(skill?.Title, box.FireSkillId))
            : Templates.DefaultText(skill?.Title, box.FireSkillId);
        var totalUses = box.UsesPerBox + AmmoSwapSystem.ExtraUsesPerBox(Affinity.LeaderOf(window));
        return new Tooltip("wm-ammo-box", 240)
            .Subheading(Templates.DefaultText(template?.Title, box.Id))
            .Line()
            .Paragraph(Templates.DefaultText(template?.Description))
            .Line()
            .Paragraph($"+{totalUses} " + Locale.Text("WOMENACE::ui/load_out_uses", "uses for") + $" {skillName}");
    }

    // Floats the row over the slot's pickable area. Row and slot share a parent, so the slot's
    // layout rect is in the row's coordinate space. The layout is unresolved right after a
    // rebuild, so a geometry callback re-anchors once it lands.
    private void PositionRow(VisualElement row, VisualElement slot)
    {
        Reposition(row, slot);
        if (slot.ClassListContains("wm-ammo-anchor"))
            return;
        slot.AddToClassList("wm-ammo-anchor");
        var host = slot.parent;
        slot.RegisterCallback(
            Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<EventCallback<GeometryChangedEvent>>(
                (Action<GeometryChangedEvent>)(_ =>
                {
                    var current = host != null ? UI.Find(host, UiSelector.Name(RowName)) : null;
                    if (current != null)
                        Reposition(current, slot);
                })));
    }

    private static void Reposition(VisualElement row, VisualElement slot)
    {
        var rect = slot.layout;
        if (float.IsNaN(rect.x) || float.IsNaN(rect.width))
            return;
        var pickable = UI.Find(slot, UiSelector.Name("Pickable"));
        var inner = pickable?.layout ?? new Rect(0f, 0f, rect.width, rect.height);
        if (float.IsNaN(inner.width) || inner.width <= 0f)
            inner = new Rect(0f, 0f, rect.width, rect.height);
        var width = Mathf.Max(0f, rect.width - 2f * inner.x);
        var height = Mathf.Max(0f, rect.height - inner.y - inner.x);
        row.style.left = new StyleLength(rect.x + inner.x);
        row.style.top = new StyleLength(rect.y + inner.y);
        row.style.width = new StyleLength(width);
        row.style.height = new StyleLength(height);
        var tileWidth = (width - TileGap * (AmmoLoadout.SlotCount - 1)) / AmmoLoadout.SlotCount;
        for (var i = 0; i < AmmoLoadout.SlotCount && i < row.childCount; i++)
        {
            var tile = row.ElementAt(i);
            tile.style.left = new StyleLength(i * (tileWidth + TileGap));
            tile.style.top = new StyleLength(0f);
            tile.style.width = new StyleLength(tileWidth);
            tile.style.height = new StyleLength(height);
        }
    }

    private void RebuildTiles(VisualElement row, SupportTeams.Team team, Il2CppMenace.Strategy.BaseUnitLeader leader = null)
    {
        // A sold box leaves its guid behind. Clear those before painting, so a gone box stops
        // answering a right click on an empty-looking tile.
        var pruned = AmmoLoadout.Prune(Context, team);
        if (pruned > 0)
            Context.Log.Debug($"loadout: cleared {pruned} slot(s) of '{team.Name}' whose box is no longer owned");
        var extraPerBox = AmmoSwapSystem.ExtraUsesPerBox(leader);
        var slots = AmmoLoadout.LoadoutOrNull(Context, team) ?? new string[AmmoLoadout.SlotCount];
        for (var i = 0; i < AmmoLoadout.SlotCount && i < row.childCount; i++)
        {
            var tile = row.ElementAt(i);
            var item = AmmoLoadout.ResolveItem(slots[i]);
            var box = AmmoLoadout.BoxOf(item);
            var template = item?.GetTemplate();
            var filled = box != null && template != null;
            var art = UI.Find(tile, UiSelector.Name("Art"));
            if (art != null)
            {
                var icon = template?.IconEquipment ?? template?.Icon;
                art.style.backgroundImage = filled && icon != null ? new StyleBackground(icon) : new StyleBackground();
                art.SetVisible(filled);
            }
            var name = UI.Find(tile, UiSelector.Name("ItemName"))?.TryCast<Label>();
            if (name != null)
                name.text = filled ? Templates.DefaultText(template.ShortName, Templates.DefaultText(template.Title, box.Id)) : string.Empty;
            var uses = UI.Find(tile, UiSelector.Name("Uses"))?.TryCast<Label>();
            if (uses != null)
                uses.text = filled ? $"+{box.UsesPerBox + extraPerBox}" : string.Empty;
            UI.Find(tile, UiSelector.Name("Plus"))?.SetVisible(!filled);
            UI.Find(tile, UiSelector.Name("Selected"))?.SetVisible(_pickSlot == i);
        }
    }

    private static (UnitWindowEquipment Equipment, EquipmentSlot Slot) Vanilla(VisualElement window)
        => (window.TryCast<UnitWindow>()?.m_Equipment, FindSpecialSlot(window)?.TryCast<EquipmentSlot>());

    private void OnTileClicked(VisualElement window, int slotIndex)
    {
        try
        {
            var (equipment, slot) = Vanilla(window);
            if (equipment == null || slot == null)
            {
                Context.Log.Warn("loadout ui: the unit window has no equipment panel or special-weapon slot to open a list for");
                return;
            }
            Sound.Click();
            if (_pickSlot == slotIndex)
            {
                equipment.HideEquipmentAlternatives();
                ClosePicker(window);
                return;
            }
            _pickSlot = slotIndex;
            _pickWindow = window;
            SyncTiles(window);
            Context.Coroutines.Start(OpenPicker(window, equipment, slot, ++_pickEpoch));
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"loadout ui: tile click failed: {ex.Message}");
        }
    }

    private static bool ListOpen(UnitWindowEquipment equipment)
        => equipment.m_EquipmentAlternativesContainer is { } list && list.visible;

    private static bool ListIsAnotherSlots(UnitWindowEquipment equipment)
        => equipment.m_SlotWithVisibleAlternatives is { } slot && slot.GetItemSlotType() != ItemSlot.InfantrySpecial;

    // Opens vanilla's list for the special-weapon slot on the frame after the click, since
    // vanilla closes an open list on any press that ends outside it, the tile's own click
    // included. Then watches for vanilla closing it.
    private System.Collections.IEnumerator OpenPicker(VisualElement window, UnitWindowEquipment equipment, EquipmentSlot slot, int epoch)
    {
        yield return null;
        if (epoch != _pickEpoch || window.panel == null)
            yield break;
        try
        {
            if (ListOpen(equipment))
                equipment.HideEquipmentAlternatives();
            equipment.OnEquipmentSlotLeftClick(slot);
            if (!ListOpen(equipment))
                Context.Log.Warn("loadout ui: vanilla did not open its list for the special-weapon slot");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"loadout ui: opening the list failed: {ex.GetType().Name}: {ex.Message}");
        }
        yield return null;
        for (var frame = 0; epoch == _pickEpoch; frame++)
        {
            if (window.panel == null || !ListOpen(equipment) || ListIsAnotherSlots(equipment))
            {
                ClosePicker(window);
                yield break;
            }
            if (frame % MarkEveryFrames == 0)
                MarkHeldRow(equipment);
            yield return null;
        }
    }

    private const int MarkEveryFrames = 8;

    // Vanilla marks the row of what the slot itself holds, which is nothing. The mark goes to
    // the row of the box the open tile holds, and to the empty row only when the tile is empty.
    private void MarkHeldRow(UnitWindowEquipment equipment)
    {
        try
        {
            var list = equipment.m_EquipmentAlternativesContainer;
            var team = SupportTeams.Of(equipment.m_Leader);
            if (list == null || _pickSlot < 0 || team == null)
                return;
            var held = AmmoLoadout.LoadoutOrNull(Context, team)?[_pickSlot];
            var kind = held != null ? AmmoLoadout.ResolveItem(held)?.GetTemplate() : null;
            foreach (var row in UI.FindAll(list, UiSelector.TypeName("EquipmentSlot")))
            {
                var item = row.TryCast<EquipmentSlot>()?.GetItem();
                var marked = item == null ? kind == null : kind != null && item.GetTemplate()?.Pointer == kind.Pointer;
                UI.Find(row, UiSelector.Name("Selected"))?.SetVisible(marked);
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"loadout ui: marking the held row failed: {ex.Message}");
        }
    }

    private void OnTileCleared(VisualElement window, int slotIndex)
    {
        try
        {
            var team = TeamOf(window);
            if (team == null || AmmoLoadout.LoadoutOrNull(Context, team)?[slotIndex] == null)
                return;
            Sound.RightClick();
            Vanilla(window).Equipment?.HideEquipmentAlternatives();
            if (AmmoLoadout.TrySetSlot(Context, team, slotIndex, null, out _))
                Context.Coroutines.Start(RefreshAfterEquip(window));
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"loadout ui: clearing a tile failed: {ex.Message}");
        }
    }

    // A row of vanilla's list picked for a team with a Loadout. The row is a kind of box, and
    // the copy that goes to the tile is one no unit holds and no slot has.
    private void OnAlternativePicked(PatchInfo info)
    {
        try
        {
            var equipment = (info.Instance as Il2CppObjectBase)?.TryCast<UnitWindowEquipment>();
            var row = (info.Args[0] as Il2CppObjectBase)?.TryCast<EquipmentSlot>();
            var team = SupportTeams.Of(equipment?.m_Leader);
            if (equipment == null || row == null || team is not { HasAmmoLoadout: true })
                return;
            var ours = _pickSlot >= 0 && _pickWindow?.TryCast<UnitWindow>()?.m_Equipment?.Pointer == equipment.Pointer;
            // The row that takes an item off carries none. In a tile's list it empties the tile.
            if (row.GetItem() == null && ours)
            {
                info.Skip = true;
                OnTileCleared(_pickWindow, _pickSlot);
                return;
            }
            if (row.GetItemSlotType() != ItemSlot.InfantrySpecial)
                return;
            // The team's special-weapon slot is the Loadout and never holds an item itself, so
            // vanilla's handler does not run for it, whatever comes of the pick.
            info.Skip = true;
            if (!ours)
                return;
            var window = _pickWindow;
            var slots = AmmoLoadout.Loadout(Context, team);
            var free = AmmoLoadout.FreeCopy(row.GetItem()?.GetTemplate(), slots);
            var error = "no free copy";
            if (free == null || !AmmoLoadout.TrySetSlot(Context, team, _pickSlot, free, out error))
            {
                Sound.RightClick();
                Context.Log.Debug($"loadout: pick refused: {error}");
                return;
            }
            Sound.Click();
            equipment.HideEquipmentAlternatives();
            Context.Coroutines.Start(RefreshAfterEquip(window));
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"loadout ui: pick failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void ClosePicker(VisualElement window)
    {
        ForgetPick();
        SyncTiles(window);
    }

    private void SyncTiles(VisualElement window)
    {
        var row = UI.Find(window, UiSelector.Name(RowName));
        if (row == null)
            return;
        for (var i = 0; i < row.childCount; i++)
            UI.Find(row.ElementAt(i), UiSelector.Name("Selected"))?.SetVisible(_pickSlot == i);
    }

    // Repaints the window a frame later, so the vanilla row whose click is still dispatching is
    // not destroyed under it.
    private System.Collections.IEnumerator RefreshAfterEquip(VisualElement window)
    {
        yield return null;
        try
        {
            var unitWindow = window.TryCast<UnitWindow>();
            var leader = unitWindow?.m_CurrentLeader;
            if (unitWindow != null && leader != null && leader.IsAlive())
                unitWindow.SetLeader(leader);
        }
        finally
        {
            ClosePicker(window);
        }
    }
}
