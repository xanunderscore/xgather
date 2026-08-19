using DalaMock.Host.Mediator;
using Dalamud.Plugin;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace xgather.Services;

public class AutomationService(ILogger<DisposableMediatorSubscriberBase> logger, MediatorService mediator, IDalamudPluginInterface dalamudPluginInterface) : DisposableMediatorSubscriberBase(logger, mediator), IHostedService
{
    private HashSet<string>? YesBlock;
    public AutoTask? CurrentTask { get; private set; }
    public AggregateException? LastError { get; private set; }

    public bool Running => CurrentTask != null;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Stop();
        
        return Task.CompletedTask;
    }

    public void Start(AutoTask task)
    {
        if (YesBlock == null)
            dalamudPluginInterface.TryGetData("YesAlready.StopRequests", out YesBlock);
        Stop();
        CurrentTask = task;
        YesBlock?.Add("xgather");
        task.Run(exc =>
        {
            YesBlock?.Remove("xgather");
            LastError = exc;
            if (CurrentTask == task)
                CurrentTask = null;
        });
    }

    public void Stop()
    {
        CurrentTask?.Cancel();
        CurrentTask = null;
        YesBlock?.Remove("xgather");
    }
}
