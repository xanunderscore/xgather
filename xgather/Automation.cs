using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using xgather.GameData;
using xgather.Utils;

// copied from vsatisfy
namespace xgather;

// base class for automation tasks
// all tasks are cancellable, and all continuations are executed on the main thread (in framework update)
// tasks also support progress reporting
// note: it's assumed that any created task will be executed (either by calling Run directly or by passing to Automation.Start)
public abstract class AutoTask(IFramework framework, IPluginLog pluginLog, IDalamudPluginInterface dalamudPluginInterface, IClientState clientState, ICondition conditionFlags, IObjectTable objectTable)
{
    protected readonly ICondition Condition = conditionFlags;
    protected IPlayerCharacter? LocalPlayer => objectTable.LocalPlayer;
    
    // debug context scope
    protected readonly struct DebugContext : IDisposable
    {
        private readonly AutoTask ctx;
        private readonly int depth;

        public DebugContext(AutoTask ctx, string name)
        {
            this.ctx = ctx;
            depth = this.ctx.debugContext.Count;
            this.ctx.debugContext.Add(name);
            this.ctx.Log("Scope enter");
        }

        public void Dispose()
        {
            ctx.Log($"Scope exit (depth={depth}, cur={ctx.debugContext.Count - 1})");
            if (depth < ctx.debugContext.Count)
                ctx.debugContext.RemoveRange(depth, ctx.debugContext.Count - depth);
        }

        public void Rename(string newName)
        {
            ctx.Log($"Transition to {newName} @ {depth}");
            if (depth < ctx.debugContext.Count)
                ctx.debugContext[depth] = newName;
        }
    }

    private CancellationTokenSource cts = new();
    private readonly List<string> debugContext = [];
    public string ContextString => _subTask?.ContextString ?? string.Join(" > ", debugContext);

    public void Cancel() => cts.Cancel();

