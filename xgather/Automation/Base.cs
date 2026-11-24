using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using xgather.Utils;

// copied from vsatisfy
namespace xgather;

// base class for automation tasks
// all tasks are cancellable, and all continuations are executed on the main thread (in framework update)
// tasks also support progress reporting
// note: it's assumed that any created task will be executed (either by calling Run directly or by passing to Automation.Start)
public abstract partial class AutoTask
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

    public virtual void OnExit() { }

    public void DrawDebugImpl()
    {
        DrawDebug();
        _subTask?.DrawDebugImpl();
    }

    private AutoTask? _subTask;

    // run another AutoTask, it inherits our cancellation token and we inherit its status
    protected async Task RunSubtask(AutoTask t)
    {
        using var _ = new OnDispose(() =>
        {
            _subTask?.OnExit();
            _subTask = null;
        });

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

    /**
     * <summary>Wait for some condition to become true, then false.</summary>
     */
    protected async Task WaitFlipflop(Func<bool> cond, string tag, int checkFrequency = 10)
    {
        await WaitUntil(cond, $"{tag}Start", checkFrequency);
        await WaitWhile(cond, $"{tag}Finish", checkFrequency);
    }

    protected async Task WaitForBusy(string tag) => await WaitFlipflop(Util.PlayerIsBusy, tag);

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

    protected async Task InteractWith(uint baseId, int spawnCheckFrequency = 1)
    {
        using var _ = BeginScope($"Interact({baseId:X})");

        IGameObject? targetObject;
        var iters = 0;
        while ((targetObject = Svc.ObjectTable.FirstOrDefault(t => t.IsTargetable && t.BaseId == baseId)) == null)
        {
            if (spawnCheckFrequency == 0 || iters++ > 100)
                break;
            else
                await NextFrame(spawnCheckFrequency);
        }

        ErrorIf(targetObject == null, $"Timed out waiting for object {baseId:X} to spawn");

        Util.InteractWithObject(targetObject);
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
            task.OnExit();
            // else: some other task is now executing
        });
    }
}
