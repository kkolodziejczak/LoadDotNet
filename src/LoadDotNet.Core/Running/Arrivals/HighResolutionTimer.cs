using System.Runtime.InteropServices;

namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>A Windows high-resolution waitable timer (Windows 10 1803 and later): sleeps with about 0.5 ms accuracy.</summary>
// Stryker disable all : a Windows kernel timer, used only on the real system clock, which unit tests replace. The BenchmarkDotNet integration tests run it.
internal sealed partial class HighResolutionTimer : IDisposable
{
    private const uint HighResolution = 0x00000002;
    private const uint AllAccess = 0x001F0003;
    private const uint Infinite = uint.MaxValue;

    private readonly nint _handle;

    private HighResolutionTimer(nint handle) => _handle = handle;

    /// <summary>A timer, or null where there is none: not Windows, or a Windows too old for high resolution.</summary>
    public static HighResolutionTimer? TryCreate()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var handle = CreateWaitableTimerExW(0, 0, HighResolution, AllAccess);
        return handle == 0 ? null : new HighResolutionTimer(handle);
    }

    /// <summary>Sleeps for <paramref name="span"/>; false when the timer could not be set.</summary>
    public bool Sleep(TimeSpan span)
    {
        var due = -span.Ticks; // negative: relative, in 100 ns units
        if (!SetWaitableTimerEx(_handle, ref due, 0, 0, 0, 0, 0)) return false;
        return WaitForSingleObject(_handle, Infinite) == 0;
    }

    public void Dispose() => CloseHandle(_handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWaitableTimerEx(nint timer, ref long dueTime, int period, nint completion, nint argument, nint wakeContext, uint tolerableDelay);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
