using Autofac;
using DalaMock.Host.Hosting;
using DalaMock.Shared.Extensions;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Lumina.Extensions;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using xgather.GameData;
using xgather.Services;
using xgather.Tasks;
using xgather.Tasks.Gather;
using xgather.UI;
using xgather.UI.Windows;

namespace xgather;

public class Plugin(IDalamudPluginInterface dalamud) : HostedPlugin(dalamud)
{
    public string Name => "xgather";

    public WindowSystem WindowSystem = new("xgather");

    internal MainWindow MainWindow { get; init; }
    private Overlay Overlay { get; init; }

    internal readonly Automation _auto;

    public bool RecordMode { get; set; } = false;
    private readonly Debug? Debug;

    /*
public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commandManager)
{
        Svc.Init(this, pluginInterface);

        _auto = new();

        if (Svc.IsDev)
            Debug = new();

        MainWindow = new(new ItemSearch(_auto, Svc.Config.ItemSearchText), new Lists()) { IsOpen = Svc.Config.MainWindowOpen };
        Overlay = new(_auto, Debug) { IsOpen = Svc.Config.OverlayOpen };

        WindowSystem.AddWindow(MainWindow);
        WindowSystem.AddWindow(Overlay);

        commandManager.AddHandler("/xgather", new CommandInfo(OnCommand) { HelpMessage = "Open it" });
        commandManager.AddHandler("/xgatherfish", new CommandInfo(Gatherfish) { HelpMessage = "Gather fish" });

        Svc.PluginInterface.UiBuilder.Draw += DrawUI;
        Svc.PluginInterface.UiBuilder.OpenConfigUi += () => MainWindow.IsOpen = true;
        Svc.PluginInterface.UiBuilder.OpenMainUi += () => Overlay.IsOpen = true;
        Svc.Framework.Update += Tick;
    }
        */

    public override HostedPluginOptions ConfigureOptions() => new() { UseMediatorService = true };

    public override void ConfigureContainer(ContainerBuilder containerBuilder)
    {
        containerBuilder.RegisterSingletonSelfAndInterfaces<AlertService>();
        containerBuilder.RegisterSingletonSelfAndInterfaces<AutomationService>();
        containerBuilder.RegisterSingletonSelfAndInterfaces<CommandService>();
        containerBuilder.RegisterSingletonSelfAndInterfaces<RecordingService>();
        containerBuilder.RegisterSingletonSelfAndInterfaces<WindowService>();
        
        containerBuilder.RegisterSingletonSelf<ItemDatabaseManager>();
        containerBuilder.Register(ctx => ctx.Resolve<ItemDatabaseManager>().OpenOrCreate()).AsSelf().SingleInstance();

        containerBuilder.RegisterType<MainWindow>().AsSelf().As<Window>();
        containerBuilder.RegisterType<Overlay>().AsSelf().As<Window>();

        containerBuilder.Register<Configuration>(_ => dalamud.GetPluginConfig() as Configuration ?? new() ).AsSelf().SingleInstance();
    }

    public override void ConfigureServices(IServiceCollection serviceCollection) { }

    public void Dispose()
    {
        WindowSystem.RemoveAllWindows();
        Svc.OnDispose();
        try
        {
            IPCHelper.PathStop();
        }
        catch (IpcNotReadyError)
        {

        }
        Svc.CommandManager.RemoveHandler("/xgather");
        Svc.CommandManager.RemoveHandler("/xgatherfish");
        Svc.Framework.Update -= Tick;
        Svc.PluginInterface.UiBuilder.Draw -= DrawUI;
        Debug?.Dispose();
        _auto.Dispose();
    }

    private void Gatherfish(string command, string args)
    {
        if (args == "")
        {
            Alerts.Error($"Usage: /xgatherfish name-of-fish");
            return;
        }

        var gfish = Svc.ExcelSheet<SpearfishingItem>()
            ?.FirstOrDefault(
                it => it.Item.Value.Name.ToString().Contains(args, StringComparison.InvariantCultureIgnoreCase)
            );
        if (gfish == null)
        {
            Alerts.Error($"No fish found for query {args}");
            return;
        }

        DoGatherItem(args, gfish.Value.Item.Value, 999);
    }

    private void OnCommand(string command, string args)
    {
        if (args == "")
        {
            Overlay.IsOpen = true;
            return;
        }

        if (args == "items")
        {
            MainWindow.IsOpen = true;
            return;
        }

        if (args == "moonfate")
        {
            _auto.Start(new MoonFate());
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

        var it = FindItemByName(args);
        if (it == null)
        {
            Alerts.Error($"No item found for query {args}");
            return;
        }

        Svc.Log.Debug($"Identified {it.Value.RowId} for {args}");

        DoGatherItem(args, it.Value, itemQuantity);
    }

    public static Item? FindItemByName(string query) => Svc.ExcelSheet<Item>().Select(i => (i, ScoreMatch(i, query))).OrderByDescending(i => i.Item2).FirstOrNull(i => i.Item2 > 0)?.i;

    private static int ScoreMatch(Item i, string query)
    {
        var iname = i.Name.ToString();
        var matches = iname.Contains(query, StringComparison.InvariantCultureIgnoreCase);

        return matches
            ? iname.Length == query.Length ? 2 : 1
            : 0;
    }

    private void DoGatherItem(string args, Item it, uint quantity)
    {
        foreach (var rte in Svc.ItemDB.GetGatherPointGroupsForItem(it.RowId))
        {
            var msg = new SeString()
                .Append("Identified ")
                .Append(new UIForegroundPayload(1))
                .Append(new ItemPayload(it.RowId))
                .Append(it.Name.ToString())
                .Append(RawPayload.LinkTerminator)
                .Append(new UIForegroundPayload(0))
                .Append($" for \"{args}\"");
            Alerts.Info(msg);
            _auto.Start(new OneItem(it.RowId, quantity));
            Overlay.IsOpen = true;
            return;
        }

        Alerts.Error($"No routes found for item {it.Name}");
    }

    private void DrawUI()
    {
        WindowSystem.Draw();
    }

    private void Tick(IFramework framework)
    {
        if (RecordMode)
            foreach (
                var obj in Svc.ObjectTable.Where(
                    x => x.ObjectKind is Dalamud.Game.ClientState.Objects.Enums.ObjectKind.GatheringPoint
                )
            )
                Svc.ItemDB.RecordPosition(obj);
    }
}
