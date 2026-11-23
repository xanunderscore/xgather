using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using xgather.Utils;

namespace xgather.Tasks;

[StructLayout(LayoutKind.Explicit)]
internal unsafe struct ControlEx
{
    [FieldOffset(0x70B0)] public InputController Input;

    public static ControlEx* Instance() => (ControlEx*)Control.Instance();
}

[StructLayout(LayoutKind.Explicit)]
internal struct InputController
{
    [FieldOffset(0x54)] public float CurrentGroundSpeed;
    [FieldOffset(0x57C)] public uint Unk57C;
}

internal class Moonfire : AutoTask
{
    protected override async Task Execute()
    {
        await MoveTo(new(772.453f, 37.4f, 437.576f), 0.25f);

        await JumpTo(new(773.358f, 38.28f, 436.353f), 0.4f);
        await JumpTo(new(775, 39.44f, 437.362f), 0.4f);
        await JumpTo(new(776.38f, 40.844f, 436.075f), 0.4f);
        await JumpTo(new(776.84f, 41.99f, 434.28f), 0.4f);
        await JumpTo(new(776.35f, 43.3f, 432.19f), 1);
        await JumpTo(new(773.73f, 44.34f, 431.21f), 1.5f);
        await JumpTo(new(772.32f, 45.74f, 432.26f), 0.4f);
        await JumpTo(new(771.76f, 47.16f, 434.42f), 1);
        await JumpTo(new(770.91f, 47.93f, 438.54f), 3);

        await JumpTo(new(777.98f, 48.75f, 438.94f), 6, () => Svc.Player?.Position.X >= 773.5f);
        await JumpTo(new(777.36f, 49.69f, 436.66f), 1);
        await JumpTo(new(775.196f, 50.65f, 436.16f), 1);
        await JumpTo(new(773.76f, 52.31f, 439.23f), 3);
        await JumpTo(new(777.12f, 53.4f, 438.35f), 2);
        await JumpTo(new(775.78f, 54.45f, 436.26f), 1);

        await MoveDirectlyTo(new(775.628f, 54.45f, 435.76f), 0.25f);
        await JumpTo(new(773.42f, 55.7f, 439.28f), 2.5f);
        await JumpTo(new(777.48f, 57.29f, 438.4f), 4);
        await JumpTo(new(775.42f, 58.19f, 437.57f), 1);
        await JumpTo(new(772.74f, 58.83f, 438.96f), 1);
    }

    private async Task MoveWithUpdate(Vector3 destination, float tolerance, Action tick)
    {
        if (Util.PlayerInRange(destination, tolerance))
            return;

        using var scope = BeginScope($"MoveTick ({Util.ShowV3(destination)})");

        using (new OnDispose(NavStop))
        {
            PathMoveTo(destination);
            await WaitUntil(() =>
            {
                tick();
                return Util.PlayerInRange(destination, tolerance);
            }, "RawMove", 1);
        }
    }

    private async Task JumpTo(Vector3 destination, float requiredSpeed, Func<bool>? extraCondition = null)
    {
        var jumped = false;
        await MoveWithUpdate(destination, 0.25f, () =>
        {
            if (Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Jumping] || jumped)
            {
                jumped = true;
                return;
            }

            if (extraCondition != null && !extraCondition())
                return;

            unsafe
            {
                var speed = ControlEx.Instance()->Input.CurrentGroundSpeed;
                if (speed >= requiredSpeed)
                {
                    Svc.Log.Debug($"jumping, current speed is {speed:f3}");
                    Util.UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.GeneralAction, 2);
                }
            }
        });

        await WaitWhile(() =>
        {
            unsafe { return AgentMap.Instance()->IsPlayerMoving; }
        }, "WaitStop");
    }
}
