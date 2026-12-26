using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photino.NET;

namespace PhotinoX.App;

/// <summary>
/// A builder for PhotinoX cross-platform applications and services.
/// </summary>
public sealed class PhotinoAppBuilder
{
    private readonly ServiceCollection _services = [];
    private readonly ConfigurationManager _configuration = new();
    private readonly Lazy<PhotinoEnvironment> _environment;

    private bool _initializeAppServices;
    private int _buildStarted;

    private Func<IServiceProvider>? _createServiceProvider;
    private Action<PhotinoApplication>? _configureApplication;
    private Action<PhotinoApp>? _beforeDispose;
    private Func<PhotinoApp, PhotinoWindow>? _mainWindowFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhotinoAppBuilder"/> class.
    /// </summary>
    /// <param name="appOptions">The application options that configure initialization services and the environment.</param>
    /// <param name="useDefaults">
    /// <see langword="true"/> to apply the default configuration (appsettings.json, environment variables,
    /// command-line arguments, logging, and settings binding); otherwise, <see langword="false"/> to start with an
    /// empty configuration.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="appOptions"/> is <see langword="null"/>.</exception>
    internal PhotinoAppBuilder(PhotinoAppOptions appOptions, bool useDefaults = true)
    {
        ArgumentNullException.ThrowIfNull(appOptions);

        // The builder owns the configuration until Build() succeeds; the instance registration keeps the
        // container from disposing it, so ownership is transferred to the application only on a successful build.
        Services.AddSingleton<IConfiguration>(_configuration);

        var environment = new Lazy<PhotinoEnvironment>(() => CreateEnvironment(appOptions, useDefaults));
        Services.AddSingleton(sp => environment.Value);
        _environment = environment;

        _initializeAppServices = appOptions.InitializeAppServices;

        if (useDefaults)
        {
            this.UseDefaults(appOptions);
        }

        Debug.Assert(_environment.IsValueCreated == false);
    }

    /// <summary>
    /// A collection of services for the application to compose. This is useful for adding user provided or framework provided services.
    /// </summary>
    public IServiceCollection Services => _services;

    /// <summary>
    /// A collection of configuration providers for the application to compose. This is useful for adding new configuration sources and providers.
    /// </summary>
    public ConfigurationManager Configuration => _configuration;

    /// <summary>
    /// Information about the environment an application is running in.
    /// </summary>
    public PhotinoEnvironment Environment => _environment.Value;

    /// <summary>
    /// A collection of logging providers for the application to compose. This is useful for adding new logging providers.
    /// </summary>
    public ILoggingBuilder Logging
    {
        get
        {
            return field ??= InitializeLogging();

            ILoggingBuilder InitializeLogging()
            {
                // if someone accesses the Logging builder, ensure Logging has been initialized.
                Services.AddLogging();
                return new LoggingBuilder(Services);
            }
        }
    }

    /// <summary>
    /// Creates the application environment from options and, when defaults are enabled, from configuration values.
    /// </summary>
    /// <param name="appOptions">
    /// The application options providing explicit content root, web root, environment name, and application name.
    /// </param>
    /// <param name="useDefaults">
    /// <see langword="true"/> to fall back to configuration values and default names; otherwise, <see langword="false"/>
    /// to use the option values only.
    /// </param>
    /// <returns>The resolved application environment.</returns>
    private PhotinoEnvironment CreateEnvironment(PhotinoAppOptions appOptions, bool useDefaults)
    {
        string contentRootPath, webRootPath;
        if (useDefaults)
        {
            contentRootPath = PathResolver.ResolveContentRootPath(
                !string.IsNullOrWhiteSpace(appOptions.ContentRootPath)
                    ? appOptions.ContentRootPath
                    : Configuration["PhotinoX:ContentRootPath"] ?? AppContext.BaseDirectory,
                AppContext.BaseDirectory);

            webRootPath = PathResolver.ResolveWebRootPath(
                !string.IsNullOrWhiteSpace(appOptions.WebRootPath)
                    ? appOptions.WebRootPath
                    : Configuration["PhotinoX:WebRootPath"],
                contentRootPath);
            return new PhotinoEnvironment
            {
                EnvironmentName = appOptions.GetEnvironmentName(Configuration["PhotinoX:EnvironmentName"] ?? "Production"),
                ApplicationName = appOptions.GetApplicationName(Configuration["PhotinoX:ApplicationName"] ?? "PhotinoX"),
                ContentRootPath = contentRootPath,
                WebRootPath = webRootPath
            };
        }

        contentRootPath = PathResolver.ResolveContentRootPath(appOptions.ContentRootPath, AppContext.BaseDirectory);
        webRootPath = PathResolver.ResolveWebRootPath(appOptions.WebRootPath, contentRootPath);

        return new PhotinoEnvironment
        {
            EnvironmentName = appOptions.GetEnvironmentName(),
            ApplicationName = appOptions.GetApplicationName(),
            ContentRootPath = contentRootPath,
            WebRootPath = webRootPath
        };
    }

