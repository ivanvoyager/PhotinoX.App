using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Photino.NET;

namespace PhotinoX.App;

/// <summary>
/// A .NET PhotinoX application with registered services and configuration data.
/// </summary>
/// <remarks>
/// <see cref="PhotinoApp"/> provides the high-level application composition layer for
/// dependency injection, configuration, startup services, and main-window creation.
/// The native application lifetime and message loop are provided by the underlying
/// <see cref="PhotinoApplication"/>.
/// </remarks>
public sealed partial class PhotinoApp : IDisposable, IAsyncDisposable
{
    private readonly Func<PhotinoApp, PhotinoWindow>? _mainWindowFactory;
    private readonly Action<PhotinoApp>? _beforeDispose;
    private readonly ConfigurationManager _ownedConfiguration;
#if NET9_0_OR_GREATER
    private readonly Lock _lifecycleLock = new();
#else
    private readonly object _lifecycleLock = new();
#endif
    private TaskCompletionSource? _disposeCompletion;
    private int _isRunning;

    /// <summary>
    /// Creates an application.
    /// </summary>
    /// <param name="services">The application's root service provider.</param>
    /// <param name="application">The underlying Photino application.</param>
    /// <param name="configuration">
    /// The configuration owned by the application. It is passed for lifetime management only and is disposed
    /// after <paramref name="services"/>, so services can still read configuration values while they are being
    /// disposed. <see cref="Configuration"/> continues to resolve <see cref="IConfiguration"/> from
    /// <paramref name="services"/>.
    /// </param>
    /// <param name="mainWindowFactory">The optional main-window factory.</param>
    /// <param name="beforeDispose">The optional callback invoked before disposal.</param>
    internal PhotinoApp(
        IServiceProvider services,
        PhotinoApplication application,
        ConfigurationManager configuration,
        Func<PhotinoApp, PhotinoWindow>? mainWindowFactory = null,
        Action<PhotinoApp>? beforeDispose = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(configuration);

        Services = services;
        Application = application;
        _ownedConfiguration = configuration;
        _mainWindowFactory = mainWindowFactory;
        _beforeDispose = beforeDispose;
    }

    /// <summary>
    /// Gets the application's configured services.
    /// </summary>
    public IServiceProvider Services { get; }

    /// <summary>
    /// Gets the application's configured <see cref="IConfiguration"/>.
    /// </summary>
    public IConfiguration Configuration => Services.GetRequiredService<IConfiguration>();

    /// <summary>
    /// Gets information about the application's environment.
    /// </summary>
    public PhotinoEnvironment Environment => Services.GetRequiredService<PhotinoEnvironment>();

    /// <summary>
    /// Gets the underlying Photino application.
    /// </summary>
    public PhotinoApplication Application { get; }

    /// <summary>
    /// Gets the dispatcher associated with the underlying Photino application.
    /// </summary>
    public PhotinoDispatcher Dispatcher => Application.Dispatcher;

    /// <summary>
    /// Gets the application's main window.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the main window has not been created yet.
    /// </exception>
    public PhotinoWindow MainWindow => Application.MainWindow ?? ThrowMainWindowNotCreated();

    /// <summary>
    /// Gets a value indicating whether the application message loop is running.
    /// </summary>
    internal bool IsRunning => Volatile.Read(ref _isRunning) != 0;

    /// <summary>
    /// Gets a value indicating whether the application has started disposal.
    /// </summary>
    /// <remarks>
    /// The check rejects new work started after disposal begins; it does not synchronize work that is
    /// already running concurrently with disposal.
    /// </remarks>
    internal bool IsDisposed => Volatile.Read(ref _disposeCompletion) is not null;

    /// <summary>
    /// Creates the main window through the configured main-window factory.
    /// </summary>
    /// <returns>The created main window.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when the application has already been disposed.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no main-window factory has been configured.</exception>
    private PhotinoWindow CreateMainWindow()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (_mainWindowFactory is null)
            ThrowMainWindowNotConfigured();

