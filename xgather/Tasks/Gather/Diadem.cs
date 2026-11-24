using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using System.Data;
using xgather.GameData;
using xgather.Utils;

namespace xgather.Tasks.Gather;

public class Diadem : GatherBase
{
    private readonly SortedSet<(uint Quantity, uint ItemId)> Items = [];

    public Diadem(Dictionary<uint, uint> items)
    {
        foreach (var (k, v) in items)
            Items.Add((v, k));

        Svc.Chat.LogMessage += OnLogMessage;
    }

    public override void OnExit()
    {
        Svc.Chat.LogMessage -= OnLogMessage;
    }

    private void OnLogMessage(ILogMessage message)
    {
        if (message.LogMessageId == 1054)
        {
            var itemId = message.Parameters[0].UIntValue;
            var quantity = message.Parameters[1].UIntValue;
            if (Items.FirstOrNull(i => i.ItemId == itemId) is { } pair)
            {
                Items.RemoveWhere(i => i.ItemId == itemId);
                if (pair.Quantity > quantity)
                    Items.Add((pair.Quantity - quantity, pair.ItemId));
            }
        }
    }

    private int _index = -1;
    private (uint Quant, uint Item) _selected;

    private uint LastLoopBase;
    private uint LastInteractedPoint;

    protected override async Task Execute()
    {
        if (Items.Count == 0)
            return;

        await TeleportToDiadem();

        while (true)
        {
            await MassMurder();

            _selected = Items.Max;
            _index = Other.DiademLoops.FindIndex(l => l.BonusItems.Contains(_selected.Item));
            ErrorIf(_index < 0, $"No loop found containing {Util.ItemName(_selected.Item)}");

            await ChangeClass(_index < 12 ? GatherClass.MIN : GatherClass.BTN);

            var loop = Other.DiademLoops[_index];

            var point = await LookForMatchingNode(await FindNextNodeId(loop.BaseId));

            await MoveToPointInThisZone(point.Position);

            LastInteractedPoint = point.BaseId;
            LastLoopBase = loop.BaseId;

            Util.InteractWithObject(point);
            Svc.Items.Record(point);

            await DoGather();
            await WaitWhile(() => Svc.Condition[ConditionFlag.Unknown85], "...");
        }
    }

    private async Task DoGather()
    {
        await WaitWhile(() => !Util.IsGatheringAddonReady(), "GatherStart");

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
        return bestItem?.ItemId ?? itemIds[0];
    }

    private async Task<uint[]> FindNextNodeId(uint baseIdLoopStart)
    {
        if (LastInteractedPoint == 0 || (LastLoopBase != 0 && LastLoopBase != baseIdLoopStart))
        {
            Svc.Log.Debug($"searching for {baseIdLoopStart:X} <=> {baseIdLoopStart + 7:X}");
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
                Svc.Log.Debug($"found despawned node {despawned.BaseId:X}, moving on");
                return await LookForMatchingNode([.. ids.Except([despawned.BaseId])]);
        }

        if (Svc.Items.Positions.TryGetValue(ids[0], out var locations) && locations.Count > 0)
        {
            await MoveTo(locations.First().Node, 30, true, true);

            switch (search())
            {
                case { IsTargetable: true } obj:
                    return obj;
                case { IsTargetable: false } despawned:
                    Svc.Log.Debug($"found despawned node {despawned.BaseId:X}, moving on");
                    return await LookForMatchingNode([.. ids.Except([despawned.BaseId])]);
            }
        }

        return await LookForMatchingNode(ids[1..]);
    }

    private async Task MassMurder()
    {
        unsafe
        {
            var lbk = LimitBreakController.Instance();
            if (lbk->CurrentUnits < lbk->BarUnits)
                return;
        }

        Svc.Log.Debug($"We should kill something");
    }

    public override void DrawDebug()
    {
        if (_selected.Item == 0)
            return;

        ImGui.Text($"Next: gathering x{_selected.Quant} {Util.ItemName(_selected.Item)}");
        var @base = Other.DiademLoops[_index].BaseId;
        ImGui.Text($"Best nodes: {@base:X} -> {@base + 7:X}");
    }
}
