using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using xgather.Tasks;
using xgather.Tasks.Gather;

namespace xgather.UI.Windows;

public class Overlay : Window
{
    private readonly Automation _auto;
    private readonly Debug? _debugHelper;

    public Overlay(Automation auto, Debug? debugHelper) : base("xgather", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse)
    {
        _auto = auto;
        _debugHelper = debugHelper;
        SizeConstraints = new()
        {
            MinimumSize = new(50, 10)
        };
        TitleBarButtons.Add(new TitleBarButton()
        {
            Icon = FontAwesomeIcon.Cog,
            Priority = -1,
            IconOffset = new(2, 1),
            Click = (_) => Svc.Plugin.MainWindow.IsOpen = true
        });
    }

    public override void OnClose()
    {
        Svc.Config.OverlayOpen = false;
        base.OnClose();
    }

    public override void OnOpen()
    {
        Svc.Config.OverlayOpen = true;
        base.OnOpen();
    }

    public override void Draw()
    {
        ImGui.TextUnformatted($"Status: {_auto.CurrentTask?.ContextString ?? "idle"}");
        using (ImRaii.Disabled(!_auto.Running))
            if (ImGui.Button("Stop"))
                _auto.Stop();
        DrawDebug();
        ImGui.Checkbox("Draw node debugger", ref Plugin.NodeDebugger);
    }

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

            if (Svc.ClientState.TerritoryType > 0 && Svc.ExcelRow<Lumina.Excel.Sheets.TerritoryType>(Svc.ClientState.TerritoryType).TerritoryIntendedUse.RowId == 61)
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.BoxOpen))
                    _auto.Start(new OccultTreasure(Svc.ClientState.TerritoryType, ImGui.IsKeyDown(ImGuiKey.LeftShift) || ImGui.IsKeyDown(ImGuiKey.RightShift)));
            }

            if (Svc.ClientState.TerritoryType == 1237)
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Snowflake))
                    _auto.Start(new MoonGel());
            }

            if (Svc.ClientState.TerritoryType == 137)
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButton(FontAwesomeIcon.UmbrellaBeach))
                    _auto.Start(new Moonfire());
            }
        }

        //tn.DrawRouteSelector();
        _debugHelper?.Draw();
        _auto.CurrentTask?.DrawDebugImpl();
    }
}
