using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using System.Data;
using xgather.GameData;
using xgather.Utils;

namespace xgather.Tasks.Gather;

public class Diadem : GatherBase
{
    private readonly SortedSet<(uint Quantity, uint ItemId)> Items = [];
    private readonly Dictionary<byte, SortedSet<(uint Quantity, uint ItemId)>> WeatherItems = [];

    // note that umbral gathering nodes are the only ones with Type = 8 in GatheringPoint sheet!
    private DateTime NextWeather;
    private bool _thisWeatherNodeExpired;

    public Diadem(Dictionary<uint, uint> items)
    {
        foreach (var (k, v) in items)
        {
            if (Other.WeatherItems.FirstOrNull(v => v.Value.Contains(k)) is { } kv)
            {
                WeatherItems.TryAdd(kv.Key, []);
                WeatherItems[kv.Key].Add((v, k));
            }
            else
                Items.Add((v, k));
        }

        Svc.Chat.LogMessage += OnLogMessage;
        Plugin.OnWeatherChange += OnWeatherChange;
    }

    public override void OnExit()
    {
        Svc.Chat.LogMessage -= OnLogMessage;
        Plugin.OnWeatherChange -= OnWeatherChange;
    }

    private void OnWeatherChange(object? sender, WeatherChangedArgs args)
    {
        Log($"Weather changed from {args.OldWeather} to {args.NewWeather}");
        _thisWeatherNodeExpired = false;
        NextWeather = DateTime.Now.AddMinutes(10).AddSeconds(8);
    }

    private void OnLogMessage(ILogMessage message)
    {
        if (message.LogMessageId == 1054)
            AcquireItem(message.Parameters[0].UIntValue, message.Parameters[1].UIntValue);
    }

    private void AcquireItem(uint itemId, uint quantity)
    {
        foreach (var itemSet in WeatherItems.Values.Concat([Items]))
        {
            if (itemSet.FirstOrNull(i => i.ItemId == itemId) is { } pair)
            {
                itemSet.RemoveWhere(i => i.ItemId == itemId);
                if (pair.Quantity > quantity)
                    itemSet.Add((pair.Quantity - quantity, pair.ItemId));
            }
        }
    }

    private uint LastLoopBase;
    private uint LastInteractedPoint;

    protected ((uint Quantity, uint ItemId), bool Weather) GetBestItem()
    {
        byte wt;
        unsafe
        {
            wt = WeatherManager.Instance()->GetCurrentWeather();
        }

        if (WeatherItems.TryGetValue(wt, out var set) && !_thisWeatherNodeExpired)
            return (set.Max, true);

        return (Items.Max, false);
    }

    private bool NeedItems() => Items.Count > 0 || WeatherItems.Values.Any(v => v.Count > 0);

    protected override async Task Execute()
    {
        while (NeedItems())
        {
            await TeleportToDiadem();
            await Chug();
            await MassMurder();

            var ((_, item), weather) = GetBestItem();

            if (weather)
                await GatherTimed(item);
            else if (item == 0)
                using (BeginScope("WeatherWait"))
                    await Task.Delay(30_000, CancelToken);
            else
                await GatherNormal(item);
        }
    }

    private async Task GatherNormal(uint item)
    {
        var index = Other.DiademLoops.FindIndex(l => l.BonusItems.Contains(item));
        ErrorIf(index < 0, $"No loop found containing {Util.ItemName(item)}");

        await ChangeClass(index < 12 ? GatherClass.MIN : GatherClass.BTN);

        var loop = Other.DiademLoops[index];

        var point = await LookForMatchingNode(await FindNextNodeId(loop.BaseId));

        await MoveToObject(point);

        LastInteractedPoint = point.BaseId;
        LastLoopBase = loop.BaseId;

        Util.InteractWithObject(point);
        Svc.Items.Record(point, Svc.Player!.Position);

        await DoGather();
        await WaitWhile(() => Svc.Condition[ConditionFlag.Unknown85], "...");
    }

    private async Task GatherTimed(uint itemId)
    {
        using var _ = BeginScope("GatherTimed");

        var kl = Svc.Items.GetGatherPointGroupsForItem(itemId);
        ErrorIf(kl.Count == 0, $"No gather points for {itemId}");

        using (BeginScope("WaitSpawn"))
        {
            await ChangeClass(kl[0].Class);

            var start = DateTime.Now;
            while (true)
            {
                unsafe
                {
                    foreach (var g in AgentMap.Instance()->MiniMapGatheringMarkers)
                        if (g.ShouldRender > 0)
                            goto cont;

                    // weather changed while we were waiting
                    if (WeatherManager.Instance()->GetCurrentWeather() == 15)
                        return;
                }

                await NextFrame(10);
            }
        }

    cont:
        // task shouldn't trigger a failure when the node runs out
        // TODO: this actually is a manyitem situation
        await RunSubtask(new OneItem(itemId, 1));

        EventFramework.LeaveCurrentContent(true);

        await WaitUntil(() => Svc.Condition[ConditionFlag.BetweenAreas], "LeaveStart");
        await WaitWhile(Util.PlayerIsBusy, "LeaveFinish");
    }

