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
        containerBuilder.RegisterSingletonSelfAndInterfaces<ItemService>();
        containerBuilder.RegisterSingletonSelfAndInterfaces<RecordingService>();
        containerBuilder.RegisterSingletonSelfAndInterfaces<WindowService>();

        containerBuilder.RegisterType<MainWindow>().AsSelf().As<Window>();
        containerBuilder.RegisterType<Overlay>().AsSelf().As<Window>();
        containerBuilder.RegisterType<ItemSearch>().AsSelf();
        containerBuilder.RegisterType<Lists>().AsSelf();

        containerBuilder.Register<Configuration>(_ => dalamud.GetPluginConfig() as Configuration ?? new() ).AsSelf().SingleInstance();
    }

    public override void ConfigureServices(IServiceCollection serviceCollection) { }

    /*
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
    */
}
