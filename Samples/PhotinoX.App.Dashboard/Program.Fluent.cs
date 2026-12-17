using Microsoft.Extensions.DependencyInjection;
using Photino.NET;
using PhotinoX.App;
using PhotinoX.App.Dashboard;

using var app = PhotinoApp.CreateBuilder(args)
    .ConfigureServices(services =>
    {
        services.AddSingleton<DashboardState>();
        services.AddSingleton<DashboardSnapshotService>();
        services.AddSingleton<DashboardMessageHandler>();
        services.AddSingleton<IPhotinoInitializeService, DashboardInitializer>();
    })
    .UseMainWindow(app =>
    {
        return new PhotinoWindow()
            .ApplySettings(app.GetMainWindowConfiguration(), app.Environment)
            .SetMenu(DashboardMenu.BuildMainWindowMenu())
            .RegisterWebMessageReceivedHandler((sender, args) =>
            {
                if (sender is not PhotinoWindow sourceWindow)
                    throw new InvalidOperationException("Web message sender is not a PhotinoWindow.");

                var handler = app.Services.GetRequiredService<DashboardMessageHandler>();
                handler.Handle(app, sourceWindow, args.Message);
            })
            .RegisterNewWindowRequestedHandler((_, args) =>
            {
                if (Path.GetFileName(args.Uri.AbsolutePath).Equals("details.html"))
                {
                    var handler = app.Services.GetRequiredService<DashboardMessageHandler>();
                    handler.OpenDetailsWindow(app);
                }
            });
    })
    .ConfigureApplication(application => application
        .SetShutdownMode(PhotinoShutdownMode.OnMainWindowClose)
        .SetMainMenu(DashboardMenu.BuildApplicationMenu()))
    .Build();

app.Application.MenuItemInvoked += (_, eventArgs) =>
{
    switch (eventArgs.ItemId)
    {
        case DashboardMenu.OpenDetailsId:
            app.Services.GetRequiredService<DashboardMessageHandler>().OpenDetailsWindow(app);
            break;

        case DashboardMenu.CloseDetailsId:
            app.Services.GetRequiredService<DashboardMessageHandler>().CloseDetailsWindow();
            break;
    }
};

return app.Run();