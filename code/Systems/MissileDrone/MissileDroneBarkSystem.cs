using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Conversations;
using Il2CppMenace.OffmapAbilities;
using Il2CppMenace.States;
using Il2CppMenace.UI;
using Jiangyu.Game;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// What Mayling says of the missile drone: one line as it is called, out of those the template has,
// and one as it arrives. Both go through the bark panel's own queue, so neither cuts off a bark that
// is playing.
public sealed class MissileDroneBarkSystem : JiangyuSystem
{
    private const string AbilityId = "offmap_ability.wmgfl_missile_drone";
    private const string SpeakerId = "mayling_speaker";
    private const string CalledPath = "Mayling/missile_drone_called";
    private const string ArrivedPath = "Mayling/missile_drone_arrived";
    // Vanilla shows a bark without a voice clip for two seconds, too short to read these. The
    // player's own setting for how long barks stay still scales it.
    private const int ReadMilliseconds = 6000;

    // The game reports the state of every pending ability at each turn end, not only when it
    // changes, so the arrival is the first report of an available drone after one on its way.
    private bool _onItsWay;

    public override void OnInit()
    {
        Context.Patches.Postfix("Il2CppMenace.OffmapAbilities.DelayedOffmapAbilities", "Schedule", OnScheduled);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TacticalManager", "InvokeOnOffmapAbilityStateUpdated", OnStateUpdated);
        Context.Patches.Prefix("Il2CppMenace.UI.BarkPanel", "ShowRole", OnShowRole);
    }

    // The panel reads how long a line stays as it brings its speaker on, and forgets what it was
    // told before the bark began. A line with a voice clip has set the clip's length by then.
    private void OnShowRole(PatchInfo info)
    {
        try
        {
            var panel = (info.Instance as Il2CppObjectBase)?.TryCast<BarkPanel>();
            if (panel == null || panel.m_NextNodeDisplayDurationInMs >= 0)
                return;
            if (panel.GetPresenter()?.GetConversation()?.Path is CalledPath or ArrivedPath)
                panel.m_NextNodeDisplayDurationInMs = ReadMilliseconds;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"missile drone: a line could not be held longer: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnScheduled(PatchInfo info)
    {
        try
        {
            if (Argument<OffmapAbilityInstance>(info)?.Template?.name != AbilityId)
                return;
            _onItsWay = true;
            Say(CalledPath);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"missile drone: the call line failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnStateUpdated(PatchInfo info)
    {
        try
        {
            var ability = Argument<DelayedOffmapAbility>(info);
            if (ability?.GetTemplate()?.name != AbilityId)
                return;
            var state = ability.GetCurrentState();
            if (state == DelayedOffmapAbilityState.Scheduled)
            {
                _onItsWay = true;
                return;
            }
            if (state == DelayedOffmapAbilityState.Available && _onItsWay)
                Say(ArrivedPath);
            _onItsWay = false;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"missile drone: the arrival line failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Say(string path)
    {
        var panel = TacticalState.Get()?.GetUI()?.GetBarkPanel();
        if (panel == null)
            return;
        var conversation = ConversationTemplate.GetByPath(path, ConversationTemplate.GetAll());
        var speaker = Templates.ById<SpeakerTemplate>(SpeakerId, msg => Context.Log.Warn($"missile drone: {msg}"));
        if (conversation == null || speaker == null)
        {
            Context.Log.Warn($"missile drone: '{path}' or its speaker is missing, the line is skipped");
            return;
        }
        var speakers = new Il2CppSystem.Collections.Generic.Dictionary<int, SpeakerTemplate>();
        foreach (var role in conversation.Roles)
            speakers[role.Guid] = speaker;
        panel.Enqueue(new ConversationInstance(conversation, speakers, ConversationTriggerType.None));
    }

    private static T Argument<T>(PatchInfo info) where T : Il2CppObjectBase
        => (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<T>();
}
