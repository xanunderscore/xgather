using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Threading.Tasks;

namespace xgather.Tasks.Debug;

internal class TeleportMount(IFramework framework, IPluginLog pluginLog, IDalamudPluginInterface dalamudPluginInterface, IClientState clientState, ICondition conditionFlags, IObjectTable objectTable) : AutoTask(framework, pluginLog, dalamudPluginInterface, clientState, conditionFlags, objectTable)
{
    protected override async Task Execute()
    {
        await TeleportToZone(134, default, force: true);
        await Mount();
    }
}
