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
#if NET9_0_OR_GREATER
    private readonly Lock _lifecycleLock = new();
#else
    private readonly object _lifecycleLock = new();
#endif
    private TaskCompletionSource? _disposeCompletion;
    private int _isRunning;

    internal PhotinoApp(
        IServiceProvider services,
        PhotinoApplication application,
        Func<PhotinoApp, PhotinoWindow>? mainWindowFactory = null,
        Action<PhotinoApp>? beforeDispose = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(application);

        Services = services;
        Application = application;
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
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            ThrowIfAlreadyRunning();

            Volatile.Write(ref _isRunning, 1);
        }

        try
        {
            mainWindow ??= CreateMainWindow();
            return Application.Run(mainWindow);
        }
        finally
        {
            lock (_lifecycleLock)
                Volatile.Write(ref _isRunning, 0);
        }
    }

    /// <summary>
    /// Releases the resources used by the application.
    /// </summary>
    /// <remarks>
    /// Concurrent calls wait for the disposal that is already in progress to complete and observe the same
    /// failure. If both the before-dispose callback and service disposal fail, both exceptions are preserved in
    /// an <see cref="AggregateException"/>. Do not call <see cref="Dispose"/> or synchronously wait for
    /// <see cref="DisposeAsync"/> from a callback registered with <see cref="PhotinoAppBuilder.ConfigureBeforeDispose"/>:
    /// disposal is already in progress, and waiting for it from that callback would deadlock.
    /// </remarks>
    public void Dispose()
    {
        if (!TryBeginDispose(out var completion))
        {
            completion.Task.GetAwaiter().GetResult();
            return;
        }

        Exception? exception = null;

        try
        {
            _beforeDispose?.Invoke(this);
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        try
        {
            (Services as IDisposable)?.Dispose();
        }
        catch (Exception ex)
        {
            exception = exception is null
                ? ex
                : new AggregateException("Disposing the Photino application failed.", exception, ex);
        }

        if (exception is not null)
            completion.SetException(exception);
        else
            completion.SetResult();

        completion.Task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Asynchronously releases the resources used by the application.
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous dispose operation.
    /// </returns>
    /// <remarks>
    /// Concurrent calls return and await the same in-flight disposal task and observe the same failure.
    /// If synchronous disposal is already in progress, the returned task completes when that disposal finishes.
    /// If both the before-dispose callback and service disposal fail, both exceptions are preserved in an
    /// <see cref="AggregateException"/>.
    /// Do not call <see cref="Dispose"/> or synchronously wait for <see cref="DisposeAsync"/> from a callback
    /// registered with <see cref="PhotinoAppBuilder.ConfigureBeforeDispose"/>: disposal is already in progress,
    /// and waiting for it from that callback would deadlock.
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        if (!TryBeginDispose(out var completion))
            return new ValueTask(completion.Task);

        _ = DisposeAsyncCore(completion);
        return new ValueTask(completion.Task);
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
        Exception? exception = null;

        try
        {
            _beforeDispose?.Invoke(this);
        }
        catch (Exception ex)
        {
            exception = ex;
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
            exception = exception is null
                ? ex
                : new AggregateException("Disposing the Photino application failed.", exception, ex);
        }

        if (exception is not null)
            completion.SetException(exception);
        else
            completion.SetResult();
    }
}
