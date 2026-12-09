using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Items;
using Il2CppMenace.States;
using Il2CppMenace.Strategy;
using Il2CppMenace.Strategy.Missions;
using Il2CppMenace.UI;
using Il2CppMenace.UI.Strategy;
using Jiangyu.Game.Strategy;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;
using PseudoRandom = Il2CppMenace.Tools.PseudoRandom;

namespace WOMENACE.Code;

public sealed class ProcurementRewardSystem : JiangyuSystem
{
    private const string MissionRewardId = "wmgfl_collapse_piece_reward";
    private const int MissionRewardPieces = 25;
    private const int OfferChance = 20;
    private IntPtr _missionRewardEffect;
    private StrategicAssetTemplate _missionReward;
    private readonly HashSet<IntPtr> _offered = [];
    private Offer _offer;

    private sealed class Offer(string claimKey, int amount, IntPtr operation)
    {
        public readonly string ClaimKey = claimKey;
        public readonly int Amount = amount;
        public readonly IntPtr Operation = operation;
    }

    public override void OnInit()
    {
        Context.Patches.Postfix("Il2CppMenace.UI.Strategy.OperationResultUIScreen", "OnOpened", OnOperationResult);
        Context.Patches.Postfix("Il2CppMenace.UI.OperationAssetRewardSlot", "Init", OnMissionRewardSlot);
        Context.Patches.Prefix("Il2CppMenace.Strategy.OwnedItems", "AddItem", 3, OnAddItem);
        Context.Patches.Postfix("Il2CppMenace.Strategy.AddItemEffect", "OnAdd", OnAddItemEffect);
        Context.Patches.Prefix("Il2CppMenace.Strategy.Operation", "GenerateMission", BeforeGenerateMission);
    }

    public override void OnTemplatesApplied()
    {
        var reward = Templates.ById<StrategicAssetTemplate>(MissionRewardId);
        _missionRewardEffect = IntPtr.Zero;
        if (reward == null)
            return;
        // The reward carries a single native item effect, because the asset tooltip lists a row
        // per item effect. That effect grants one piece and OnAddItemEffect grants the rest.
        var effects = reward.Effects;
        if (effects != null && effects.Length > 0 && effects[0] != null)
            _missionRewardEffect = effects[0].Pointer;

        _missionReward = reward;
        _offered.Clear();
    }

    // JIANGYU-CONTRACT: Operation.GenerateMission (RVA 0x5BF930) draws each mission's reward
    // from its enemy-difficulty-filtered PotentialStrategicAssets. The reward is added to a
    // mission's template as that mission is about to be generated, which preserves fixed and
    // story rewards. Asking for every mission template at boot would load them all, with what
    // they refer to, two seconds before the title.
    private void BeforeGenerateMission(PatchInfo info)
    {
        if (_missionReward == null || info.Args[0] is not MissionTemplate mission || !_offered.Add(mission.Pointer))
            return;
        var existing = mission.PotentialStrategicAssets;
        if (existing == null || existing.Length == 0)
            return;
        var options = existing.Where(option => option?.StrategicAsset?.GetID() != MissionRewardId).ToList();
        var additions = new List<MissionStrategicAssetTemplate>();
        foreach (var difficulty in Enum.GetValues<MissionEnemyDifficultyFlag>())
        {
            var totalWeight = options.Where(option => option?.StrategicAsset != null
                && (option.ReqMissionEnemyDifficulty & difficulty) != 0)
                .Sum(option => (long)Math.Max(0, option.Weight));
            if (totalWeight == 0)
                continue;
            additions.Add(new MissionStrategicAssetTemplate
            {
                StrategicAsset = _missionReward,
                ReqMissionEnemyDifficulty = difficulty,
                Weight = (int)Math.Clamp((totalWeight * OfferChance + (100 - OfferChance) / 2)
                    / (100 - OfferChance), 1, int.MaxValue),
            });
        }
        if (additions.Count > 0 || options.Count != existing.Length)
            mission.PotentialStrategicAssets = options.Concat(additions).ToArray();
        Context.Log.Debug($"mission reward: offered on '{mission.GetID()}' at {additions.Count} difficult(ies)");
    }

    // JIANGYU-CONTRACT: OperationResultUIScreen.OnOpened (RVA 0x5912F0) draws the operation's
    // item choices, preselects the first in m_SelectedReward, and gives each slot a click
    // closure that selects the reward it captured. Its Continue closure (RVA 0x59BBB0) adds the
    // selected reward through OwnedItems.AddItem(item, false, true) and ends the operation.
    private void OnOperationResult(PatchInfo info)
    {
        var campaign = StrategyState.Get();
        var operation = campaign?.GetCurrentOrPreviousOperation();
        if (info.Instance is not OperationResultUIScreen screen
            || operation?.GetResult()?.GetOperationStatus() != OperationStatus.Completed)
            return;
        var slots = screen.m_RewardSlots;
        var pieces = Templates.ById<CommodityTemplate>(Procurement.PieceId);
        if (slots == null || slots.Count == 0 || pieces == null)
            return;

        // The native operation choices use a fresh RNG seeded from the operation. A separate
        // stream keeps this offer stable on reopening without advancing any campaign rolls.
        var random = new PseudoRandom(unchecked(operation.GetSeed() ^ 0x57C011A9));
        if (random.Next(100) >= OfferChance)
            return;
        var slot = slots[random.Next(slots.Count)];
        var choice = slot?.m_OnLeftClickedAction?.Target?.TryCast<OperationResultUIScreen.__c__DisplayClass41_2>();
        if (choice?.reward == null)
            return;

        var bundle = pieces.Cast<IRewardable>();
        if (screen.m_SelectedReward?.Pointer == choice.reward.Pointer)
            screen.m_SelectedReward = bundle;
        choice.reward = bundle;
        slot.Init(bundle);
        var amount = OperationAmount(operation);
        ShowAmount(slot.m_RewardSlot, amount);
        _offer = new($"{operation.GetTemplate().GetID()}:{operation.GetSeed()}", amount, operation.Pointer);
    }

