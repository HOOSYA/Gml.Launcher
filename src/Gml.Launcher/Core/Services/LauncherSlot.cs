using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Gml.Launcher.Core.Services;

/// <summary>
/// One of the three places for a running launcher. On Windows it is a named object of the system: it does not
/// depend on the name or the folder of the exe, cannot be deleted like a file, is shared by all Windows users of
/// the computer and is freed by the system when the process ends in any way. Elsewhere it is a locked file.
/// </summary>
public static class LauncherSlot
{
    private static IDisposable? _held;

    /// <summary>Takes a place for this process. False when all of them are busy.</summary>
    public static bool TryHold(string scope, string lockDirectory)
    {
        _held ??= TryTake(scope, lockDirectory);

        return _held is not null;
    }

    /// <summary>Before a restart: the new process needs the place.</summary>
    public static void Release()
    {
        _held?.Dispose();
        _held = null;
    }

    public static IDisposable? TryTake(string scope, string lockDirectory)
    {
        for (var number = 1; number <= AccountService.Limit; number++)
        {
            if (!OperatingSystem.IsWindows())
            {
                if (AccountLock.TryTake(lockDirectory, $"window-{number}") is { } file)
                    return file;

                continue;
            }

            try
            {
                // only the existence matters: no thread owns the object
                var mutex = new Mutex(false, $@"Global\{scope}-launcher-{number}", out var isNew);

                if (isNew)
                    return mutex;

                mutex.Dispose();
            }
            catch (UnauthorizedAccessException)
            {
                // held by a launcher of another Windows user
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // the name is taken by an object of another kind
            }
        }

        return null;
    }

    /// <summary>Said without the interface of the launcher, which is not started at all.</summary>
    public static void Refuse(string title, string text)
    {
        if (OperatingSystem.IsWindows())
            MessageBox(IntPtr.Zero, text, title, 0x30 /* warning */ | 0x10000 /* to the front */);
        else
            Console.WriteLine(text);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}
