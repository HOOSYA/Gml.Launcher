using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Gml.Client;
using Gml.Client.Interfaces;
using Gml.Launcher.Assets;
using Gml.Launcher.Core.Services;
using Gml.Launcher.Models;
using Sentry;
using Splat;

namespace Gml.Launcher.Core.Extensions;

public static class ServiceLocator
{
    public static AppBuilder RegisterServices(this AppBuilder builder, string[] arguments)
    {
        var systemService = new SystemService();

        var installationDirectory =
            Path.Combine(systemService.GetApplicationFolder(), ResourceKeysDictionary.FolderName);

        RegisterLocalizationService();
        RegisterSystemService(systemService);
        RegisterLogHelper(systemService);
        var manager = RegisterGmlManager(systemService, installationDirectory, arguments);
        var storageService = RegisterStorage();

        CheckAndChangeInstallationFolder(storageService, manager);
        RegisterAccounts(systemService, storageService, manager);
        CheckAndChangeLanguage(storageService, systemService);
        Locator.CurrentMutable.RegisterConstant(new VpnChecker(), typeof(IVpnChecker));
        Locator.CurrentMutable.RegisterConstant(new BackendChecker(), typeof(IBackendChecker));
        Locator.CurrentMutable.RegisterConstant(new SettingsService(
                GetRequiredService<ISystemService>(),
                GetRequiredService<IStorageService>()
            ),
            typeof(ISettingsService)
        );

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            SentrySdk.CaptureException((Exception)args.ExceptionObject);
        };

        Debug.WriteLine($"[Gml][{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Configuring ended");

        return builder;
    }

    private static void RegisterAccounts(SystemService systemService, LocalStorageService storageService,
        GmlClientManager manager)
    {
        var arguments = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(arguments, "-account");

        Locator.CurrentMutable.RegisterConstant(new AccountService(
            storageService,
            manager,
            Path.Combine(systemService.GetGameFolder(manager.ProjectName, true), "locks"),
            index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null), typeof(AccountService));
    }

    private static T GetRequiredService<T>()
    {
        return Locator.Current.GetService<T>() ?? throw new Exception();
    }

    private static void RegisterLogHelper(SystemService systemService)
    {
        Locator.CurrentMutable.RegisterConstant(new LogHandler());
    }

    private static void CheckAndChangeLanguage(LocalStorageService storageService, SystemService systemService)
    {
        var data = storageService.GetAsync<SettingsInfo>(StorageConstants.Settings).Result;

        if (data != null && !string.IsNullOrEmpty(data.LanguageCode))
            Assets.Resources.Resources.Culture = systemService
                .GetAvailableLanguages()
                .FirstOrDefault(c => c.Culture.Name == data.LanguageCode)?
                .Culture ?? new CultureInfo("ru-RU");
    }

    private static LocalStorageService RegisterStorage()
    {
        var storageService = new LocalStorageService();
        Locator.CurrentMutable.RegisterConstant(storageService, typeof(IStorageService));

        return storageService;
    }

    private static void CheckAndChangeInstallationFolder(LocalStorageService storageService, GmlClientManager manager)
    {
        var installationDirectory = storageService.GetAsync<string>(StorageConstants.InstallationDirectory).Result;

        if (!string.IsNullOrEmpty(installationDirectory)) manager.ChangeInstallationFolder(installationDirectory);
    }

    private static GmlClientManager RegisterGmlManager(SystemService systemService, string installationDirectory,
        string[] arguments)
    {
        var gateWay = GmlClientManager.CheckApiStatus(ResourceKeysDictionary.Host, ResourceKeysDictionary.SecondaryHost);

        var manager = new GmlClientManager(
            installationDirectory,
            gateWay,
            new GameLoader(),
            ResourceKeysDictionary.FolderName,
            systemService.GetOsType());
#if DEBUG
        manager.SkipUpdate = true;
#else
        manager.SkipUpdate = arguments.Contains("-skip-update");
#endif

        Locator.CurrentMutable.RegisterConstant(manager, typeof(IGmlClientManager));
        Locator.CurrentMutable.RegisterConstant(new SiteProfileService(gateWay), typeof(SiteProfileService));
        // public posts of the site, no sign in needed
        Locator.CurrentMutable.RegisterConstant(new NewsFeed("https://magcent.ru/api/posts"), typeof(NewsFeed));

        return manager;
    }

    private static void RegisterSystemService(SystemService systemService)
    {
        Locator.CurrentMutable.RegisterConstant(systemService, typeof(ISystemService));

    }

    private static void RegisterLocalizationService()
    {
        var service = new ResourceLocalizationService();
        Locator.CurrentMutable.RegisterConstant(service, typeof(ILocalizationService));
    }
}
