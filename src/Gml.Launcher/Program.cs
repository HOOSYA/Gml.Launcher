using System;
using System.Diagnostics;
using System.IO;
using System.Reactive;
using Avalonia;
using Avalonia.ReactiveUI;
using Gml.Client;
using Gml.Launcher.Assets;
using Gml.Launcher.Assets.Resources;
using Gml.Launcher.Core.Extensions;
using Gml.Launcher.Core.Services;
using ReactiveUI;
using Sentry;

namespace Gml.Launcher;

internal class Program
{
    [STAThread]
#if DEBUG
    public static void Main(string[] args)
    {
        try
        {
            if (!TakeSlot())
                return;

            Debug.WriteLine($"[Gml][{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Application started");
            //InitializeSentry();
            // RxApp.DefaultExceptionHandler = Observer.Create<Exception>(GlobalExceptionHandler);
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            SentrySdk.CaptureException(exception);
            Console.WriteLine(exception);
        }
    }
#else
    public static void Main(string[] args)
    {
        try
        {
            if (!TakeSlot())
                return;

            Debug.WriteLine($"[Gml][{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Application started");
            //InitializeSentry();
            RxApp.DefaultExceptionHandler = Observer.Create<Exception>(GlobalExceptionHandler);
            BuildAvaloniaApp(args)
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            SentrySdk.CaptureException(exception);
            Console.WriteLine(exception);
        }
    }
#endif

    // no more than three launchers at once, whatever the exe is called and wherever it lies
    private static bool TakeSlot()
    {
        var folder = Path.Combine(new SystemService().GetApplicationFolder(), ResourceKeysDictionary.FolderName, "locks");

        if (LauncherSlot.TryHold(ResourceKeysDictionary.FolderName, folder))
            return true;

        LauncherSlot.Refuse(ResourceKeysDictionary.FolderName.ToUpperInvariant(), Resources.TooManyLaunchers);

        return false;
    }

    private static void GlobalExceptionHandler(Exception exception)
    {
        SentrySdk.CaptureException(exception);
    }

#if DEBUG
    public static AppBuilder BuildAvaloniaApp()
    {
        Debug.WriteLine($"[Gml][{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Configuring launcher");
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .RegisterServices([])
            .LogToTrace()
            .UseReactiveUI();
    }
#else
    public static AppBuilder BuildAvaloniaApp(string[] args)
    {
        Debug.WriteLine($"[Gml][{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Configuring launcher");
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .RegisterServices(args)
            .LogToTrace()
            .UseReactiveUI();
    }
#endif
}