    private static void OnMissionRewardSlot(PatchInfo info)
    {
        // JIANGYU-CONTRACT: OperationAssetRewardSlot.Init shows both icons on every
        // initialisation. Keep Icon for other screens, but hide the duplicate overlay on
        // this reward card.
        if (info.Instance is OperationAssetRewardSlot slot && info.Args[0] is OperationAssetTemplate asset
            && asset.GetID() == MissionRewardId)
            slot.m_SmallIcon.SetVisible(false);
    }

    private const string AmountName = "wm-reward-amount";

    private static void ShowAmount(RewardSlot slot, int count)
    {
        if (slot == null)
            return;
        var amount = UI.Find(slot, UiSelector.Name(AmountName))?.TryCast<Label>();
        if (amount == null)
        {
            amount = new Label { name = AmountName, pickingMode = PickingMode.Ignore };
            slot.Add(amount);
        }
        amount.text = $"×{count}";
        var style = amount.style;
        style.position = Position.Absolute;
        style.right = 1;
        style.bottom = 0;
        style.marginLeft = style.marginRight = style.marginTop = style.marginBottom = 0;
        style.paddingLeft = style.paddingRight = 2;
        style.paddingTop = style.paddingBottom = 0;
        style.fontSize = 9;
        style.unityFontStyleAndWeight = FontStyle.Normal;
        style.unityTextAlign = TextAnchor.MiddleRight;
        style.color = new(new Color(222 / 255f, 208 / 255f, 154 / 255f));
        style.backgroundColor = new(new Color(0, 0, 0, .6f));
    }

    private static int OperationAmount(Operation operation)
        => operation.GetDuration().IdealPlayedMissions switch
        {
            <= 3 => 50,
            4 => 75,
            _ => 100,
        };

    private void OnAddItem(PatchInfo info)
    {
        if (info.Args[0] is not BaseItemTemplate item || item.GetID() != Procurement.PieceId
            || info.Instance is not OwnedItems owned)
            return;
        if (info.Args[1] is not true)
        {
            GrantOffer(info, item);
            return;
        }
        // The mission reward already displays the bundle. Native item effects request a
        // pickup dialog for each piece, so currency grants suppress those individual dialogs.
        info.Skip = true;
        info.Result = owned.AddItem(item, false, (bool)info.Args[2]);
    }

    // The operation's Continue adds the one piece the bundle card stands for. The whole bundle
    // is granted in its place, once for each operation however often its result is reopened.
    private void GrantOffer(PatchInfo info, BaseItemTemplate item)
    {
        var offer = _offer;
        var screen = UIManager.Get()?.GetActiveScreen()?.TryCast<OperationResultUIScreen>();
        if (offer == null || screen?.m_SelectedReward?.Pointer != item.Pointer
            || StrategyState.Get()?.GetCurrentOrPreviousOperation()?.Pointer != offer.Operation)
            return;
        _offer = null;
        var ledger = Context.State.Get<ProcurementRewardState>();
        if (ledger.LastOperationClaim != offer.ClaimKey)
        {
            // A bundle that could not be granted leaves vanilla's single piece.
            if (!Grant(item.Cast<CommodityTemplate>(), offer.Amount))
                return;
            ledger.LastOperationClaim = offer.ClaimKey;
        }
        info.Skip = true;
    }

    private void OnAddItemEffect(PatchInfo info)
    {
        if (_missionRewardEffect == IntPtr.Zero || info.Instance is not Il2CppObjectBase effect
            || effect.Pointer != _missionRewardEffect)
            return;
        var pieces = Templates.ById<CommodityTemplate>(Procurement.PieceId);
        if (pieces != null && Grant(pieces, MissionRewardPieces - 1))
            Context.Log.Debug($"procurement: mission reward granted {MissionRewardPieces} Collapse Pieces");
    }

    private bool Grant(CommodityTemplate pieces, int amount)
    {
        var result = InventoryExchange.Run([], [(pieces, amount)], Context.Log);
        if (!result.ok)
            Context.Log.Error($"Collapse Piece reward failed: {result.error}");
        return result.ok;
    }
}

public sealed class ProcurementRewardState
{
    public string LastOperationClaim { get; set; }
}
