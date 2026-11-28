global using Lumina.Extensions;
global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Numerics;
global using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;
using Pictomancy;
using System.Text.Json;
using System.Text.RegularExpressions;
using xgather.Tasks;
using xgather.Tasks.Gather;
using xgather.UI;
using xgather.UI.Windows;

namespace xgather;

public readonly record struct WeatherChangedArgs(int OldWeather, int NewWeather);

public sealed class Plugin : IDalamudPlugin
{
    public string Name => "xgather";

    public static event EventHandler<WeatherChangedArgs> OnWeatherChange = delegate { };

    public WindowSystem WindowSystem = new("xgather");

    internal MainWindow MainWindow { get; init; }
    private Overlay Overlay { get; init; }

    internal readonly Automation _auto;

    public bool RecordMode { get; set; } = false;
    private readonly Debug? Debug;

    public static bool NodeDebugger = true;

    private readonly PctContext _pctContext;

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commandManager)
    {
        Svc.Init(this, pluginInterface);
        _pctContext = PctService.Initialize(pluginInterface);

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

    public static readonly JsonSerializerOptions JsonOpts = new() { IncludeFields = true, IndentSize = 2, WriteIndented = true };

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
        _pctContext.Dispose();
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
        foreach (var rte in Svc.Items.GetGatherPointGroupsForItem(it.RowId))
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

        if (!NodeDebugger)
            return;

        if (Svc.ObjectTable.LocalPlayer is not { } player)
            return;

        var mousePos = ImGui.GetMousePos();
        var shift = ImGui.GetIO().KeyShift;

        MouseButtonFlags buttons;
        unsafe
        {
            buttons = UIInputData.Instance()->UIFilteredCursorInputs.MouseButtonHeldFlags;
        }

        using (var drawList = PctService.Draw())
        {
            if (drawList == null)
                return;

            foreach (var item in Svc.ObjectTable.Where(t => t.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.GatheringPoint))
            {
                var isHovered = Svc.GameGui.WorldToScreen(item.Position, out var sp) && (sp - mousePos).Length() < 100;

                //drawList.AddText(item.Position, 0xFFFFFFFF, item.BaseId.ToString("X"), 2);
                drawList.AddCircle(item.Position, 0.5f, 0xFF573BEA, thickness: isHovered ? 10 : 2);
                drawList.AddCircleFilled(item.Position, 0.5f, 0x80573BEA);

                if (isHovered)
                {
                    ImGui.GetWindowDrawList().AddText(sp + new Vector2(0, 20), 0xFFFFFFFF, "Shift + RMB: forget node\nShift + LMB: set floor position for this node");

                    if (shift && buttons.HasFlag(MouseButtonFlags.RBUTTON))
                        Svc.Items.Forget(item);
                    if (shift && buttons.HasFlag(MouseButtonFlags.LBUTTON) && Svc.Player is { Position: var me })
                        Svc.Items.Record(item, me, force: true);
                }

                if (Svc.Items.LookupPosition(item, out var floor))
                {
                    isHovered = Svc.GameGui.WorldToScreen(floor, out sp) && (sp - mousePos).Length() < 100;

                    drawList.AddCircle(floor, 0.5f, 0xFF8FB62E, thickness: isHovered ? 10 : 2);
                    drawList.AddCircleFilled(floor, 0.5f, 0x808FB62E);
                    drawList.AddLine(floor, item.Position, 0, 0xFF573BEA);

                    if (isHovered)
                    {
                        ImGui.GetWindowDrawList().AddText(sp + new Vector2(0, 20), 0xFFFFFFFF, $"Shift + RMB: forget floor position");
                        if (shift && buttons.HasFlag(MouseButtonFlags.RBUTTON))
                            Svc.Items.ClearFloor(item);
                    }
                }
            }
        }
    }

    private byte LastFrameWeather;

    private unsafe void Tick(IFramework framework)
    {
        if (RecordMode)
            foreach (
                var obj in Svc.ObjectTable.Where(
                    x => x.ObjectKind is Dalamud.Game.ClientState.Objects.Enums.ObjectKind.GatheringPoint
                )
            )
                Svc.Items.Record(obj);

        var wtm = WeatherManager.Instance();
        var wt = wtm->GetCurrentWeather();
        if (LastFrameWeather != wt)
        {
            OnWeatherChange.Invoke(this, new(LastFrameWeather, wt));
            LastFrameWeather = wt;
        }
    }
}
