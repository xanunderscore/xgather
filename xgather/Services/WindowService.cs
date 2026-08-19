using DalaMock.Host.Mediator;
using DalaMock.Shared.Interfaces;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using xgather.UI.Windows;
namespace xgather.Services;

public class WindowService : DisposableMediatorSubscriberBase, IHostedService
{
    private readonly IWindowSystem WindowSystem;
    private readonly IUiBuilder UiBuilder;
    
    public WindowService(ILogger<DisposableMediatorSubscriberBase> logger, MediatorService mediator, IEnumerable<Window> windows, IWindowSystemFactory windowSystemFactory, IUiBuilder uiBuilder) : base(logger, mediator)
    {
        UiBuilder = uiBuilder;
        WindowSystem = windowSystemFactory.Create("xgather");
        foreach(var window in windows)
            WindowSystem.AddWindow(window);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        MediatorService.Subscribe<OpenWindow>(this, w =>
        {
            foreach(var window in WindowSystem.Windows)
                if (window.GetType() == w.WindowType)
                    window.IsOpen = true;
        });
        
        MediatorService.Subscribe<ToggleWindow>(this, w =>
        {
            foreach(var window in WindowSystem.Windows)
                if (window.GetType() == w.WindowType)
                    window.IsOpen = !window.IsOpen;
        });
        
        UiBuilder.Draw += Draw;
        UiBuilder.OpenMainUi += OpenMainUi;
        UiBuilder.OpenConfigUi += OpenConfigUi;
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken cancellationToken)
    {
        UiBuilder.Draw -= Draw;
        UiBuilder.OpenMainUi -= OpenMainUi;
        UiBuilder.OpenConfigUi -= OpenConfigUi;
        return Task.CompletedTask;
    }
    
    private void Draw()
    {
        WindowSystem.Draw();
    }

    public void OpenMainUi()
    {
        MediatorService.Publish(new OpenWindow(typeof(MainWindow)));
    }

    public void OpenConfigUi()
    {
        MediatorService.Publish(new OpenWindow(typeof(Overlay)));
    }
}
