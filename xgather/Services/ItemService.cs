using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using xgather.Utils;
using BaseId = uint;
using DataId = uint;
using ItemId = uint;
namespace xgather.Services;

public record NodeLocation(DataId DataId, Vector3 Node, Vector3? Floor = null);

public record IslandGatherPoint(uint NameId, string Name, uint LayoutId, Vector3 Position);

public record GatheringPointBase(
    uint Row,
    uint Zone,
    string Label,
    List<uint> Nodes,
    List<uint> Items,
    GatherClass Class,
    Vector2 WorldPos,
    float Radius,
    bool IsValid
)
{
    public bool ContainsPoint(Vector2 point) => (point - WorldPos).LengthSquared() < Radius * Radius * 1.1f;
}

public record ItemDatabase
{
    public readonly Dictionary<BaseId, GatheringPointBase> Groups = [];
    public readonly Dictionary<ItemId, HashSet<BaseId>> ItemIdGroupLookup = [];
    public readonly Dictionary<string, NodeLocation> KnownNodes = [];

    [JsonIgnore]
    public readonly Dictionary<uint, List<IslandGatherPoint>> IslandNodesByNameId = [];
    [JsonIgnore]
    public readonly Dictionary<uint, IslandGatherPoint> IslandNodesByLayoutId = [];
}

public class ItemService(IDataManager dataManager, IDalamudPluginInterface dalamudPluginInterface, IPluginLog pluginLog) : IHostedService
{
    public ItemDatabase ItemDatabase { get; private set; } = null!;

    public readonly string GameVersion = dataManager.GameData.Repositories["ffxiv"].Version;

    public void RecordObject(IGameObject obj)
    {
        var px = (int)obj.Position.X;
        var py = (int)obj.Position.Y;
        var pz = (int)obj.Position.Z;
        var key = $"0x{obj.BaseId:X4} {px} {py} {pz}";
        ItemDatabase.KnownNodes.TryAdd(key, new(obj.BaseId, obj.Position));
    }

    public IEnumerable<GatheringPointBase> GetGatherPointGroupsForItem(uint itemId)
    {
        if (ItemDatabase.ItemIdGroupLookup.TryGetValue(itemId, out var groups))
        {
            foreach (var ix in groups)
            {
                var grp = ItemDatabase.Groups[ix];
                if (grp.IsValid)
                    yield return grp;
                else
                    pluginLog.Debug($"skipping invalid group {grp.Row}");
            }
        }
    }

    public IEnumerable<(uint ItemId, List<GatheringPointBase> Groups)> EnumerateItems()
    {
        foreach (var (i, b) in ItemDatabase.ItemIdGroupLookup)
            yield return (i, b.Select(b => ItemDatabase.Groups[b]).Where(g => g.IsValid).ToList());
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var databaseFile = GetDatabaseFile();

        try
        {
            ItemDatabase = Json.Deserialize<ItemDatabase>(databaseFile);
        }
        catch (FileNotFoundException)
        {
            ItemDatabase = new ItemDatabase();
            FillFromGameData(ItemDatabase);
            Save();
        }
        InitializeDatabase(ItemDatabase);

        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Save();
        
        return Task.CompletedTask;
    }

    public void Save()
    {
        Json.Serialize(GetDatabaseFile(), ItemDatabase);
    }

    private string GetDatabaseFile()
    {
        if (!dalamudPluginInterface.ConfigDirectory.Exists)
            dalamudPluginInterface.ConfigDirectory.Create();

        return Path.Join(dalamudPluginInterface.ConfigDirectory.FullName, $"items.{GameVersion}.json");
    }

    private void FillFromGameData(ItemDatabase db)
    {
        db.Groups.Clear();
        db.ItemIdGroupLookup.Clear();
        
        var allPoints = dataManager.GetExcelSheet<Lumina.Excel.Sheets.GatheringPoint>();
        var baseSheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.GatheringPointBase>();
        var exportedSheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.ExportedGatheringPoint>();
        
        foreach (var group in allPoints.GroupBy(gp => gp.GatheringPointBase.RowId))
        {
            // empty rows
            if (group.Key == 0)
                continue;

            var groupLumina = baseSheet.GetRow(group.Key);

            var tt = group.First().TerritoryType;

            var exportedGroup = exportedSheet.GetRowOrDefault(group.Key);

            var realItemIds = new List<uint>();

            foreach (var item in groupLumina.Item)
            {
                if (item.RowId == 0)
                    continue;

                if (item.TryGetValue<Lumina.Excel.Sheets.GatheringItem>(out var g))
                    realItemIds.Add(g.Item.RowId);
                else if (item.TryGetValue<Lumina.Excel.Sheets.SpearfishingItem>(out var s))
                    realItemIds.Add(s.Item.RowId);
                else
                    pluginLog.Warning($"group {group.Key}: can't find a real item corresponding with {s.Item.RowId}");
            }

            foreach (var item in realItemIds)
            {
                db.ItemIdGroupLookup.TryAdd(item, []);
                db.ItemIdGroupLookup[item].Add(group.Key);
            }

            var gatherTypeStr = groupLumina.GatheringType.RowId is 4 or 5 ? "Spearfishing" : groupLumina.GatheringType.Value.Name;

            var placeName = tt.Value.PlaceName.Value.Name;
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
                exportedGroup != null && !placeName.IsEmpty
            );

            db.Groups.Add(group.Key, groupBase);
        }
    }

    private void InitializeDatabase(ItemDatabase db)
    {
        var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("xgather.resources.islandObjects.json");
        if (resource == null)
        {
            pluginLog.Error("Unable to load islandObjects resource, island objects will not be gathered");
            return;
        }

        var points = Json.Deserialize<Dictionary<uint, IslandGatherPoint>>(resource);

        foreach (var (k, v) in points)
        {
            db.IslandNodesByLayoutId[k] = v;
            db.IslandNodesByNameId.TryAdd(v.NameId, []);
            db.IslandNodesByNameId[v.NameId].Add(v);
        }
    }
}
