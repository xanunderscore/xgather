using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using xgather.GameData;

namespace xgather;

public abstract partial class AutoTask
{
    protected async Task TeleportToZone(uint territoryId, Vector3 destination, bool force = false)
    {
        var currentZone = Svc.ClientState.TerritoryType;
        var goalZone = territoryId;
        if (!force && (goalZone == currentZone || (goalZone == 901 && currentZone == 939)))
            return;

        if (goalZone == 901)
        {
            await TeleportToDiadem();
            return;
        }

        var closest = AetheryteDatabase.Closest(goalZone, destination);
        ErrorIf(closest == null, $"No aetheryte near zone {goalZone}");

        await TeleportToAetheryte(closest.GameAetheryte.RowId);
    }

    protected async Task TeleportToAetheryte(uint aetheryteId)
    {
        using var _ = BeginScope($"Teleport({aetheryteId})");

        bool success;
        unsafe
        {
            success = UIState.Instance()->Telepo.Teleport(aetheryteId, 0);
        }
        ErrorIf(!success, $"Failed to teleport to {aetheryteId}");
        await WaitFlipflop(() => Svc.Condition[ConditionFlag.BetweenAreas], "Teleport");
    }

    protected async Task TeleportToDiadem()
    {
        await TeleportToFoundation();
        await TeleportToFirmament();
        await EnterDiadem();
    }

    public const uint TT_FOUNDATION = 418;
    public const uint TT_FIRMAMENT = 886;
    public const uint TT_DIADEM = 939;

    private async Task TeleportToFoundation()
    {
        if (Svc.ClientState.TerritoryType is TT_FIRMAMENT or TT_FOUNDATION or TT_DIADEM)
            return;

        await TeleportToAetheryte(70);
    }

    private async Task TeleportToFirmament()
    {
        if (Svc.ClientState.TerritoryType is TT_FIRMAMENT or TT_DIADEM)
            return;

        using var scope = BeginScope("Firmament");

        await MoveTo(new(-63.98f, 11.15f, 43.99f), 8);

        await InteractWith(0x46);

        await WaitSelectString("transport/AetheryteIshgard", "TEXT_AETHERYTEISHGARD_HWD_WARP");

        await WaitFlipflop(() => Svc.Condition[ConditionFlag.BetweenAreas], "Firmament");
    }

    private async Task EnterDiadem()
    {
        if (Svc.ClientState.TerritoryType == TT_DIADEM)
            return;

        using var scope = BeginScope("Diadem");

        if (Svc.Player?.ClassJob is { RowId: not (16 or 17 or 18) })
            await ChangeClass(GatherClass.FSH);

        await MoveTo(new(-18.6f, -16, 139), 6);

        await InteractWith(0xFBE0E);

        await WaitSelectString("custom/006/CtsHwdSkyIsland_00636", "TEXT_CTSHWDSKYISLAND_00636_MENU_001");
        await WaitSelectYes();

        var addon = await WaitAddon("ContentsFinderConfirm");

        unsafe
        {
            addon.Value->FireCallbackInt(8);
        }

        await WaitFlipflop(() => Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent], "EnterDiadem");
    }
}
