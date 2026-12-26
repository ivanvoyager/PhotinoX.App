[![PhotinoX Logo](https://raw.githubusercontent.com/ivanvoyager/PhotinoX/refs/heads/master/assets/photinox-logo.png)](https://github.com/ivanvoyager/PhotinoX)

# PhotinoX.App

[![NuGet Version](https://img.shields.io/nuget/v/PhotinoX.App.svg)](https://www.nuget.org/packages/PhotinoX.App)
[![Ask DeepWiki](https://img.shields.io/badge/Ask-DeepWiki-blue)](https://deepwiki.com/ivanvoyager/PhotinoX.App)
[![Build](https://github.com/ivanvoyager/PhotinoX.App/actions/workflows/build.yml/badge.svg)](https://github.com/ivanvoyager/PhotinoX.App/actions/workflows/build.yml)
[![License](https://img.shields.io/github/license/ivanvoyager/PhotinoX.App?label=license)](https://github.com/ivanvoyager/PhotinoX.App/blob/master/LICENSE)
[![NuGet Downloads](https://img.shields.io/nuget/dt/PhotinoX.App.svg)](https://www.nuget.org/packages/PhotinoX.App)

Application builder, dependency injection, configuration, logging, environment, and window settings APIs for [PhotinoX](https://github.com/ivanvoyager/PhotinoX) desktop applications.

`PhotinoX` provides the low-level native-first application, dispatcher, and window API. `PhotinoX.App` adds the application composition layer around it: services, configuration, logging, environment paths, initialization services, and reusable window settings.

`PhotinoX.App` also provides the application composition and lifetime foundation used by [PhotinoX.Blazor](https://github.com/ivanvoyager/PhotinoX.Blazor).

### Package architecture

```text
PhotinoX.Native
└── PhotinoX
    └── PhotinoX.App
        └── PhotinoX.Blazor
```

Each layer builds on the previous one:

- `PhotinoX.Native` provides the native window and WebView runtime.
- `PhotinoX` exposes the managed application, dispatcher, and window APIs.
- `PhotinoX.App` adds application composition, configuration, services, and lifetime management.
- `PhotinoX.Blazor` adds Blazor application and window hosting.

### Features

- Service registration through `IServiceCollection`
- Configuration through `ConfigurationManager`
- Logging through `ILoggingBuilder`
- Application environment through `PhotinoEnvironment`
- Main-window factory support
- Underlying `PhotinoApplication` configuration
- Application initialization services
- Bindable `PhotinoX` settings from configuration
- Default and named window configuration
- Callbacks before application services are disposed
- Synchronous and asynchronous application disposal
- Native AOT-friendly configuration binding

## Quick start

Configuration can be provided from `appsettings.json`, environment variables, command-line arguments, or directly through the builder:

```csharp
var builder = PhotinoApp.CreateBuilder(args);

builder.Configuration["PhotinoX:WebRootPath"] = "wwwroot";
builder.Configuration["PhotinoX:MainWindow:Window:Title"] = "PhotinoX.App";
builder.Configuration["PhotinoX:MainWindow:Window:Width"] = "900";
builder.Configuration["PhotinoX:MainWindow:Window:Height"] = "600";
builder.Configuration["PhotinoX:MainWindow:Window:StartUrl"] = "index.html";

builder.UseMainWindow(app =>
{
    return new PhotinoWindow()
        .ApplySettings(app.GetMainWindowConfiguration(), app.Environment);
});

using var app = builder.Build();
return app.Run();
```

`Build()` creates the application and its root service provider and can be called only once per builder. `Run()` only runs the native application message loop and does not dispose the application. The caller must dispose the built application by using `using`, `await using`, `Dispose()`, or `DisposeAsync()`.

## Application builder

`PhotinoAppBuilder` is the main composition object.

It provides:

- `Services`
- `Configuration`
- `Environment`
- `Logging`
- `ConfigureApplication(...)`
- `ConfigureBeforeDispose(...)`
- `ConfigureContainer(...)`
- `UseMainWindow(...)`
- `UseAppServicesInitialization(...)`


The builder configures services, the underlying `PhotinoApplication`, the main-window factory, application initialization, pre-disposal callbacks, and custom service-provider creation.

`PhotinoApp` is not exposed through a process-wide static accessor: keep the instance returned by `Build()` and obtain application services through `app.Services` or dependency injection. Do not access `PhotinoApplication.Current` before `Build()`, because it creates the underlying `PhotinoApplication` instance and prevents the builder from creating its own application.

Example using the `appsettings.json` configuration shown below:

```csharp
var builder = PhotinoApp.CreateBuilder(args);

builder.ConfigureApplication(application =>
{
    application.ShutdownMode = PhotinoShutdownMode.OnMainWindowClose;

    application.ShutdownRequested += (_, e) =>
    {
        if (e.Reason == PhotinoShutdownRequestReason.Application)
        {
            // e.Cancel = true;
        }
    };
});

builder.UseMainWindow(app =>
{
    return new PhotinoWindow()
        .ApplySettings(app.GetMainWindowConfiguration(), app.Environment);
});

using var app = builder.Build();
return app.Run();
```

### Application lifetime

`PhotinoApp.Run()` runs the native application message loop. It does not dispose the application when the message loop exits.

`PhotinoAppBuilder.Build()` is single-use: a second call on the same builder, including after a failed build, throws `InvalidOperationException`.

The built application enforces these lifetime rules:

- `Run()` throws `ObjectDisposedException` after disposal has started.
- `Dispose()` and `DisposeAsync()` are idempotent; repeated calls do not dispose services again.
- Concurrent `Dispose()` and `DisposeAsync()` calls wait for the disposal already in progress and observe the same failure.
- Disposing while `Run()` is active throws `InvalidOperationException`. Dispose the application after the message loop returns.

Use synchronous disposal:

```csharp
using var app = builder.Build();
return app.Run();
```

Use asynchronous disposal when the application or registered services require asynchronous cleanup:

```csharp
await using var app = builder.Build();
return app.Run();
```

Code that needs to run before application services are disposed can be registered through the builder:

```csharp
builder.ConfigureBeforeDispose(app =>
{
    var service = app.Services.GetRequiredService<MyService>();
    service.SaveState();
});
```

Callbacks are invoked in registration order. Application services remain available while callbacks execute. If a callback throws, subsequent callbacks are not invoked, but the root service provider is still disposed. If exactly one disposal step fails, its exception is reported unchanged. If more than one step fails, every exception is preserved in an `AggregateException` without unwrapping step exceptions (an `AggregateException` thrown by a step stays as one inner exception).

Disposal runs the before-dispose callbacks, disposes the application services, and then disposes the configuration created by the builder. The builder owns that `ConfigurationManager` until `Build()` succeeds and transfers ownership to the application; the builder registers it as a ready `IConfiguration` instance, so the service provider (including custom containers) does not dispose it. The application receives the configuration only for lifetime management: `PhotinoApp.Configuration` still resolves `IConfiguration` from the services, so a registration added by the application overrides it. If `Build()` fails, the builder disposes the configuration it owns.

Callbacks must not call `Dispose()` or synchronously wait for `DisposeAsync()` on the same application: disposal is already in progress, and waiting for it from a callback would deadlock.

## Configuration

`PhotinoApp.CreateBuilder(args)` creates a builder with common defaults:

- `appsettings.json`
- `appsettings.{EnvironmentName}.json`
- environment variables
- command-line arguments
- `PhotinoAppSettings` binding from the `PhotinoX` section
- console logging
- `IConfiguration` registration
- `PhotinoEnvironment` registration

The default configuration section is:

```text
PhotinoX
```

### appsettings.json

```json
{
  "PhotinoX": {
    "ApplicationName": "PhotinoX App",
    "WebRootPath": "wwwroot",

    "WindowDefaults": {
      "Window": {
        "Width": 900,
        "Height": 600,
        "CenterOnInitialize": true,
        "Resizable": true
      },
      "Browser": {
        "ZoomEnabled": true,
        "Zoom": 100,
        "DevToolsEnabled": true,
        "ContextMenuEnabled": true,
        "BrowserAcceleratorKeysEnabled": true,
        "GeneralAutofillEnabled": true,
        "PasswordAutosaveEnabled": false,
        "ReputationCheckingRequired": true
      }
    },

    "MainWindow": {
      "Window": {
        "Title": "PhotinoX App",
        "StartUrl": "index.html"
      }
    },

    "Windows": {
      "Settings": {
        "Window": {
          "Title": "Settings",
          "Width": 700,
          "Height": 500,
          "StartUrl": "settings.html"
        }
      }
    },

    "Runtime": {
      "WebView2RuntimePath": null
    }
  }
}
```

The `PhotinoX` configuration section is bound to `PhotinoAppSettings` and uses this shape:

```text
PhotinoX
├── ApplicationName
├── ContentRootPath
├── WebRootPath
├── NotificationsEnabled
├── NotificationRegistrationId
├── Runtime
├── WindowDefaults
├── MainWindow
└── Windows[name]
```

### Window configuration

Window configuration uses a default plus override model.

For the main window:

```text
WindowDefaults + MainWindow
```

For a named window:

```text
WindowDefaults + Windows[name]
```

Get the effective main window configuration:

```csharp
var configuration = app.GetMainWindowConfiguration();
```

Get a named window configuration:

```csharp
var configuration = app.GetWindowConfiguration("Settings");
```

Apply a full window configuration:

```csharp
var window = new PhotinoWindow().ApplySettings(configuration, app.Environment);
```

Linux chromeless window settings can be configured for default, main, and named windows:

```json
{
  "PhotinoX": {
    "MainWindow": {
      "Linux": {
        "ChromelessDragRegionHeight": 44,
        "ChromelessDragRegionLeftInset": 0,
        "ChromelessDragRegionTopInset": 0,
        "ChromelessDragRegionRightInset": 120,
        "ChromelessResizeBorderThickness": 8
      }
    }
  }
}
```

These settings configure the initial Linux chromeless drag region and resize border before native window initialization. Dynamic drag and no-drag regions can be configured after initialization through the underlying `PhotinoWindow` API.

## Environment

`PhotinoEnvironment` exposes `EnvironmentName`, `ApplicationName`, `ContentRootPath`, and `WebRootPath`.

Relative startup URLs can be resolved against `WebRootPath`:

```csharp
var resolved = app.Environment.ResolveStartUrl("index.html");
```

## Runtime settings

`PhotinoRuntimeSettings` contains runtime-level settings that are not per-window.

```json
{
  "PhotinoX": {
    "Runtime": {
      "WebView2RuntimePath": "runtimes/webview2"
    }
  }
}
```

`WebView2RuntimePath` is a Windows-only application-level setting for WebView2 fixed-version deployment. It is applied before application configuration callbacks and before windows are created.

## Application initialization services

`IPhotinoInitializeService` can be used for services that need access to the built root service provider before the application starts running.

```csharp
public sealed class MyInitializer : IPhotinoInitializeService
{
    public void Initialize(IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILogger<MyInitializer>>();
        logger.LogInformation("Application initialized.");
    }
}
```

Register it:

```csharp
builder.ConfigureServices(services =>
{
    services.AddSingleton<IPhotinoInitializeService, MyInitializer>();
});
```

By default, initialization services run during `PhotinoAppBuilder.Build()`.

Automatic initialization can be disabled:

```csharp
var builder = PhotinoApp.CreateBuilder(new PhotinoAppOptions
{
    Args = args,
    InitializeAppServices = false
});

// Equivalent:
// var builder = PhotinoApp.CreateBuilder(args)
//     .UseAppServicesInitialization(false);

using var app = builder.Build();
return app.Run();
```

When automatic initialization is disabled, `IPhotinoInitializeService` instances are not initialized during `Build()`.

## Services and logging

`PhotinoX.App` uses `Microsoft.Extensions.DependencyInjection`.

```csharp
builder.ConfigureServices(services =>
{
    services.AddSingleton<MyService>();
    services.AddSingleton<IPhotinoInitializeService, MyInitializer>();
});
```

The built app exposes the root service provider:

```csharp
using var app = builder.Build();

var service = app.Services.GetRequiredService<MyService>();
```

Default builder configuration enables console logging and reads settings from the `Logging` configuration section.

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft": "Warning"
    }
  }
}
```

Additional logging configuration can be applied through the builder:

```csharp
builder.Logging.AddFilter("MyApp", LogLevel.Debug);
```

Custom service-provider creation can be configured with `ConfigureContainer(...)`.

```csharp
builder.ConfigureContainer(factory, container =>
{
    // Configure container-specific builder.
});
```

## Ecosystem

`PhotinoX.App` does not replace the `PhotinoX` API. `PhotinoApplication` owns the native desktop lifetime, dispatcher, windows, and message loop. `PhotinoX.App` adds a lightweight application composition layer around it.

Use `PhotinoX` directly for minimal or fully manual applications. Use `PhotinoX.App` when the app needs a modern .NET-style startup model on top of `PhotinoX`.

- [**PhotinoX**](https://github.com/ivanvoyager/PhotinoX) - managed .NET wrapper around the native layer.
- [**PhotinoX.Cpp**](https://github.com/ivanvoyager/PhotinoX.Cpp) - a modern cross-platform C++20 desktop application framework built on native OS WebViews.
- [**PhotinoX.Native**](https://github.com/ivanvoyager/PhotinoX.Native) - native binaries for Windows/macOS/Linux.
- [**PhotinoX.Blazor**](https://github.com/ivanvoyager/PhotinoX.Blazor) - Blazor integration for building native desktop applications with PhotinoX.
- [**PhotinoX.Server**](https://github.com/ivanvoyager/PhotinoX.Server) - optional local static-file server for SPA and static web assets.
- [**PhotinoX.Samples**](https://github.com/ivanvoyager/PhotinoX.Samples) - sample projects showcasing common PhotinoX scenarios.

---

## Install

```bash
dotnet add package PhotinoX.App
```

`PhotinoX.App` depends on `PhotinoX`, which provides the managed API over the native WebView host.
> Package targets **net8.0; net9.0; net10.0; net11.0**.

## Samples

- [Samples](https://github.com/ivanvoyager/PhotinoX.App/tree/master/Samples)

## Requirements

- **.NET 10 & 11 SDK** (build)
- **Target frameworks:** `net8.0; net9.0; net10.0; net11.0`
- Runtime deps: see [**PhotinoX.Native**](https://www.nuget.org/packages/PhotinoX.Native) (`runtimes/<rid>/native/`)
- **Windows:** Microsoft Edge WebView2 Runtime  
  https://learn.microsoft.com/microsoft-edge/webview2/
- **macOS:** WKWebView (system WebKit)  
  https://developer.apple.com/documentation/webkit/wkwebview/
- **Linux:** WebKitGTK 4.1 runtime packages  
  https://webkitgtk.org/

## Build from source

```bash
dotnet restore src/PhotinoX.App/PhotinoX.App.csproj
dotnet build   src/PhotinoX.App/PhotinoX.App.csproj -c Release
dotnet pack    src/PhotinoX.App/PhotinoX.App.csproj -c Release -o artifacts
```
> CI: see [`.github/workflows/build.yml`](https://github.com/ivanvoyager/PhotinoX.App/blob/master/.github/workflows/build.yml) (build + pack + upload `.nupkg`/`.snupkg`).

## Contributing

Issues and PRs are welcome. Keep PRs focused, minimal, and consistent with the rest of PhotinoX.

## License

PhotinoX.App is licensed under **Apache-2.0**.