    public void Run(Action<AggregateException?> completed)
    {
        framework.Run(async () =>
        {
            var task = Execute();
            await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); // we don't really care about cancellation...
            if (task.IsFaulted)
                pluginLog.Warning($"Task ended with error: {task.Exception}");
            completed(task.Exception);
            cts.Dispose();
        }, cts.Token);
    }

    // implementations are typically expected to be async (coroutines)
    protected abstract Task Execute();

    public virtual void DrawDebug() { }

    private AutoTask? _subTask;

    // run another AutoTask, it inherits our cancellation token and we inherit its status
    protected async Task RunSubtask(AutoTask t)
    {
        using var _ = new OnDispose(() => _subTask = null);

        _subTask = t;
        t.cts = cts;

        using (BeginScope($"Run {t.GetType()}"))
            await t.Execute();
    }

    protected CancellationToken CancelToken => cts.Token;

    // wait for a few frames
    protected Task NextFrame(int numFramesToWait = 1) => framework.DelayTicks(numFramesToWait, cts.Token);

    // wait until condition function returns false, checking once every N frames
    protected async Task WaitWhile(Func<bool> condition, string scopeName, int checkFrequency = 10)
    {
        using var scope = BeginScope(scopeName);
        while (condition())
        {
            //Log("waiting...");
            await NextFrame(checkFrequency);
        }
    }

    protected async Task WaitUntil(Func<bool> condition, string scopeName, int checkFrequency = 10) => await WaitWhile(() => !condition(), scopeName, checkFrequency);

    protected void Log(string message) => pluginLog.Debug($"[{GetType().Name}] [{string.Join(" > ", debugContext)}] {message}");

    // start a new debug context; should be disposed, so usually should be assigned to RAII variable
    protected DebugContext BeginScope(string name) => new(this, name);

    // abort a task unconditionally
    [DoesNotReturn]
    protected void Error(string message)
    {
        Log($"Error: {message}");
        throw new Exception($"[{GetType().Name}] [{string.Join(" > ", debugContext)}] {message}");
    }

    // abort a task if condition is true
    protected void ErrorIf([DoesNotReturnIf(true)] bool condition, string message)
    {
        if (condition)
            Error(message);
    }

    private readonly ICallGateSubscriber<float> _navBuildProgress = dalamudPluginInterface.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
    private readonly ICallGateSubscriber<bool> _navIsReady = dalamudPluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly ICallGateSubscriber<Vector3, bool, bool> _navPathfindAndMoveTo = dalamudPluginInterface.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
    private readonly ICallGateSubscriber<List<Vector3>, bool, object> _navPathMoveTo = dalamudPluginInterface.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
    private readonly ICallGateSubscriber<bool> _navPathfindInProgress = dalamudPluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
    private readonly ICallGateSubscriber<object> _navStop = dalamudPluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
    private readonly ICallGateSubscriber<bool> _navPathIsRunning = dalamudPluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");

    protected bool NavIsReady() => _navIsReady.InvokeFunc();
    protected float NavBuildProgress() => _navBuildProgress.InvokeFunc();
    protected bool PathfindAndMoveTo(Vector3 dest, bool fly = false) => _navPathfindAndMoveTo.InvokeFunc(dest, fly);
    protected void PathMoveTo(Vector3 dest, bool fly = false) => _navPathMoveTo.InvokeAction([dest], fly);
    protected void NavStop() => _navStop.InvokeAction();
    protected bool PathInProgress() => _navPathfindInProgress.InvokeFunc();
    protected bool PathIsRunning() => _navPathIsRunning.InvokeFunc();

    /**
     * <summary>Wait for some condition to become true, then false.</summary>
     */
    protected async Task WaitFlipflop(Func<bool> cond, string tag, int checkFrequency = 10)
    {
        await WaitUntil(cond, $"{tag}Start", checkFrequency);
        await WaitWhile(cond, $"{tag}Finish", checkFrequency);
    }

    protected async Task WaitForBusy(string tag) => await WaitFlipflop(Util.PlayerIsBusy, tag);

    protected async Task TeleportToZone(uint territoryId, Vector3 destination, bool force = false)
    {
        var currentZone = clientState.TerritoryType;
        var goalZone = territoryId;
        if (!force && (goalZone == currentZone || (goalZone == 901 && currentZone == 939)))
            return;

        ErrorIf(goalZone == 901, "Diadem teleportation not implemented yet");

        using var scope = BeginScope("Teleport");

        var closest = AetheryteDatabase.Closest(goalZone, destination);
        ErrorIf(closest == null, $"No aetheryte near zone {goalZone}");

        bool success;
        unsafe
        {
            success = UIState.Instance()->Telepo.Teleport(closest.GameAetheryte.RowId, 0);
        }
        ErrorIf(!success, $"Failed to teleport to {closest.GameAetheryte.RowId}");
        await WaitFlipflop(() => Condition[ConditionFlag.BetweenAreas], "Teleport");
    }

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
                if (dismount && Condition[ConditionFlag.Mounted] && !Condition[ConditionFlag.InFlight] && Util.PlayerInRange(destination, tolerance + 9))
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

    protected async Task<Vector3> PointOnFloor(Vector3 destination, float radius)
    {
        await WaitNavmesh();
        var adj = destination - (Vector3.Normalize(destination - (objectTable.LocalPlayer?.Position ?? default)) * radius);
        var point = IPCHelper.PointOnFloor(adj with { Y = 1024 }, false, radius);
        ErrorIf(point == null, $"Unable to find point near {destination}");
        return point.Value;
    }

    protected async Task Mount()
    {
        using var scope = BeginScope("Mount");
        if (Condition[ConditionFlag.Mounted])
            return;

        await WaitWhile(Util.PlayerIsBusy, "MountBusy");
        ErrorIf(Util.GetActionStatus(ActionType.GeneralAction, 9) != 0, "Mount unavailable here");
        Util.UseAction(ActionType.GeneralAction, 9);
        await WaitWhile(() => !Condition[ConditionFlag.Mounted], "Mounting");
        ErrorIf(!Condition[ConditionFlag.Mounted], "Failed to mount");
    }

    protected async Task Dismount()
    {
        using var scope = BeginScope("Dismount");
        if (!Condition[ConditionFlag.Mounted])
            return;

        if (Condition[ConditionFlag.InFlight])
        {
            Util.UseAction(ActionType.GeneralAction, 23);
            await WaitWhile(() => Condition[ConditionFlag.InFlight], "WaitingToLand");
        }
        if (Condition[ConditionFlag.Mounted] && !Condition[ConditionFlag.InFlight])
        {
            Util.UseAction(ActionType.GeneralAction, 23);
            await WaitWhile(() => Condition[ConditionFlag.Mounted], "WaitingToDismount");
        }
        await WaitWhile(() => Util.PlayerIsFalling, "WaitingToLand2");
        ErrorIf(Condition[ConditionFlag.Mounted], "Failed to dismount");
    }

    protected async Task ChangeClass(GatherClass cls)
    {
        if (cls.GetClassJob() is not { } desired)
            return;

        await ChangeClass(desired);
    }

    protected async Task ChangeClass(ClassJob desired)
    {
        using var scope = BeginScope("Gearset");

        if (objectTable.LocalPlayer?.ClassJob is not { } current)
            return;

        if (current.RowId == desired.RowId)
            return;

        var equipped = false;
        unsafe
        {
            var gm = RaptureGearsetModule.Instance();
            foreach (var gs in gm->Entries)
            {
                if (gs.ClassJob == 0)
                    break;

                if (gs.ClassJob == desired.RowId)
                {
                    equipped = gm->EquipGearset(gs.Id) == 0;
                    break;
                }
            }
        }
        ErrorIf(!equipped, $"No gearset found for {desired.Name}");

        await WaitWhile(() => objectTable.LocalPlayer?.ClassJob.RowId != desired.RowId, "WaitEquip");
    }

    protected async Task UseCollectorsGlove()
    {
        if (Util.PlayerHasStatus(StatusID.CollectorsGlove))
            return;

        ErrorIf(!Util.UseAction(4101), "Unable to use Collector's Glove");
        await WaitForBusy("UseAction");
    }

    protected async Task WaitAddon(string name, int checkFrequency = 1)
    {
        await WaitWhile(() => !Util.IsAddonReady(name), $"Addon{name}", checkFrequency);
    }

    protected async Task WaitSelectYes(int checkFrequency = 1)
    {
        await WaitAddon("SelectYesno", checkFrequency);
        unsafe
        {
            Util.GetAddonByName("SelectYesno")->FireCallbackInt(0);
        }
    }
}
