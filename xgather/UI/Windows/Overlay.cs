using DalaMock.Host.Mediator;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using System.Runtime.CompilerServices;
using xgather.Services;
using xgather.Tasks;
using xgather.Tasks.Gather;

namespace xgather.UI.Windows;

public unsafe class Overlay : Window
{
    private readonly AutomationService _auto;
    private readonly Debug? _debugHelper;
    private readonly Configuration Config;
    private readonly IClientState ClientState;
    private readonly IDataManager DataManager;
    private readonly OccultTreasure.Factory TreasureTask;

    public Overlay(AutomationService auto, Debug? debugHelper, Configuration config, IClientState clientState, MediatorService mediatorService, IDataManager dataManager, OccultTreasure.Factory treasureTask) : base("xgather", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse)
    {
        _auto = auto;
        _debugHelper = debugHelper;
        Config = config;
        ClientState = clientState;
        DataManager = dataManager;
        TreasureTask = treasureTask;
        SizeConstraints = new()
        {
            MinimumSize = new(50, 10)
        };
        TitleBarButtons.Add(new TitleBarButton()
        {
            Icon = FontAwesomeIcon.Cog,
            Priority = -1,
            IconOffset = new(2, 1),
            Click = (_) => mediatorService.Publish(new OpenWindow(typeof(MainWindow)))
        });
    }

    public override void OnClose()
    {
        Config.OverlayOpen = false;
        base.OnClose();
    }

    public override void OnOpen()
    {
        Config.OverlayOpen = true;
        base.OnOpen();
    }

    public override void Draw()
    {
        ImGui.TextUnformatted($"Status: {_auto.CurrentTask?.ContextString ?? "idle"}");
        using (ImRaii.Disabled(!_auto.Running))
            if (ImGui.Button("Stop"))
                _auto.Stop();
        DrawDebug();
    }

    internal static ref byte ActiveRender => ref Unsafe.AddByteOffset(ref Unsafe.AsRef<byte>(FFXIVClientStructs.FFXIV.Client.Graphics.Render.Manager.Instance()), 0x38358);

    private void DrawDebug()
    {
        ImGui.SameLine();
        using (ImRaii.Disabled(_auto.Running))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Moon))
                _auto.Start(new Moon());
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Run current Cosmic Exploration mission");

            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.ListUl))
            {
                var missing = Reflection.GetMissingMaterialsList();
                _auto.Start(new ManyItem(missing));
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Collect all missing items from active Inventory Tools crafting list");

            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Leaf))
                _auto.Start(new Island());
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Collect missing items for current and next cycle on Island Sanctuary (currently does nothing)");

            if (ClientState.TerritoryType > 0 && DataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRow(ClientState.TerritoryType).TerritoryIntendedUse.RowId == 61)
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.BoxOpen))
                    _auto.Start(TreasureTask.Invoke(ClientState.TerritoryType, ImGui.IsKeyDown(ImGuiKey.LeftShift) || ImGui.IsKeyDown(ImGuiKey.RightShift)));
            }

            if (ClientState.TerritoryType == 1237)
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Snowflake))
                    _auto.Start(new MoonGel());
            }

            ImGui.SameLine();
            ref var activeRender = ref ActiveRender;
            var current = activeRender != 0;

            if (ImGui.Checkbox("Disable render", ref current))
                activeRender = current ? (byte)1 : (byte)0;
        }

        //tn.DrawRouteSelector();
        _debugHelper?.Draw();
        _auto.CurrentTask?.DrawDebug();
    }
}
