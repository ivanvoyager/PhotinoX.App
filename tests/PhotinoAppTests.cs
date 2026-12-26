using Autofac.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Photino.NET;

namespace PhotinoX.App.Tests;

[TestClass]
public sealed class PhotinoAppTests
{
    private static void ResetApplicationCurrent(PhotinoApp app)
    {
        app.Application.ResetCurrent();
    }

    [TestMethod]
    public void Application_ReturnsConfiguredApplication()
    {
        PhotinoApplication? configuredApplication = null;

        using var app = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureApplication(application =>
            {
                configuredApplication = application;
            })
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .Build();

        Assert.IsNotNull(configuredApplication);
        Assert.AreSame(configuredApplication, app.Application);
    }

    [TestMethod]
    public void Dispose_InvokesBeforeDisposeBeforeDisposingServices()
    {
        var events = new List<string>();

        var builder = PhotinoApp.CreateBuilder(useDefaults: false);

        builder.Services.AddSingleton(_ => new TrackedService(() => events.Add("ServicesDisposed")));
        builder.ConfigureBeforeDispose(_ => events.Add("BeforeDispose"));

        var app = builder
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .Build();

        _ = app.Services.GetRequiredService<TrackedService>();

        app.Dispose();

        Assert.AreSequenceEqual(["BeforeDispose", "ServicesDisposed"], events);
    }

    [TestMethod]
    public void Dispose_IsIdempotent()
    {
        var events = new List<string>();
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Services.AddSingleton(_ => new TrackedService(() => events.Add("ServicesDisposed")));
        builder.ConfigureBeforeDispose(_ => events.Add("BeforeDispose"));

        var app = builder
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .Build();

        _ = app.Services.GetRequiredService<TrackedService>();

        app.Dispose();
        app.Dispose();

        Assert.AreSequenceEqual(["BeforeDispose", "ServicesDisposed"], events);
    }