    /// <summary>
    /// Configures the service provider factory used to create the application's root service provider.
    /// </summary>
    /// <typeparam name="TBuilder">The type of builder used by the service provider factory.</typeparam>
    /// <param name="factory">The service provider factory.</param>
    /// <param name="configure">An optional delegate used to configure the factory-specific builder.</param>
    /// <returns>The current <see cref="PhotinoAppBuilder"/>.</returns>
    public PhotinoAppBuilder ConfigureContainer<TBuilder>(IServiceProviderFactory<TBuilder> factory, Action<TBuilder>? configure = null) where TBuilder : notnull
    {
        ArgumentNullException.ThrowIfNull(factory);

        _createServiceProvider = () =>
        {
            var container = factory.CreateBuilder(Services);
            configure?.Invoke(container);
            return factory.CreateServiceProvider(container);
        };

        return this;
    }

    /// <summary>
    /// Configures the underlying <see cref="PhotinoApplication"/> before the application is built.
    /// </summary>
    /// <param name="configureApplication">A delegate used to configure the underlying application.</param>
    /// <returns>The current <see cref="PhotinoAppBuilder"/>.</returns>
    public PhotinoAppBuilder ConfigureApplication(Action<PhotinoApplication> configureApplication)
    {
        ArgumentNullException.ThrowIfNull(configureApplication);
        _configureApplication += configureApplication;
        return this;
    }
    /// <summary>
    /// Configures a callback invoked before the application's service provider is disposed.
    /// </summary>
    /// <param name="callback">
    /// The callback to invoke before disposing the application services.
    /// </param>
    /// <returns>The current <see cref="PhotinoAppBuilder"/>.</returns>
    /// <remarks>
    /// Callbacks are invoked in registration order when <see cref="PhotinoApp.Dispose"/> or
    /// <see cref="PhotinoApp.DisposeAsync"/> is called. Application services remain available
    /// while callbacks are executing. If a callback throws an exception, subsequent callbacks
    /// are not invoked, but the service provider is still disposed. If more than one disposal step
    /// fails, every exception is preserved in an <see cref="AggregateException"/>.
    /// Callbacks must not call <see cref="PhotinoApp.Dispose"/> or synchronously wait for
    /// <see cref="PhotinoApp.DisposeAsync"/> on the same application: disposal is already in progress,
    /// and waiting for it from a callback would deadlock.
    /// </remarks>
    public PhotinoAppBuilder ConfigureBeforeDispose(Action<PhotinoApp> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _beforeDispose += callback;
        return this;
    }

    /// <summary>
    /// Configures whether application initialization services are executed during build.
    /// </summary>
    /// <param name="enabled">
    /// <see langword="true"/> to execute registered <see cref="IPhotinoInitializeService"/> instances during build; otherwise, <see langword="false"/>.
    /// </param>
    /// <returns>The current <see cref="PhotinoAppBuilder"/>.</returns>
    public PhotinoAppBuilder UseAppServicesInitialization(bool enabled = true)
    {
        _initializeAppServices = enabled;
        return this;
    }

    /// <summary>
    /// Configures the factory used to create the application's main window.
    /// </summary>
    /// <param name="factory">
    /// A factory that creates the main <see cref="PhotinoWindow"/> using the built <see cref="PhotinoApp"/>.
    /// </param>
    /// <returns>The current <see cref="PhotinoAppBuilder"/>.</returns>
    public PhotinoAppBuilder UseMainWindow(Func<PhotinoApp, PhotinoWindow> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _mainWindowFactory = factory;
        return this;
    }

