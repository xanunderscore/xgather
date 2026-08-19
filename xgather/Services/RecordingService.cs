using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.Hosting;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using xgather.GameData;
namespace xgather.Services;

public class RecordingService(IFramework framework, IObjectTable objectTable, ItemDatabase itemDatabase) : IHostedService
{
    public bool Enabled = false;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        framework.Update += Tick;
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken cancellationToken)
    {
        framework.Update -= Tick;
        return Task.CompletedTask;
    }
    
    private void Tick(IFramework framework1)
    {
        if (Enabled)
            foreach(var obj in objectTable.Where(x => x.ObjectKind == ObjectKind.GatheringPoint))
                itemDatabase.RecordPosition(obj);
    }
}