    [TestMethod]
    public void Run_AfterDispose_ThrowsObjectDisposedException()
    {
        var app = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .Build();

        app.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => app.Run());
    }

    [TestMethod]
    public void Dispose_DuringRun_ThrowsInvalidOperationException()
    {
        Exception? disposeException = null;

        var builder = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .UseMainWindow(app =>
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        app.Dispose();
                    }
                    catch (Exception ex)
                    {
                        disposeException = ex;
                    }
                });

                thread.Start();
                thread.Join();
                throw new RunAbortedException();
            });

        using var builtApp = builder.Build();

        Assert.ThrowsExactly<RunAbortedException>(() => builtApp.Run());
        Assert.IsTrue(disposeException is InvalidOperationException);
    }

    [TestMethod]
    public async Task Dispose_WhileRunning_ThrowsWithoutChangingState()
    {
        var app = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .Build();

        app.TryBeginRun();

        try
        {
            Assert.IsTrue(app.IsRunning);

            var syncException = Assert.ThrowsExactly<InvalidOperationException>(() => app.Dispose());
            Assert.AreEqual("The PhotinoApp cannot be disposed while it is running.", syncException.Message);

            var asyncException = await Assert.ThrowsAsync<InvalidOperationException>(
                () => app.DisposeAsync().AsTask());
            Assert.AreEqual("The PhotinoApp cannot be disposed while it is running.", asyncException.Message);

            Assert.IsTrue(app.IsRunning);
        }
        finally
        {
            app.EndRun();
        }

        Assert.IsFalse(app.IsRunning);

        // The rejected disposal must not poison the application: disposal still succeeds after the run loop exits.
        await app.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public void TryBeginRun_WhenAlreadyRunning_ThrowsInvalidOperationException()
    {
        var app = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .Build();

        app.TryBeginRun();

        try
        {
            var exception = Assert.ThrowsExactly<InvalidOperationException>(app.TryBeginRun);
            Assert.AreEqual("The PhotinoApp is already running.", exception.Message);
            Assert.IsTrue(app.IsRunning);
        }
        finally
        {
            app.EndRun();
        }

        Assert.IsFalse(app.IsRunning);

        // The run state is reusable after the message loop exits.
        app.TryBeginRun();
        app.EndRun();

        app.Dispose();
    }

    [TestMethod]
    public void Run_WhileRunning_ThrowsInvalidOperationException()
    {
        var app = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .Build();

        app.TryBeginRun();

        try
        {
            var exception = Assert.ThrowsExactly<InvalidOperationException>(() => app.Run());
            Assert.AreEqual("The PhotinoApp is already running.", exception.Message);
        }
        finally
        {
            app.EndRun();
        }

        app.Dispose();
    }

    [TestMethod]
    public void TryBeginRun_AfterDispose_ThrowsObjectDisposedException()
    {
        var app = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(ResetApplicationCurrent)
            .Build();

        app.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(app.TryBeginRun);
        Assert.IsFalse(app.IsRunning);
    }

    [TestMethod]
    public void Build_IsSingleUse()
    {
        var builder = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(ResetApplicationCurrent);

        using var app = builder.Build();

        Assert.ThrowsExactly<InvalidOperationException>(() => builder.Build());
    }

    [TestMethod]
    public void Build_AfterFailure_RemainsSingleUse()
    {
        var builder = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureApplication(_ => throw new ConfigurationException());

        Assert.ThrowsExactly<ConfigurationException>(() => builder.Build());
        Assert.ThrowsExactly<InvalidOperationException>(() => builder.Build());
    }

    [TestMethod]
    public void Build_ConcurrentCalls_OnlyOneSucceeds()
    {
        var builder = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(ResetApplicationCurrent);

        var results = new List<(PhotinoApp? App, Exception? Error)>();
        using var barrier = new Barrier(2);
        var threads = Enumerable.Range(0, 2).Select(_ => new Thread(() =>
        {
            barrier.SignalAndWait();

            try
            {
                var built = builder.Build();
                lock (results)
                    results.Add((built, null));
            }
            catch (Exception ex)
            {
                lock (results)
                    results.Add((null, ex));
            }
        })).ToArray();

        foreach (var thread in threads)
            thread.Start();

        foreach (var thread in threads)
            thread.Join();

        var builtApp = results.Single(result => result.App is not null).App!;
        var error = results.Single(result => result.Error is not null).Error!;

        try
        {
            Assert.IsTrue(error is InvalidOperationException);
            Assert.IsTrue(error.Message.Contains("already been built", StringComparison.Ordinal));
        }
        finally
        {
            builtApp.Dispose();
        }
    }

    [TestMethod]
    public void Build_SecondApplicationInSameProcess_ThrowsUntilRegistrationIsReset()
    {
        var first = PhotinoApp.CreateBuilder(useDefaults: false).Build();

        try
        {
            var secondBuilder = PhotinoApp.CreateBuilder(useDefaults: false);
            Assert.ThrowsExactly<InvalidOperationException>(() => secondBuilder.Build());

            // Normal disposal keeps the process-wide registration; only an explicit reset allows a new application.
            first.Dispose();

            var thirdBuilder = PhotinoApp.CreateBuilder(useDefaults: false);
            Assert.ThrowsExactly<InvalidOperationException>(() => thirdBuilder.Build());

            ResetApplicationCurrent(first);

            using var fourth = PhotinoApp
                .CreateBuilder(useDefaults: false)
                .ConfigureBeforeDispose(ResetApplicationCurrent)
                .Build();
        }
        finally
        {
            first.Dispose();
            ResetApplicationCurrent(first);
        }
    }

    [TestMethod]
    public async Task DisposeAsync_ConcurrentCalls_WaitForCompletion()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposeCount = 0;
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Services.AddSingleton(_ => new BlockingAsyncDisposable(
            gate.Task,
            started,
            () => Interlocked.Increment(ref disposeCount)));
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();
        _ = app.Services.GetRequiredService<BlockingAsyncDisposable>();

        Task? first = null;
        Task? second = null;

        try
        {
            first = app.DisposeAsync().AsTask();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            second = app.DisposeAsync().AsTask();

            Assert.AreSame(first, second);
            Assert.IsFalse(first.IsCompleted);

            gate.SetResult();
            await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.AreEqual(1, disposeCount);
        }
        finally
        {
            gate.TrySetResult();
            try
            {
                await app.DisposeAsync().AsTask().ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    [TestMethod]
    public async Task Dispose_WhileDisposeAsyncInProgress_WaitsForCompletion()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposeCount = 0;
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Services.AddSingleton(_ => new BlockingAsyncDisposable(
            gate.Task,
            started,
            () => Interlocked.Increment(ref disposeCount)));
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();
        _ = app.Services.GetRequiredService<BlockingAsyncDisposable>();

        Task? asyncDisposeTask = null;
        Task? syncDisposeTask = null;

        try
        {
            asyncDisposeTask = app.DisposeAsync().AsTask();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            syncDisposeTask = Task.Run(app.Dispose);
            await Task.Delay(100);

            Assert.IsFalse(asyncDisposeTask.IsCompleted);
            Assert.IsFalse(syncDisposeTask.IsCompleted);

            gate.SetResult();
            await Task.WhenAll(asyncDisposeTask, syncDisposeTask).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.AreEqual(1, disposeCount);
        }
        finally
        {
            gate.TrySetResult();
            try
            {
                await app.DisposeAsync().AsTask().ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    [TestMethod]
    public async Task DisposeAsync_ConcurrentCalls_ObserveSameFailure()
    {
        var expected = new InvalidOperationException("Service disposal failed.");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposeCount = 0;
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Services.AddSingleton(_ => new FailingBlockingAsyncDisposable(
            gate.Task,
            started,
            () => Interlocked.Increment(ref disposeCount),
            expected));
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();
        _ = app.Services.GetRequiredService<FailingBlockingAsyncDisposable>();

        Task? first = null;
        Task? second = null;

        try
        {
            first = app.DisposeAsync().AsTask();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            second = app.DisposeAsync().AsTask();
            Assert.AreSame(first, second);

            gate.SetResult();

            var firstException = await Assert.ThrowsAsync<InvalidOperationException>(
                () => first.WaitAsync(TimeSpan.FromSeconds(5)));
            var secondException = await Assert.ThrowsAsync<InvalidOperationException>(
                () => second.WaitAsync(TimeSpan.FromSeconds(5)));

            Assert.AreSame(expected, firstException);
            Assert.AreSame(expected, secondException);
            Assert.AreEqual(1, disposeCount);
        }
        finally
        {
            gate.TrySetResult();
            try
            {
                await app.DisposeAsync().AsTask().ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    [TestMethod]
    public async Task DisposeAsync_WhenCallbackAndServicesFail_ReportsBothFailures()
    {
        var callbackFailure = new InvalidOperationException("Before-dispose callback failed.");
        var serviceFailure = new InvalidOperationException("Service disposal failed.");
        var serviceDisposeCount = 0;
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Services.AddSingleton(_ => new FailingAsyncDisposable(
            serviceFailure,
            () => Interlocked.Increment(ref serviceDisposeCount)));
        builder.ConfigureBeforeDispose(_ => throw callbackFailure);
        var app = builder.Build();
        _ = app.Services.GetRequiredService<FailingAsyncDisposable>();

        try
        {
            var exception = await Assert.ThrowsAsync<AggregateException>(
                () => app.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));

            Assert.AreEqual(2, exception.InnerExceptions.Count);
            Assert.AreSame(callbackFailure, exception.InnerExceptions[0]);
            Assert.AreSame(serviceFailure, exception.InnerExceptions[1]);
            Assert.AreEqual(1, serviceDisposeCount);
        }
        finally
        {
            ResetApplicationCurrent(app);
        }
    }

    [TestMethod]
    public void Dispose_WhenCallbackAndServicesFail_ReportsBothFailures()
    {
        var callbackFailure = new InvalidOperationException("Before-dispose callback failed.");
        var serviceFailure = new InvalidOperationException("Service disposal failed.");
        var serviceDisposeCount = 0;
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Services.AddSingleton(_ => new FailingDisposable(
            serviceFailure,
            () => Interlocked.Increment(ref serviceDisposeCount)));
        builder.ConfigureBeforeDispose(_ => throw callbackFailure);
        var app = builder.Build();
        _ = app.Services.GetRequiredService<FailingDisposable>();

        try
        {
            var exception = Assert.ThrowsExactly<AggregateException>(app.Dispose);

            Assert.AreEqual(2, exception.InnerExceptions.Count);
            Assert.AreSame(callbackFailure, exception.InnerExceptions[0]);
            Assert.AreSame(serviceFailure, exception.InnerExceptions[1]);
            Assert.AreEqual(1, serviceDisposeCount);
        }
        finally
        {
            ResetApplicationCurrent(app);
        }
    }

    [TestMethod]
    public void Dispose_WhenCallbackThrowsAggregateException_PreservesOriginalException()
    {
        var primaryFailure = new InvalidOperationException("Primary callback failure.");
        var secondaryFailure = new InvalidOperationException("Secondary callback failure.");
        var callbackAggregate = new AggregateException("Callback aggregate failure.", primaryFailure, secondaryFailure);
        var serviceFailure = new InvalidOperationException("Service disposal failed.");
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Services.AddSingleton(_ => new FailingDisposable(serviceFailure, static () => { }));
        builder.ConfigureBeforeDispose(_ => throw callbackAggregate);
        var app = builder.Build();
        _ = app.Services.GetRequiredService<FailingDisposable>();

        try
        {
            var exception = Assert.ThrowsExactly<AggregateException>(app.Dispose);

            Assert.AreEqual(2, exception.InnerExceptions.Count);
            Assert.AreSame(callbackAggregate, exception.InnerExceptions[0]);
            Assert.AreSame(serviceFailure, exception.InnerExceptions[1]);
            var preservedAggregate = Assert.IsInstanceOfType<AggregateException>(exception.InnerExceptions[0]);
            Assert.AreEqual(2, preservedAggregate.InnerExceptions.Count);
            Assert.AreSame(primaryFailure, preservedAggregate.InnerExceptions[0]);
            Assert.AreSame(secondaryFailure, preservedAggregate.InnerExceptions[1]);
        }
        finally
        {
            ResetApplicationCurrent(app);
        }
    }

    [TestMethod]
    public void Dispose_WhenServicesAndConfigurationFail_ReportsBothFailures()
    {
        var serviceFailure = new InvalidOperationException("Service disposal failed.");
        var configurationFailure = new InvalidOperationException("Configuration disposal failed.");
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(
            new TrackedConfigurationProvider(() => throw configurationFailure)));
        _ = builder.Configuration["Probe"];
        builder.Services.AddSingleton(_ => new FailingDisposable(serviceFailure, static () => { }));
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();
        _ = app.Services.GetRequiredService<FailingDisposable>();

        var exception = Assert.ThrowsExactly<AggregateException>(app.Dispose);

        Assert.AreEqual(2, exception.InnerExceptions.Count);
        Assert.AreSame(serviceFailure, exception.InnerExceptions[0]);
        Assert.AreSame(configurationFailure, exception.InnerExceptions[1]);
    }

    [TestMethod]
    public void Dispose_WhenCallbackServicesAndConfigurationFail_ReportsAllFailures()
    {
        var callbackFailure = new InvalidOperationException("Before-dispose callback failed.");
        var serviceFailure = new InvalidOperationException("Service disposal failed.");
        var configurationFailure = new InvalidOperationException("Configuration disposal failed.");
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(
            new TrackedConfigurationProvider(() => throw configurationFailure)));
        _ = builder.Configuration["Probe"];
        builder.Services.AddSingleton(_ => new FailingDisposable(serviceFailure, static () => { }));
        builder.ConfigureBeforeDispose(_ => throw callbackFailure);
        var app = builder.Build();
        _ = app.Services.GetRequiredService<FailingDisposable>();

        try
        {
            var exception = Assert.ThrowsExactly<AggregateException>(app.Dispose);

            Assert.AreEqual(3, exception.InnerExceptions.Count);
            Assert.AreSame(callbackFailure, exception.InnerExceptions[0]);
            Assert.AreSame(serviceFailure, exception.InnerExceptions[1]);
            Assert.AreSame(configurationFailure, exception.InnerExceptions[2]);
        }
        finally
        {
            ResetApplicationCurrent(app);
        }
    }

    [TestMethod]
    public void Dispose_DisposesConfigurationCreatedBeforeBuild()
    {
        var configurationProvider = new TrackedConfigurationProvider();
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(configurationProvider));
        _ = builder.Configuration["Probe"];
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();

        app.Dispose();

        Assert.AreEqual(1, configurationProvider.DisposeCount);
    }

    [TestMethod]
    public void Dispose_DisposesConfigurationAfterServices()
    {
        var events = new List<string>();
        var configurationProvider = new TrackedConfigurationProvider(() => events.Add("ConfigurationDisposed"));
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(configurationProvider));
        builder.Services.AddSingleton(_ => new TrackedService(() => events.Add("ServicesDisposed")));
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();
        _ = app.Services.GetRequiredService<TrackedService>();

        app.Dispose();

        Assert.AreSequenceEqual(["ServicesDisposed", "ConfigurationDisposed"], events);
    }

    [TestMethod]
    public void Build_RegistersOwnedConfigurationAsServiceInstance()
    {
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        var configuration = builder.Configuration;
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();

        try
        {
            Assert.AreSame(configuration, app.Services.GetRequiredService<IConfiguration>());
        }
        finally
        {
            app.Dispose();
        }
    }

    [TestMethod]
    public void Build_WhenApplicationRegistersConfiguration_ApplicationRegistrationWins()
    {
        var applicationConfiguration = new ConfigurationManager();
        var configurationProvider = new TrackedConfigurationProvider();
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(configurationProvider));
        _ = builder.Configuration["Probe"];
        builder.Services.AddSingleton<IConfiguration>(applicationConfiguration);
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();

        try
        {
            Assert.AreSame(applicationConfiguration, app.Configuration);
            Assert.AreSame(applicationConfiguration, app.Services.GetRequiredService<IConfiguration>());
        }
        finally
        {
            app.Dispose();
        }

        Assert.AreEqual(1, configurationProvider.DisposeCount);
    }

    [TestMethod]
    public void Build_WhenServiceProviderCreationFails_DisposesCreatedConfiguration()
    {
        var configurationProvider = new TrackedConfigurationProvider();
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(configurationProvider));
        _ = builder.Configuration["Probe"];
        builder.ConfigureContainer(new ThrowingServiceProviderFactory());

        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => builder.Build());

        Assert.AreEqual("Service provider creation failed.", exception.Message);
        Assert.AreEqual(1, configurationProvider.DisposeCount);
    }

    [TestMethod]
    public void Build_WhenApplicationCreationFails_DisposesCreatedConfiguration()
    {
        var configurationProvider = new TrackedConfigurationProvider();
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(configurationProvider));
        _ = builder.Configuration["Probe"];
        builder.ConfigureApplication(_ => throw new ConfigurationException());

        Assert.ThrowsExactly<ConfigurationException>(() => builder.Build());

        Assert.AreEqual(1, configurationProvider.DisposeCount);
    }

    [TestMethod]
    public void Build_WithAutofac_WhenApplicationCreationFails_DisposesCreatedConfigurationOnce()
    {
        var configurationProvider = new TrackedConfigurationProvider();
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(configurationProvider));
        _ = builder.Configuration["Probe"];
        builder.ConfigureContainer(new AutofacServiceProviderFactory());
        builder.ConfigureApplication(_ => throw new ConfigurationException());

        Assert.ThrowsExactly<ConfigurationException>(() => builder.Build());

        Assert.AreEqual(1, configurationProvider.DisposeCount);
    }

    [TestMethod]
    public void Dispose_WithAutofac_DisposesConfigurationOnce()
    {
        var configurationProvider = new TrackedConfigurationProvider();
        var builder = PhotinoApp.CreateBuilder(useDefaults: false);
        builder.Configuration.Sources.Add(new TrackedConfigurationSource(configurationProvider));
        _ = builder.Configuration["Probe"];
        builder.ConfigureContainer(new AutofacServiceProviderFactory());
        var app = builder.ConfigureBeforeDispose(ResetApplicationCurrent).Build();

        _ = app.Services.GetRequiredService<IConfiguration>();

        app.Dispose();

        Assert.AreEqual(1, configurationProvider.DisposeCount);
    }

    private sealed class RunAbortedException : Exception
    {
    }

    private sealed class ConfigurationException : Exception
    {
    }

    private sealed class TrackedService(Action onDispose) : IDisposable
    {
        public void Dispose()
        {
            onDispose();
        }
    }

    private sealed class BlockingAsyncDisposable(Task gate, TaskCompletionSource started, Action onDispose) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            started.TrySetResult();
            await gate.ConfigureAwait(false);
            onDispose();
        }
    }

    private sealed class FailingBlockingAsyncDisposable(Task gate, TaskCompletionSource started, Action onDispose, Exception failure) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            started.TrySetResult();
            await gate.ConfigureAwait(false);
            onDispose();
            throw failure;
        }
    }

    private sealed class FailingAsyncDisposable(Exception failure, Action onDispose) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            onDispose();
            return ValueTask.FromException(failure);
        }
    }

    private sealed class FailingDisposable(Exception failure, Action onDispose) : IDisposable
    {
        public void Dispose()
        {
            onDispose();
            throw failure;
        }
    }

    private sealed class ThrowingServiceProviderFactory : IServiceProviderFactory<object>
    {
        public object CreateBuilder(IServiceCollection services) => new();

        public IServiceProvider CreateServiceProvider(object containerBuilder) =>
            throw new InvalidOperationException("Service provider creation failed.");
    }

    private sealed class TrackedConfigurationSource(TrackedConfigurationProvider provider) : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => provider;
    }

    private sealed class TrackedConfigurationProvider(Action? onDispose = null) : IConfigurationProvider, IDisposable
    {
        public int DisposeCount { get; private set; }

        public IEnumerable<string> GetChildKeys(IEnumerable<string> earlierKeys, string? parentPath) => [];

        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);

        public void Load()
        {
        }

        public void Set(string key, string? value)
        {
        }

        public bool TryGet(string key, out string? value)
        {
            value = null;
            return false;
        }

        public void Dispose()
        {
            DisposeCount++;
            onDispose?.Invoke();
        }
    }
}