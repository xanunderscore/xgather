using Dalamud.Bindings.ImGui;
using Lumina.Extensions;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using xgather.GameData;

namespace xgather.Tasks.Gather;

public class ManyItem : GatherBase
{
    public readonly Dictionary<uint, uint> Items = [];
    public readonly Dictionary<uint, uint> DiademItems = [];

    private static readonly Dictionary<string, uint[]> DiademLoops = new()
    {
        ["Botany CCW 1"] = [
            0x83FC, 0x83FD, 0x83FE, 0x83FF, 0x8400, 0x8401, 0x8402, 0x8403,
        ],
        ["Botany CCW 2"] = [
            0x8404, 0x8405, 0x8406, 0x8407, 0x8408, 0x8409, 0x840A, 0x840B,
        ],
        ["Botany CCW 3"] = [
            0x840C, 0x840D, 0x840E, 0x840F, 0x8410, 0x8411, 0x8412, 0x8413
        ],
        ["Botany CCW 4"] = [
            0x8414
        ],
        ["Botany CW ??? 1"] = [0x83D4],
        ["Botany CW ??? 2"] = [0x83DC],
        ["Botany CW ??? 3"] = [0x83E4],
    };

    public ManyItem(Dictionary<uint, uint> items, bool preFilterItems = true)
    {
        foreach (var (id, quant) in items)
        {
            IReadOnlyList<GatheringPointBase> bases;

            if (preFilterItems)
            {
                if (quant == 0 || (bases = Svc.ItemDB.GetGatherPointGroupsForItem(id)).Count == 0)
                    continue;
            }
            else
                bases = Svc.ItemDB.GetGatherPointGroupsForItem(id);

            if (bases.Any(b => b.Zone == 939))
                DiademItems.Add(id, quant);
            else
                Items.Add(id, quant);
        }
    }

    protected override async Task Execute()
    {
        while (true)
        {
            await NextFrame(100);
        }

        foreach (var (itemId, quantity) in Items)
            await RunSubtask(new OneItem(itemId, quantity));
    }

    public override void DrawDebug()
    {
        var map = Svc.TextureProvider.GetFromGame("ui/map/a2fx/00/a2fx00_m.tex");
        if (map == null)
            return;

        var kn = Svc.ItemLocations.KnownNodes.ToList();

        if (map.TryGetWrap(out var wrap, out var exc))
        {
            if (exc != null)
            {
                Svc.Log.Error(exc, "error fetching wrap");
                return;
            }

            var cursor = ImGui.GetCursorScreenPos();
            var dl = ImGui.GetWindowDrawList();

            ImGui.Image(wrap.Handle, new(1200, 1200));

            foreach (var bases in Svc.ItemDB.Groups.Values.Where(g => g.Zone == 939).SelectMany(g => g.Nodes))
            {
                var k = kn.FirstOrNull(k => k.Key.StartsWith($"0x{bases:X}"));
                if (k is { Value.Node: var pos })
                {
                    var sp = cursor + OccultTreasure.GetMapScreenPos(pos, 1200);
                    var disp = sp + new System.Numerics.Vector2(20, -20);
                    dl.AddLine(sp, disp, 0xFFFF0000);
                    dl.AddText(disp, 0xFF000000, bases.ToString("X"));
                }
            }
        }
    }
}
