using System.Reflection;
using System.Text.Json;

namespace xgather.GameData;

public static class Other
{
    static Other()
    {
        var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("xgather.resources.islandObjects.json");
        if (resource == null)
        {
            Svc.Log.Error("Unable to load islandObjects resource, island objects will not be gathered");
            IslandObjects = [];
            return;
        }

        IslandObjects = JsonSerializer.Deserialize<Dictionary<uint, IslandGatherPoint>>(resource)!;
    }

    public static readonly (uint NameId, int[] Items)[] IslandNodeMaterials = [
        (0x1EB7F3, [35]), // Lightly Gnawed Pumpkin -> seeds
        (0x1EB7F4, [33]), // Partially Consumed Cabbage -> seeds
        (0x1EB7F5, [2, 9, 67]), // Tualong Tree -> branch, log, resin
        (0x1EB7F6, [0, 10, 68]), // Palm Tree -> palm leaf, palm log, coconut
        (0x1EB7F7, [1, 11, 69]), // Island Apple Tree -> vine, apple, beehive chip
        (0x1EB7F8, [9, 12, 70]), // Mahogany Tree -> sap, log, wood opal
        (0x1EB7F9, [3, 13, 80]), // Bluish Rock -> stone, copper ore, mythril ore
        (0x1EB7FA, [3, 14, 79]), // Smooth White Rock -> stone, limestone, marble
        (0x1EB7FB, [3, 15]), // Crystal-banded Rock -> stone, salt
        (0x1EB7FC, [8, 19]), // Mound of Dirt -> sand, clay
        (0x1EB7FD, [7, 32]), // Wild Popoto -> islewort, popoto
        (0x1EB7FE, [7, 40]), // Wild Parsnip -> islewort, parsnip
        (0x1EB7FF, [8, 20]), // Submerged Sand -> sand, tinsand
        (0x1EB800, [11, 16]), // Sugarcane -> vine, sugarcane
        (0x1EB801, [7, 17]), // Cotton Plant -> islewort, cotton
        (0x1EB802, [7, 18]), // Agave Plant -> islewort, hemp
        (0x1EB803, [4, 24]), // Large Shell -> clam, islefish
        (0x1EB804, [5, 25]), // Seaweed Tangle -> laver, squid
        (0x1EB805, [6, 26]), // Coral Formation -> coral, jellyfish
        (0x1EB806, [3, 21, 92]), // Rough Black Rock -> stone, iron ore, durium sand
        (0x1EB807, [3, 22]), // Quartz Formation -> stone, quartz
        (0x1EB808, [3, 23]), // Speckled Rock -> stone, leucogranite
        (0x1EB874, [71]), // Multicolored Isleblooms
        (0x1EB8BF, [78]), // Glowing Fungus -> glimshroom
        (0x1EB8C0, [3, 76, 77]), // Composite Rock -> stone, coal, shale
        (0x1EB8C1, [3, 81, 82]), // Stalagmite -> stone, water, spectrine
        (0x1EB953, [3, 93, 94]), // Yellowish Rock -> stone, yellow copper, gold
        (0x1EB954, [95, 96]), // Island Crystal Cluster -> hawk's eye sand, crystal formation
    ];

    public static readonly Dictionary<uint, IslandGatherPoint> IslandObjects;

    public static readonly List<(uint BaseId, string Name, List<uint> BonusItems)> DiademLoops = [
        (0x836C, "Mineral Deposit", [32013, 32022, 32032, 32042, 29941, 31313]),
        (0x8374, "Mineral Deposit", [32008, 32023, 32033, 32044, 29942, 31314]),
        (0x837C, "Mineral Deposit", [32014, 32024, 32034, 32043, 29943, 31315]),
        (0x8384, "Rocky Outcrop", [32007, 32020, 32030, 32040, 29939, 31311]),
        (0x838C, "Rocky Outcrop", [32012, 32021, 32031, 32041, 29940, 31312]),
        (0x8394, "Mineral Deposit", [32013, 32022, 32032, 32042, 29941, 31313]),
        (0x839C, "Rocky Outcrop", [32013, 32022, 32032, 32042, 29941, 31313]),
        (0x83A4, "Rocky Outcrop", [32012, 32021, 32031, 32041, 29940, 31312]),
        (0x83AC, "Mineral Deposit", [32007, 32020, 32030, 32040, 29939, 31311]),
        (0x83B4, "Mineral Deposit", [32014, 32024, 32034, 32043, 29943, 31315]),
        (0x83BC, "Mineral Deposit", [32008, 32023, 32033, 32044, 29942, 31314]),
        (0x83C4, "Rocky Outcrop", [32007, 32020, 32030, 32040, 29939, 31311]),
        (0x83CC, "Lush Vegetation Patch", [32011, 32019, 32028, 32039, 29938, 31310]),
        (0x83D4, "Lush Vegetation Patch", [32005, 32015, 32026, 32035, 29934, 31306]),
        (0x83DC, "Lush Vegetation Patch", [32009, 32016, 32025, 32036, 29935, 31307]),
        (0x83E4, "Mature Tree", [32006, 32017, 32027, 32037, 29936, 31308]),
        (0x83EC, "Mature Tree", [32010, 32018, 32029, 32038, 29937, 31309]),
        (0x83F4, "Lush Vegetation Patch", [32009, 32015, 32025, 32036, 29935, 31307]),
        (0x83FC, "Mature Tree", [32011, 32019, 32028, 32039, 29938, 31310]),
        (0x8404, "Mature Tree", [32010, 32018, 32029, 32038, 29937, 31309]),
        (0x840C, "Lush Vegetation Patch", [32006, 32017, 32027, 32037, 29936, 31308]),
        (0x8414, "Lush Vegetation Patch", [32009, 32016, 32025, 32036, 29935, 31307]),
        (0x841C, "Lush Vegetation Patch", [32005, 32015, 32026, 32035, 29934, 31306]),
        (0x8424, "Mature Tree", [32011, 32019, 32028, 32039, 29938, 31310]),
    ];

    public static readonly Dictionary<byte, List<uint>> WeatherItems = new()
    {
        // flare
        [133] = [29946, 31318, 32047],
        // dust
        [134] = [29945, 31317, 32046],
        // levin
        [135] = [29947, 31319, 32048],
        // tempest
        [136] = [29944, 31316, 32045]
    };
}
