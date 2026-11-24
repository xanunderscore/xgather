namespace xgather.Tasks.Gather;

public class ManyItem : GatherBase
{
    public readonly Dictionary<uint, uint> Items = [];
    public readonly Dictionary<uint, uint> DiademItems = [];

    public ManyItem(Dictionary<uint, uint> items, bool preFilterItems = true)
    {
        foreach (var (id, quant) in items)
        {
            var bases = Svc.Items.GetGatherPointGroupsForItem(id);

            if (preFilterItems && (quant == 0 || bases.Count == 0))
                continue;

            if (bases.Any(b => b.Zone == 939))
                DiademItems.Add(id, quant);
            else
                Items.Add(id, quant);
        }
    }

    protected override async Task Execute()
    {
        await RunSubtask(new Diadem(DiademItems));
        foreach (var (itemId, quantity) in Items)
            await RunSubtask(new OneItem(itemId, quantity));
    }
}
