using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Photino.NET;

namespace PhotinoX.App;

partial class PhotinoApp
{
    /// <summary>
    /// Rejects starting the message loop when it is already running.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the application is already running.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ThrowIfAlreadyRunning()
    {
        if (IsRunning)
            ThrowApplicationAlreadyRunning();
    }

    /// <summary>
    /// Rejects disposal while the application message loop is running.
    /// </summary>
    /// <remarks>
    /// The underlying Photino application cannot be disposed while it is running. Rejecting before disposal
    /// starts keeps the application state unchanged, so the application can still be disposed after the run
    /// loop exits.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown when the application is running.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ThrowIfDisposingWhileRunning()
    {
        if (IsRunning)
            ThrowApplicationCannotDisposeWhileRunning();
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static PhotinoWindow ThrowMainWindowNotCreated()
    {
        throw new InvalidOperationException("MainWindow is not created yet.");
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowMainWindowNotConfigured()
    {
        throw new InvalidOperationException("No main window configured.");
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowApplicationAlreadyRunning()
    {
        throw new InvalidOperationException($"The {typeof(PhotinoApp).Name} is already running.");
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowApplicationCannotDisposeWhileRunning()
    {
        throw new InvalidOperationException($"The {typeof(PhotinoApp).Name} cannot be disposed while it is running.");
    }
}
