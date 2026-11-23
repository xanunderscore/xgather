using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Ipc;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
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
public abstract class AutoTask
{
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
        Svc.Framework.Run(async () =>
        {
            var task = Execute();
            await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); // we don't really care about cancelation...
            if (task.IsFaulted)
                Svc.Log.Warning($"Task ended with error: {task.Exception}");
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
    protected Task NextFrame(int numFramesToWait = 1) => Svc.Framework.DelayTicks(numFramesToWait, cts.Token);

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

    protected void Log(string message) => Svc.Log.Debug($"[{GetType().Name}] [{string.Join(" > ", debugContext)}] {message}");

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
        var currentZone = Svc.ClientState.TerritoryType;
        var goalZone = territoryId;
        if (!force && (goalZone == currentZone || (goalZone == 901 && currentZone == 939)))
            return;

        if (goalZone == 901)
        {
            await TeleportToDiadem();
            return;
        }

        using var scope = BeginScope("Teleport");

        var closest = AetheryteDatabase.Closest(goalZone, destination);
        ErrorIf(closest == null, $"No aetheryte near zone {goalZone}");

        bool success;
        unsafe
        {
            success = UIState.Instance()->Telepo.Teleport(closest.GameAetheryte.RowId, 0);
        }
        ErrorIf(!success, $"Failed to teleport to {closest.GameAetheryte.RowId}");
        await WaitFlipflop(() => Svc.Condition[ConditionFlag.BetweenAreas], "Teleport");
    }

    private async Task TeleportToDiadem()
    {
        await TeleportToFoundation();
        await TeleportToFirmament();
    }

    public const uint TT_FOUNDATION = 418;
    public const uint TT_FIRMAMENT = 886;

    private async Task TeleportToFoundation()
    {
        if (Svc.ClientState.TerritoryType is TT_FIRMAMENT or TT_FOUNDATION)
            return;

        using var scope = BeginScope("Teleport");
        bool success;
        unsafe
        {
            success = UIState.Instance()->Telepo.Teleport(70, 0);
        }
        ErrorIf(!success, $"Failed to teleport to Foundation");
        await WaitFlipflop(() => Svc.Condition[ConditionFlag.BetweenAreas], "Teleport");
    }

    private async Task TeleportToFirmament()
    {
        if (Svc.ClientState.TerritoryType == TT_FIRMAMENT)
            return;

        using var scope = BeginScope("Aethernet");

        await MoveTo(new(-63.98f, 11.15f, 43.99f), 8);

        IGameObject? aetheryte;
        var i = 0;
        while ((aetheryte = Svc.ObjectTable.FirstOrDefault(t => t.BaseId == 0x46 && t.IsTargetable)) == null)
        {
            if (++i > 100)
                Error("Aetheryte never spawned, giving up");
            await NextFrame(10);
        }

        Util.InteractWithObject(aetheryte);

        await WaitAddon("SelectString");

        var prompt = Svc.Data.Excel.GetSheet<Lumina.Excel.RawRow>(name: "transport/AetheryteIshgard").GetRow(0).ReadStringColumn(1).Data;

        unsafe
        {
            var addon = (AddonSelectString*)Svc.GameGui.GetAddonByName("SelectString").Address;
            ErrorIf(addon == null, "SelectString disappeared!");

            var popup = addon->PopupMenu;
            for (var j = 0; j < popup.EntryCount; j++)
                if (MemoryExtensions.SequenceEqual(popup.EntryNames[j].AsSpan(), prompt.Span))
                {
                    addon->FireCallbackInt(j);
                    break;
                }
        }

        await WaitFlipflop(() => Svc.Condition[ConditionFlag.BetweenAreas], "Firmament");

        Error("Not implemented yet");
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

    protected async Task ChangeClass(GatherClass cls)
    {
        if (cls.GetClassJob() is not { } desired)
            return;

        await ChangeClass(desired);
    }

    protected async Task ChangeClass(ClassJob desired)
    {
        using var scope = BeginScope("Gearset");

        if (Svc.Player?.ClassJob is not { } current)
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

        await WaitWhile(() => Svc.Player?.ClassJob.RowId != desired.RowId, "WaitEquip");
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

// utility that allows concurrently executing only one task; starting a new task if one is already in progress automatically cancels olds one
public sealed class Automation : IDisposable
{
    public AutoTask? CurrentTask { get; private set; }
    public AggregateException? LastError { get; private set; }

    public bool Running => CurrentTask != null;

    public void Dispose() => Stop();

    private HashSet<string>? _yesAlreadyBlock;

    // stop executing any running task
    // this requires tasks to cooperate by checking the token
    public void Stop()
    {
        CurrentTask?.Cancel();
        CurrentTask = null;
        _yesAlreadyBlock?.Remove("xgather");
    }

    // if any other task is running, it's cancelled
    public void Start(AutoTask task)
    {
        if (_yesAlreadyBlock == null)
            Svc.PluginInterface.TryGetData("YesAlready.StopRequests", out _yesAlreadyBlock);
        Stop();
        CurrentTask = task;
        _yesAlreadyBlock?.Add("xgather");
        task.Run((exc) =>
        {
            _yesAlreadyBlock?.Remove("xgather");
            LastError = exc;
            if (CurrentTask == task)
                CurrentTask = null;
            // else: some other task is now executing
        });
    }
}
