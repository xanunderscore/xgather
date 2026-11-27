using Dalamud.Game.ClientState.Objects.Types;
using System.IO;
using System.Text.Json;
using xgather.Utils;

namespace xgather.GameData;

public class ItemDatabase
{
    public IReadOnlyDictionary<GroupId, GatheringPointBase> Groups => _groups;

    private Dictionary<GroupId, GatheringPointBase> _groups = [];
    private Dictionary<BaseId, Dictionary<NodeKey, Vector3?>> _positions = [];

    public readonly Dictionary<ItemId, HashSet<GroupId>> ItemIdGroupLookup = [];
    public readonly Dictionary<NameId, List<IslandGatherPoint>> IslandNodesByNameId = [];
    public readonly Dictionary<LayoutId, IslandGatherPoint> IslandNodesByLayoutId = [];

    public static IEnumerable<uint> GetIslandNodesForMaterial(int materialId) => Other.IslandNodeMaterials.Where(m => m.Items.Contains(materialId)).Select(n => n.NameId);

    public IReadOnlyList<GatheringPointBase> GetGatherPointGroupsForItem(uint itemId)
    {
        if (ItemIdGroupLookup.TryGetValue(itemId, out var groups))
            return [.. groups.Select(g => Groups[g]).Where(g => g.IsValid)];

        return [];
    }

    public IEnumerable<(ItemId ItemId, List<GatheringPointBase> Groups)> EnumerateItems()
    {
        foreach (var (i, b) in ItemIdGroupLookup)
        {
            yield return (i, b.Select(b => Groups[b]).Where(g => g.IsValid).ToList());
        }
    }

    public void FillFromGameData()
    {
        _groups.Clear();
        FillNodesFromGameData();
    }

    private void FillNodesFromGameData()
    {
        var allPoints = Svc.ExcelSheet<Lumina.Excel.Sheets.GatheringPoint>();
        foreach (var group in allPoints.GroupBy(gp => gp.GatheringPointBase.RowId))
        {
            var isValid = true;

            // empty rows
            if (group.Key == 0)
                continue;

            var groupLumina = Svc.ExcelRow<Lumina.Excel.Sheets.GatheringPointBase>(group.Key);

            var tt = group.First().TerritoryType;

            // legacy diadem zones; no longer accessible
            if (tt.RowId is 901 or 929)
                isValid = false;

            var exportedGroup = Svc.ExcelRowMaybe<Lumina.Excel.Sheets.ExportedGatheringPoint>(group.Key);
            isValid &= exportedGroup != null;

            var realItemIds = new List<ItemId>();

            foreach (var item in groupLumina.Item)
            {
                if (item.RowId == 0)
                    continue;

                if (item.TryGetValue<Lumina.Excel.Sheets.GatheringItem>(out var g))
                    realItemIds.Add(g.Item.RowId);
                else if (item.TryGetValue<Lumina.Excel.Sheets.SpearfishingItem>(out var s))
                    realItemIds.Add(s.Item.RowId);
                else
                    Svc.Log.Warning($"group {group.Key}: can't find a real item corresponding with {s.Item.RowId}");
            }

            var gatherTypeStr = groupLumina.GatheringType.RowId is 4 or 5 ? "Spearfishing" : groupLumina.GatheringType.Value.Name;

            var placeName = tt.Value.PlaceName.Value.Name;
            isValid &= !placeName.IsEmpty;
            var placeNice = placeName.IsEmpty
                ? $"<invalid {tt.RowId}>"
                : placeName.ToString();

            var groupBase = new GatheringPointBase(
                group.Key,
                tt.RowId,
                $"Level {groupLumina.GatheringLevel} {gatherTypeStr} @ {placeNice}",
                [.. group.Select(g => g.RowId)],
                realItemIds,
                groupLumina.GetRequiredClass(),
                new(exportedGroup?.X ?? 0, exportedGroup?.Y ?? 0),
                exportedGroup?.Radius ?? 0,
                isValid
            );

            _groups.Add(group.Key, groupBase);
        }
    }

    public void Initialize()
    {
        IslandNodesByLayoutId.Clear();
        IslandNodesByNameId.Clear();
        ItemIdGroupLookup.Clear();

        foreach (var (k, v) in Other.IslandObjects)
        {
            IslandNodesByLayoutId[k] = v;
            IslandNodesByNameId.TryAdd(v.NameId, []);
            IslandNodesByNameId[v.NameId].Add(v);
        }

        foreach (var (k, v) in Groups)
        {
            foreach (var item in v.Items)
            {
                ItemIdGroupLookup.TryAdd(item, []);
                ItemIdGroupLookup[item].Add(k);
            }
        }
    }

    public bool LookupPosition(uint baseId, out List<NodePosition> positions)
    {
        positions = [];

        if (_positions.TryGetValue(baseId, out var values))
        {
            positions.AddRange(values.Select(v => new NodePosition(new(v.Key.X, v.Key.Y, v.Key.Z), v.Value)));
            return values.Count > 0;
        }

        return false;
    }

    public bool LookupPosition(IGameObject obj, out Vector3 floorPos)
    {
        floorPos = default;

        if (_positions.TryGetValue(obj.BaseId, out var values))
        {
            if (values.TryGetValue(new NodeKey(obj.BaseId, obj.Position), out var res) && res.HasValue)
            {
                floorPos = res.Value;
                return true;
            }
        }

        return false;
    }

    public void Record(IGameObject obj)
    {
        if (!_positions.TryGetValue(obj.BaseId, out var set))
            set = _positions[obj.BaseId] = [];

        if (set.TryAdd(new(obj.BaseId, obj.Position), null))
            Svc.Log.Debug($"Found {obj.BaseId:X} at {Util.ShowV3(obj.Position)}");
    }

    public void Record(IGameObject obj, Vector3 floorPos, bool force = false)
    {
        Record(obj);

        if (force)
            _positions[obj.BaseId][new(obj.BaseId, obj.Position)] = floorPos;
        else
            _positions[obj.BaseId][new(obj.BaseId, obj.Position)] ??= floorPos;

        Svc.Save(this);
    }

    public void Forget(IGameObject obj)
    {
        if (_positions.TryGetValue(obj.BaseId, out var set))
            set.Remove(new(obj.BaseId, obj.Position));
    }

    public void ClearFloor(IGameObject obj)
    {
        if (_positions.TryGetValue(obj.BaseId, out var values))
            values.Remove(new NodeKey(obj.BaseId, obj.Position));
    }

    internal void ReadItems(FileInfo file)
    {
        using var stream = file.OpenRead();
        _groups = JsonSerializer.Deserialize<Dictionary<GroupId, GatheringPointBase>>(stream, Plugin.JsonOpts) ?? throw new ArgumentException("Unable to deserialize groups");
    }

    internal void ReadPositions(FileInfo file)
    {
        using var stream = file.OpenRead();
        _positions = JsonSerializer.Deserialize<Dictionary<BaseId, Dictionary<NodeKey, Vector3?>>>(stream, Plugin.JsonOpts) ?? throw new ArgumentException("Unable to deserialize positions");
    }

    internal void SaveItems(FileInfo file)
    {
        using var stream = File.Create(file.FullName);
        JsonSerializer.Serialize(stream, Groups, Plugin.JsonOpts);
    }

    internal void SavePositions(FileInfo file)
    {
        using var stream = File.Create(file.FullName);
        JsonSerializer.Serialize(stream, _positions, Plugin.JsonOpts);
    }
}
