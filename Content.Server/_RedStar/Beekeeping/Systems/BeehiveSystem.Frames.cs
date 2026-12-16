using Content.Server.Construction;
using Content.Server.Stack;
using Content.Shared._RedStar.Beekeeping.Components;
using Content.Shared._RedStar.Beekeeping.Events;
using Content.Shared._RedStar.Beekeeping.Visuals;
using Content.Shared.Chemistry.Components;
using Content.Shared.Destructible;
using Content.Shared.DoAfter;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Shared.Containers;
using Robust.Shared.Random;

namespace Content.Server._RedStar.Beekeeping.Systems;

/// <summary>
/// The server side of cutting a frame (the tool check and the progress bar are shared), in two steps on a capped frame:
/// the first cut takes the wax caps off, the second the combs. A frame that is not capped yet gives its combs in one cut
/// and no wax. The frame stays and goes back into the hive empty.
/// </summary>
public sealed partial class BeehiveSystem
{
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private StackSystem _stack = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedContainerSystem _container = default!;

    protected override Type[] FrameInteractBefore => [typeof(ConstructionSystem)];

    [SubscribeLocalEvent]
    private void OnFrameCut(Entity<BeeFrameComponent> ent, ref BeeFrameCutDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;

        if (ent.Comp.Combs <= 0)
            return;

        // First cut on a capped frame: only the wax caps come off, the honey stays for the second cut.
        if (GetFill(ent.Comp) == BeeFrameFill.Wax)
        {
            ent.Comp.Uncapped = true;
            Dirty(ent);
            UpdateFrameAppearance(ent);
            var wax = ent.Comp.WaxPerCappedFrame + ent.Comp.ColonyCapWax;
            ent.Comp.ColonyCapWax = 0;
            var waxEnt = SpawnNextToOrDrop(ent.Comp.WaxPrototype, ent);
            if (TryComp<StackComponent>(waxEnt, out var waxStack))
                _stack.SetCount((waxEnt, waxStack), wax);
            _popup.PopupEntity(Loc.GetString("beekeeping-frame-cut-caps", ("wax", wax)), ent, args.User);
            UpdateFrameHive(ent);
            return;
        }

        var combs = HarvestCombs(ent);
        _popup.PopupEntity(Loc.GetString("beekeeping-frame-cut-combs", ("combs", combs)), ent, args.User);
    }

    /// <summary>
    /// Takes the honey from an open frame. Round the accumulated fraction once per harvest.
    /// </summary>
    public int HarvestCombs(Entity<BeeFrameComponent> frame)
    {
        if (GetFill(frame.Comp) != BeeFrameFill.Honey)
            return 0;

        var exact = Math.Max(0f, frame.Comp.Combs + frame.Comp.YieldBonus);
        var whole = (int) exact;
        var count = Math.Max(1, whole + (_random.Prob(exact - whole) ? 1 : 0));
        DropCombs(frame, count);
        Dirty(frame);
        UpdateFrameAppearance(frame);
        UpdateFrameHive(frame);
        return count;
    }

    /// <summary>
    /// Consume the harvest before spawning anything. Each stack stores a single comb's dose, even if a
    /// high-yield harvest spans several stacks. Breaking a frame only salvages its underlying combs.
    /// </summary>
    private void DropCombs(Entity<BeeFrameComponent> frame, int count)
    {
        var payload = frame.Comp.Payload;
        frame.Comp.Combs = 0;
        frame.Comp.Uncapped = false;
        frame.Comp.ColonyCapWax = 0;
        frame.Comp.YieldBonus = 0f;
        frame.Comp.Payload = new Solution();

        var dose = payload.Volume > 0 ? payload.SplitSolution(payload.Volume / count) : null;
        while (count > 0)
        {
            var comb = SpawnNextToOrDrop(frame.Comp.CombPrototype, frame);
            if (!TryComp<StackComponent>(comb, out var stack))
                return;

            var size = Math.Min(count, Math.Max(1, _stack.GetMaxCount(stack)));
            _stack.SetCount((comb, stack), size);
            count -= size;
            if (dose != null && Solutions.TryGetSolution(comb, frame.Comp.CombSolution, out var solution, out _))
                Solutions.TryAddSolution(solution.Value, count > 0 ? dose.Clone() : dose);
        }
    }

    /// <summary>
    /// A frame broken or taken apart with a crowbar leaves its combs behind. Deleting it any other way (a map going
    /// away, an admin) gives nothing.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnFrameDestroyed(Entity<BeeFrameComponent> ent, ref DestructionEventArgs args)
    {
        var combs = ent.Comp.Combs;
        if (combs <= 0)
            return;

        DropCombs(ent, combs);
    }
}
