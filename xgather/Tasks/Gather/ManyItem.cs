using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using xgather.GameData;

namespace xgather.Tasks.Gather;

public class ManyItem : GatherBase
{
    public readonly Dictionary<uint, uint> Items = [];
    public readonly Dictionary<uint, uint> DiademItems = [];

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
        foreach (var (itemId, quantity) in Items)
            await RunSubtask(new OneItem(itemId, quantity));
    }
}
