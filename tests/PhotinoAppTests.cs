using Microsoft.Extensions.DependencyInjection;
using Photino.NET;

namespace PhotinoX.App.Tests;

[TestClass]
public sealed class PhotinoAppTests
{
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
            .ConfigureBeforeDispose(app => app.ResetCurrent())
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
            .ConfigureBeforeDispose(app => app.ResetCurrent())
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
            .ConfigureBeforeDispose(app => app.ResetCurrent())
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
            .ConfigureBeforeDispose(app => app.ResetCurrent())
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
            .ConfigureBeforeDispose(app => app.ResetCurrent())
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
    public void Build_IsSingleUse()
    {
        var builder = PhotinoApp
            .CreateBuilder(useDefaults: false)
            .ConfigureBeforeDispose(app => app.ResetCurrent());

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
            .ConfigureBeforeDispose(app => app.ResetCurrent());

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
}