        return _mainWindowFactory(this);
    }

    /// <summary>
    /// Initializes registered application initialization services using the root service provider.
    /// </summary>
    /// <remarks>
    /// Called by <see cref="PhotinoAppBuilder.Build"/> when <see cref="PhotinoAppOptions.InitializeAppServices"/> is enabled.
    /// </remarks>
    internal void InitializeAppServices()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        var initServices = Services.GetServices<IPhotinoInitializeService>();

        foreach (var instance in initServices)
            instance.Initialize(Services);
    }

    /// <summary>
    /// Runs the application with the specified main window, or creates one using the configured main-window factory.
    /// </summary>
    /// <param name="mainWindow">
    /// The main window to run, or <see langword="null"/> to use the configured main-window factory.
    /// </param>
    /// <returns>
    /// The application exit code.
    /// </returns>
    /// <exception cref="ObjectDisposedException">
    /// Thrown when the application has already been disposed.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="mainWindow"/> is <see langword="null"/> and no main-window factory has been configured.
    /// </exception>
    public int Run(PhotinoWindow? mainWindow = null)
    {
        TryBeginRun();

        try
        {
            mainWindow ??= CreateMainWindow();
            return Application.Run(mainWindow);
        }
        finally
        {
            EndRun();
        }
    }

    /// <summary>
    /// Releases the resources used by the application.
    /// </summary>
    /// <remarks>
    /// Disposal invokes the before-dispose callbacks, disposes the application services, and then disposes the
    /// configuration owned by the application. Concurrent calls wait for the disposal that is already in progress
    /// to complete and observe the same failure. If more than one step fails, every exception is preserved in an
    /// <see cref="AggregateException"/>. Do not call <see cref="Dispose"/> or synchronously wait for
    /// <see cref="DisposeAsync"/> from a callback registered with <see cref="PhotinoAppBuilder.ConfigureBeforeDispose"/>:
    /// disposal is already in progress, and waiting for it from that callback would deadlock.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the application is running. Disposal does not change the application state in that case.
    /// </exception>
    public void Dispose()
    {
        if (!TryBeginDispose(out var completion))
        {
            completion.Task.GetAwaiter().GetResult();
            return;
        }

        List<Exception>? exceptions = null;

        try
        {
            _beforeDispose?.Invoke(this);
        }
        catch (Exception ex)
        {
            (exceptions ??= []).Add(ex);
        }

        try
        {
            (Services as IDisposable)?.Dispose();
        }
        catch (Exception ex)
        {
            (exceptions ??= []).Add(ex);
        }

        try
        {
            _ownedConfiguration.Dispose();
        }
        catch (Exception ex)
        {
            (exceptions ??= []).Add(ex);
        }

        CompleteDisposal(completion, exceptions);

        completion.Task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Asynchronously releases the resources used by the application.
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous dispose operation.
    /// </returns>
    /// <remarks>
    /// Disposal invokes the before-dispose callbacks, disposes the application services, and then disposes the
    /// configuration owned by the application. Concurrent calls return and await the same in-flight disposal task
    /// and observe the same failure. If synchronous disposal is already in progress, the returned task completes
    /// when that disposal finishes. If more than one step fails, every exception is preserved in an
    /// <see cref="AggregateException"/>.
    /// Do not call <see cref="Dispose"/> or synchronously wait for <see cref="DisposeAsync"/> from a callback
    /// registered with <see cref="PhotinoAppBuilder.ConfigureBeforeDispose"/>: disposal is already in progress,
    /// and waiting for it from that callback would deadlock.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the application is running. Disposal does not change the application state in that case.
    /// </exception>
    public ValueTask DisposeAsync()
    {
        if (!TryBeginDispose(out var completion))
            return new ValueTask(completion.Task);

        _ = DisposeAsyncCore(completion);
        return new ValueTask(completion.Task);
    }

    /// <summary>
    /// Moves the application into the running state.
    /// </summary>
    /// <remarks>
    /// The running and disposing transitions share one lock, so starting the message loop and starting
    /// disposal are mutually exclusive: whichever transition wins first is observed by the other one.
    /// <see cref="Run"/> calls this method before touching native resources; tests use it together with
    /// <see cref="EndRun"/> to exercise lifecycle guards without starting the native message loop.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">Thrown when disposal has already started.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the application is already running.</exception>
    internal void TryBeginRun()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            ThrowIfAlreadyRunning();

            Volatile.Write(ref _isRunning, 1);
        }
    }

    /// <summary>
    /// Moves the application back to the idle state after the message loop exits.
    /// </summary>
    internal void EndRun()
    {
        Volatile.Write(ref _isRunning, 0);
    }

    /// <summary>
    /// Starts a single application disposal operation or returns the completion of the operation already in progress.
    /// </summary>
    /// <param name="completion">
    /// The completion source of the application disposal, whether this call started it or not. The caller must
    /// complete it only when the method returns <see langword="true"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the caller must start disposal and complete <paramref name="completion"/>;
    /// otherwise, <see langword="false"/> when disposal was already started.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the application is running. Disposal does not change the application state in that case.
    /// </exception>
    private bool TryBeginDispose(out TaskCompletionSource completion)
    {
        lock (_lifecycleLock)
        {
            if (_disposeCompletion is not null)
            {
                completion = _disposeCompletion;
                return false;
            }

            ThrowIfDisposingWhileRunning();

            completion = _disposeCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return true;
        }
    }

    /// <summary>
    /// Runs asynchronous disposal and completes the shared disposal task.
    /// </summary>
    /// <param name="completion">The completion source published by <see cref="TryBeginDispose"/>.</param>
    private async Task DisposeAsyncCore(TaskCompletionSource completion)
    {
        List<Exception>? exceptions = null;

        try
        {
            _beforeDispose?.Invoke(this);
        }
        catch (Exception ex)
        {
            (exceptions ??= []).Add(ex);
        }

        try
        {
            if (Services is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            else
                (Services as IDisposable)?.Dispose();
        }
        catch (Exception ex)
        {
            (exceptions ??= []).Add(ex);
        }

        try
        {
            _ownedConfiguration.Dispose();
        }
        catch (Exception ex)
        {
            (exceptions ??= []).Add(ex);
        }

        CompleteDisposal(completion, exceptions);
    }

    /// <summary>
    /// Completes the application disposal with the failures collected from the disposal steps.
    /// </summary>
    /// <param name="completion">The completion source of the application disposal.</param>
    /// <param name="exceptions">
    /// The failures observed while disposing, in disposal order, or <see langword="null"/> when every step
    /// succeeded.
    /// </param>
    /// <remarks>
    /// A single failure is reported as the original exception object. Multiple failures are reported as an
    /// <see cref="AggregateException"/> that preserves each step's exception without unwrapping it.
    /// </remarks>
    private static void CompleteDisposal(TaskCompletionSource completion, List<Exception>? exceptions)
    {
        if (exceptions is null)
            completion.SetResult();
        else if (exceptions.Count == 1)
            completion.SetException(exceptions[0]);
        else
            completion.SetException(new AggregateException($"Disposing the {typeof(PhotinoApp).Name} failed.", exceptions));
    }
}
