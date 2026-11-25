using Dalamud.Plugin;
using System.IO;
using System.Text.Json;

namespace xgather.GameData;

internal class ItemDatabaseManager
{
    private readonly IDalamudPluginInterface _plugin;
    private readonly string _gameVersion = File.ReadAllText("ffxivgame.ver");

    private readonly string ItemsFile;
    private readonly string PositionsFile;

    public ItemDatabaseManager(IDalamudPluginInterface pluginInterface)
    {
        _plugin = pluginInterface;

        ItemsFile = Path.Join(_plugin.ConfigDirectory.FullName, $"items.{_gameVersion}.json");
        PositionsFile = Path.Join(_plugin.ConfigDirectory.FullName, $"map.{_gameVersion}.json");
    }

    public ItemDatabase Open()
    {
        var db = new ItemDatabase();
        try
        {
            db.ReadItems(new(ItemsFile));
        }
        catch (FileNotFoundException)
        {
            db.FillFromGameData();
        }
        catch (JsonException ex)
        {
            Svc.Log.Warning(ex, "Unable to read item database, starting over");
            db.FillFromGameData();
        }

        try
        {
            db.ReadPositions(new(PositionsFile));
        }
        catch (FileNotFoundException) { }
        catch (JsonException ex)
        {
            Svc.Log.Warning(ex, "Unable to read positions database");
        }

        db.Initialize();
        return db;
    }

    public void Save(ItemDatabase db)
    {
        db.SaveItems(new(ItemsFile));
        db.SavePositions(new(PositionsFile));
    }
}