    /// <summary>
    /// Builds the <see cref="PhotinoApp"/>. The builder is single-use.
    /// </summary>
    /// <returns>A configured <see cref="PhotinoApp"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the builder has already been built or the underlying <see cref="PhotinoApplication"/> instance
    /// has already been created in the current process.
    /// </exception>
    /// <remarks>
    /// The builder owns the <see cref="ConfigurationManager"/> until the build succeeds. On success, ownership
    /// is transferred to the returned application, which disposes the configuration after the application
    /// services. The configuration is registered as an externally owned service instance, so the service provider
    /// (including a custom container) never disposes it. If the build fails, the builder disposes the configuration
    /// it owns.
    /// </remarks>
    public PhotinoApp Build()
    {
        if (Interlocked.CompareExchange(ref _buildStarted, 1, 0) != 0)
            ThrowBuilderAlreadyBuilt();

        IServiceProvider? serviceProvider = null;
        PhotinoApplication? application = null;
        PhotinoApp? app = null;

        try
        {
            ConfigureDefaultLogging();

            serviceProvider = _createServiceProvider is not null
                ? _createServiceProvider()
                : _services.BuildServiceProvider(new ServiceProviderOptions
                {
                    ValidateScopes = Environment.IsDevelopment,
                    ValidateOnBuild = Environment.IsDevelopment
                });

            // Mark the service collection as read-only to prevent future modifications
            _services.MakeReadOnly();

            var appSettings = serviceProvider.GetService<IOptions<PhotinoAppSettings>>()?.Value;

            if (!string.IsNullOrWhiteSpace(appSettings?.Runtime.WebView2RuntimePath))
                PhotinoApplication.SetWebView2RuntimePath(appSettings.Runtime.WebView2RuntimePath);

            application = new PhotinoApplication();
            ConfigureApplication(application, appSettings);

            app = new PhotinoApp(serviceProvider, application, _configuration, _mainWindowFactory, _beforeDispose);

            // Initialize application services that need access to the built root service provider.
            if (_initializeAppServices)
                app.InitializeAppServices();

            return app;
        }
        catch (Exception)
        {
            SafeDispose(serviceProvider, application, app);
            throw;
        }
    }

    private void SafeDispose(
        IServiceProvider? serviceProvider,
        PhotinoApplication? application,
        PhotinoApp? app)
    {
        try
        {
            if (app is not null)
                app.Dispose();
            else if (serviceProvider is IAsyncDisposable asyncDisposable)
                asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
            else
                (serviceProvider as IDisposable)?.Dispose();
        }
        catch (Exception ex)
        {
            TraceSafeDisposeFailure(ex);
        }

        try
        {
            // The configuration is registered as an externally owned instance, so the service provider never
            // disposes it. The application owns it once created; otherwise the builder disposes it.
            if (app is null)
                _configuration.Dispose();
        }
        catch (Exception ex)
        {
            TraceSafeDisposeFailure(ex);
        }

        try
        {
            application?.ResetCurrent();
        }
        catch (Exception ex)
        {
            TraceSafeDisposeFailure(ex);
        }

        static void TraceSafeDisposeFailure(Exception exception)
        {
            // Preserve the original build exception.
            var message = $"Exception during safe dispose: {exception}";
            Trace.WriteLine(message);
            Debug.Fail(message);
        }
    }

    private void ConfigureApplication(PhotinoApplication application, PhotinoAppSettings? appSettings)
    {
        if (!string.IsNullOrWhiteSpace(appSettings?.ApplicationName))
            application.Name = appSettings.ApplicationName;

        if (appSettings?.NotificationsEnabled is { } notificationsEnabled)
            application.NotificationsEnabled = notificationsEnabled;

        if (!string.IsNullOrWhiteSpace(appSettings?.NotificationRegistrationId))
            application.NotificationRegistrationId = appSettings.NotificationRegistrationId;

        _configureApplication?.Invoke(application);
    }

    private void ConfigureDefaultLogging()
    {
        // By default, if no one else has configured logging, add a "no-op" LoggerFactory
        // and Logger services with no providers. This way when components try to get an
        // ILogger<> from the IServiceProvider, they don't get 'null'.
        Services.TryAdd(ServiceDescriptor.Singleton<ILoggerFactory, NullLoggerFactory>());
        Services.TryAdd(ServiceDescriptor.Singleton(typeof(ILogger<>), typeof(NullLogger<>)));
    }

    private sealed record LoggingBuilder(IServiceCollection Services) : ILoggingBuilder;

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowBuilderAlreadyBuilt()
    {
        throw new InvalidOperationException("This PhotinoAppBuilder has already been built.");
    }
}