    private async Task Chug()
    {
        if (Svc.Player is { } p && p.CurrentGp + 400 < p.MaxGp)
        {
            unsafe
            {
                ActionManager.Instance()->UseAction(ActionType.Item, 12669, p.EntityId, 0xFFFFu);
            }
            await WaitWhile(Util.PlayerIsBusy, "Cordial");
        }
    }

    private async Task DoGather()
    {
        await WaitUntil(Util.IsGatheringAddonReady, "GatherStart");

        bool bonus;
        unsafe
        {
            bonus = Util.GetAddonGathering()->IntegrityGaugeBar->MaxValue == 10;
        }

        if (bonus)
            await DoTimedGather(GetItemFunc);
        else
            await DoNormalGather(() => GetItemFunc());
    }

    private uint GetItemFunc()
    {
        uint[] itemIds;
        unsafe
        {
            itemIds = Util.GetAddonGathering()->ItemIds.ToArray();
        }

        var bestItem = Items.Where(m => itemIds.Contains(m.ItemId)).OrderByDescending(m => m.Quantity).FirstOrNull();
        return bestItem?.ItemId ?? itemIds.Last(i => i > 0);
    }

    private async Task<uint[]> FindNextNodeId(uint baseIdLoopStart)
    {
        if (LastInteractedPoint == 0 || (LastLoopBase != 0 && LastLoopBase != baseIdLoopStart))
        {
            Log($"searching for {baseIdLoopStart:X} <=> {baseIdLoopStart + 7:X}");
            return [.. Enumerable.Range((int)baseIdLoopStart, 8).Select(a => (uint)a)];
        }

        var nextPoint = LastInteractedPoint + 1;
        if (Other.DiademLoops.Any(b => b.BaseId == nextPoint))
            nextPoint -= 8;

        return [nextPoint];
    }

    private async Task<IGameObject> LookForMatchingNode(uint[] ids)
    {
        ErrorIf(ids.Length == 0, "No nodes :(");

        IGameObject? search() => Svc.ObjectTable.Where(t => ids.Contains(t.BaseId)).MaxBy(t => t.IsTargetable);

        switch (search())
        {
            case { IsTargetable: true } obj:
                return obj;
            case { IsTargetable: false } despawned:
                Log($"found despawned node {despawned.BaseId:X}, moving on");
                return await LookForMatchingNode([.. ids.Except([despawned.BaseId])]);
        }

        if (Svc.Items.LookupPosition(ids[0], out var locations))
        {
            await MoveTo(locations.First().World, 30, true, true);

            switch (search())
            {
                case { IsTargetable: true } obj:
                    return obj;
                case { IsTargetable: false } despawned:
                    Log($"found despawned node {despawned.BaseId:X}, moving on");
                    return await LookForMatchingNode([.. ids.Except([despawned.BaseId])]);
            }
        }

        return await LookForMatchingNode(ids[1..]);
    }

    private async Task MassMurder(int i = 0)
    {
        ErrorIf(i > 100, "Loop during massmurder");

        unsafe
        {
            var gauge = (AddonHWDAetherGauge*)Util.GetAddonByName("HWDAetherGauge");
            if (gauge == null || !gauge->IsReady || gauge->MaxGaugeValue < 200)
                return;
        }

        var sprite = Svc.ObjectTable.Where(t => t.IsTargetable && !t.IsDead && t.BaseId == 0x2D25).OrderBy(c => c.Position.DistanceFromPlayerXZ()).FirstOrDefault();

        if (sprite == null)
            return;

        await MoveCloseToPoint(sprite.Position, false);

        unsafe
        {
            ActionManager.Instance()->UseAction(ActionType.GeneralAction, 26, sprite.EntityId);
        }

        await WaitWhile(Util.PlayerIsBusy, "Kill");

        await NextFrame(1);
        await MassMurder(i + 1);
    }

    public override void DrawDebug()
    {
        var ((quant, id), _) = GetBestItem();

        if (quant > 0)
            ImGui.Text($"Next: gathering x{quant} {Util.ItemName(id)}");
        else
            ImGui.Text("Waiting...");

        if (NextWeather == default)
            ImGui.Text($"Next weather in ???");
        else
            ImGui.Text($"Next weather in {(NextWeather - DateTime.Now).TotalSeconds:f1}s");
    }
}
