using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Ipc;
using FFXIVClientStructs.FFXIV.Client.Game;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using xgather.Utils;

namespace xgather;

public abstract partial class AutoTask
{
    private readonly ICallGateSubscriber<float> _navBuildProgress = Svc.PluginInterface.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
    private readonly ICallGateSubscriber<bool> _navIsReady = Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly ICallGateSubscriber<Vector3, bool, bool> _navPathfindAndMoveTo = Svc.PluginInterface.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
    private readonly ICallGateSubscriber<List<Vector3>, bool, object> _navPathMoveTo = Svc.PluginInterface.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
    private readonly ICallGateSubscriber<bool> _navPathfindInProgress = Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
    private readonly ICallGateSubscriber<object> _navStop = Svc.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
    private readonly ICallGateSubscriber<bool> _navPathIsRunning = Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");

    protected bool NavIsReady() => _navIsReady.InvokeFunc();
    protected float NavBuildProgress() => _navBuildProgress.InvokeFunc();
    protected bool PathfindAndMoveTo(Vector3 dest, bool fly = false) => _navPathfindAndMoveTo.InvokeFunc(dest, fly);
    protected void PathMoveTo(Vector3 dest, bool fly = false) => _navPathMoveTo.InvokeAction([dest], fly);
    protected void NavStop() => _navStop.InvokeAction();
    protected bool PathInProgress() => _navPathfindInProgress.InvokeFunc();
    protected bool PathIsRunning() => _navPathIsRunning.InvokeFunc();

    protected async Task WaitNavmesh()
    {
        await WaitWhile(() => NavBuildProgress() >= 0, "BuildMesh");
        ErrorIf(!NavIsReady(), "Failed to build navmesh");
        await WaitWhile(PathInProgress, "PathfindInProgress");
    }

    protected async Task MoveDirectlyTo(Vector3 destination, float tolerance)
    {
        if (Util.PlayerInRange(destination, tolerance))
            return;

        using var scope = BeginScope("MoveDirect");
        await WaitNavmesh();

        using (new OnDispose(NavStop))
        {
            PathMoveTo(destination);
            await WaitWhile(() => !Util.PlayerInRange(destination, tolerance), "RawMove");
        }
    }

    public enum InterruptReason
    {
        None,
        InRange,
        Custom
    }

    protected async Task MoveTo(Vector3 destination, float tolerance, bool mount = false, bool fly = false, bool dismount = false, Func<bool>? interrupt = null)
    {
        InterruptReason shouldStop()
        {
            if (interrupt?.Invoke() == true)
                return InterruptReason.Custom;

            if (Util.PlayerInRange(destination, tolerance))
                return InterruptReason.InRange;

            return InterruptReason.None;
        }

        if (shouldStop() != InterruptReason.None)
            return;

        using var scope = BeginScope("MoveTo");
        await WaitNavmesh();

        var navRetries = 0;
        var stopReason = InterruptReason.None;

        using (new OnDispose(NavStop))
        {
        nav_start:
            ErrorIf(navRetries > 1000, "too many retries, giving up");

            ErrorIf(!PathfindAndMoveTo(destination, fly), "Failed to start pathfind");

            if (mount || fly)
                await Mount();

            while ((stopReason = shouldStop()) == InterruptReason.None)
            {
                // if grounded, we can dismount before reaching the target to save some time waiting for the dismount animation
                if (dismount && Svc.Condition[ConditionFlag.Mounted] && !Svc.Condition[ConditionFlag.InFlight] && Util.PlayerInRange(destination, tolerance + 9))
                {
                    await Dismount();
                    dismount = false;
                }

                await NextFrame(10);

                // pathfind was canceled (check shouldStop again since it may have toggled over the past 10 frames)
                if (!PathIsRunning() && !PathInProgress() && (stopReason = shouldStop()) == InterruptReason.None)
                {
                    navRetries++;
                    goto nav_start; // C# does not have labeled break
                }
            }
        }

        if (stopReason == InterruptReason.InRange && dismount)
            await Dismount();
    }

    protected async Task<Vector3> PointOnFloor(Vector3 destination, float radius, bool unlandable = false)
    {
        await WaitNavmesh();
        var adj = destination - (Vector3.Normalize(destination - (Svc.Player?.Position ?? default)) * radius);
        var point = IPCHelper.PointOnFloor(adj with { Y = 1024 }, unlandable, radius);
        ErrorIf(point == null, $"Unable to find point near {destination}");
        return point.Value;
    }

    protected async Task Mount()
    {
        using var scope = BeginScope("Mount");
        if (Svc.Condition[ConditionFlag.Mounted])
            return;

        await WaitWhile(Util.PlayerIsBusy, "MountBusy");
        ErrorIf(Util.GetActionStatus(ActionType.GeneralAction, 9) != 0, "Mount unavailable here");
        Util.UseAction(ActionType.GeneralAction, 9);
        await WaitWhile(() => !Svc.Condition[ConditionFlag.Mounted], "Mounting");
        ErrorIf(!Svc.Condition[ConditionFlag.Mounted], "Failed to mount");
    }

    protected async Task Dismount()
    {
        using var scope = BeginScope("Dismount");
        if (!Svc.Condition[ConditionFlag.Mounted])
            return;

        if (Svc.Condition[ConditionFlag.InFlight])
        {
            Util.UseAction(ActionType.GeneralAction, 23);
            await WaitWhile(() => Svc.Condition[ConditionFlag.InFlight], "WaitingToLand");
        }
        if (Svc.Condition[ConditionFlag.Mounted] && !Svc.Condition[ConditionFlag.InFlight])
        {
            Util.UseAction(ActionType.GeneralAction, 23);
            await WaitWhile(() => Svc.Condition[ConditionFlag.Mounted], "WaitingToDismount");
        }
        await WaitWhile(() => Util.PlayerIsFalling, "WaitingToLand2");
        ErrorIf(Svc.Condition[ConditionFlag.Mounted], "Failed to dismount");
    }
}
