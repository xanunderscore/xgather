using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using Microsoft.Extensions.Hosting;
using System.Threading;
using System.Threading.Tasks;
namespace xgather.Services;

public class AlertService(IChatGui chatGui) : IHostedService
{
    public string LastError { get; private set; } = "";

    public void Success(SeString message)
    {
        chatGui.Print(Wrap(message, 45));
        UIGlobals.PlayChatSoundEffect(1);
    }

    public void Info(SeString message) => chatGui.Print(Wrap(message));

    public void Error(SeString message)
    {
        chatGui.Print(Wrap(message, 17));
        UIGlobals.PlayChatSoundEffect(4);
        LastError = message.TextValue;
    }

    public void Error(string message) => Error((SeString)message);
    
    private static SeString Wrap(SeString msg, ushort iconColor = 12) => new SeString(new UIForegroundPayload(iconColor)).Append(SeIconChar.CrossWorld.ToIconString()).Append(new UIForegroundPayload(0)).Append(" [xgather] ").Append(msg);
    
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
