using DalaMock.Host.Mediator;
using Dalamud.Game.Command;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Lumina.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using xgather.Tasks;
using xgather.Tasks.Gather;
using xgather.UI.Windows;

namespace xgather.Services;

public record OpenWindow(Type WindowType) : MessageBase;
public record ToggleWindow(Type WindowType) : MessageBase;

internal class CommandService(ILogger<DisposableMediatorSubscriberBase> logger, MediatorService mediator, ICommandManager commandManager, AutomationService automation, IDataManager dataManager, IPluginLog pluginLog, AlertService alerts, ItemService itemService) : DisposableMediatorSubscriberBase(logger, mediator), IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        commandManager.AddHandler("/xgather", new CommandInfo(MainCommand) { HelpMessage = "Open plugin" });
        commandManager.AddHandler("/xgatherfish", new CommandInfo(FishCommand) { HelpMessage = "Gather a fish" });

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        commandManager.RemoveHandler("/xgather");
        commandManager.RemoveHandler("/xgatherfish");

        return Task.CompletedTask;
    }

    private void MainCommand(string command, string args)
    {
        switch (args)
        {
            case "":
                MediatorService.Publish(new ToggleWindow(typeof(Overlay)));
                return;
            case "items":
                MediatorService.Publish(new ToggleWindow(typeof(MainWindow)));
                return;
            case "moonfate":
                automation.Start(new MoonFate());
                return;
        }

        var itemQuantity = 999u;
        var quantPattern = @"\s+x(\d+)\s*$";
        var match = Regex.Match(args, quantPattern);
        if (match.Success)
        {
            var ix = match.Index;
            if (!uint.TryParse(match.Groups[1].Value, out itemQuantity))
                throw new ArgumentException("can't parse int");
            args = args[..ix];
        }

        if (FindItemByName(args) is not { } it)
        {
            alerts.Error($"No items found for query {args}");
            return;
        }
        
        pluginLog.Debug($"Identified {it.RowId} for {args}");
        
        DoGatherItem(args, it, itemQuantity);
    }

    private void FishCommand(string command, string args)
    {
        if (args == "")
        {
            alerts.Error($"Usage: /xgatherfish name-of-fish");
            return;
        }

        var fishItem = dataManager.GetExcelSheet<SpearfishingItem>().FirstOrNull(s => s.Item.Value.Name.ToString().Contains(args, StringComparison.InvariantCultureIgnoreCase));
        if (fishItem == null)
        {
            alerts.Error($"No fish found for query {args}");
            return;
        }
        
        DoGatherItem(args, fishItem.Value.Item.Value, 999);
    }

    public Item? FindItemByName(string query) => dataManager.GetExcelSheet<Item>().Select(i => (i, ScoreMatch(i, query))).OrderByDescending(i => i.Item2).FirstOrNull(i => i.Item2 > 0)?.i;

    private static int ScoreMatch(Item i, string query)
    {
        var nameStr = i.Name.ToString();
        var matches = nameStr.Contains(query, StringComparison.InvariantCultureIgnoreCase);

        return matches
                   ? nameStr.Length == query.Length ? 2 : 1
                   : 0;
    }

    private void DoGatherItem(string args, Item it, uint quantity)
    {
        foreach (var _ in itemService.GetGatherPointGroupsForItem(it.RowId))
        {
            var msg = new SeString()
                      .Append("Identified ")
                      .Append(new UIForegroundPayload(1))
                      .Append(new ItemPayload(it.RowId))
                      .Append(it.Name.ToString())
                      .Append(RawPayload.LinkTerminator)
                      .Append(new UIForegroundPayload(0))
                      .Append($" for \"{args}\"");
            alerts.Info(msg);
            automation.Start(new OneItem(it.RowId, quantity));
            MediatorService.Publish(new OpenWindow(typeof(Overlay)));
            return;
        }

        alerts.Error($"No routes found for item {it.Name}");
    }
}
