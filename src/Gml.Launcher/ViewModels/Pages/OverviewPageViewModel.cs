using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GamerVII.Notification.Avalonia;
using Gml.Client;
using Gml.Client.Helpers;
using Gml.Client.Models;
using Gml.Launcher.Assets;
using Gml.Launcher.Core;
using Gml.Launcher.Core.Content;
using Gml.Launcher.Core.Exceptions;
using Gml.Launcher.Core.Services;
using Gml.Launcher.Models;
using Gml.Launcher.ViewModels.Base;
using Gml.Launcher.ViewModels.Components;
using GmlCore.Interfaces.Enums;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Sentry;
using Splat;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Gml.Client.Extensions;
using Gml.Client.Interfaces;
using Gml.Dto.Messages;
using Gml.Dto.Profile;
using GameLoader = GmlCore.Interfaces.Enums.GameLoader;

namespace Gml.Launcher.ViewModels.Pages;

public class OverviewPageViewModel : PageViewModelBase
{
    private readonly IDisposable? _closeEvent;
    private readonly IGmlClientManager _gmlManager;
    private readonly IDisposable? _loadedLoaded;
    private readonly MainWindowViewModel _mainViewModel;
    private readonly IDisposable? _maxCountLoaded;
    private readonly IObservable<bool> _onClosed;
    private readonly LogHandler _logHandler;
    private readonly IDisposable _profileNameChanged;
    private readonly IStorageService _storageService;
    private readonly ISystemService _systemService;
    private readonly IBackendChecker _backendChecker;
    private readonly ISettingsService _settingsService;
    private readonly IDisposable? _speedSubscription;
    private readonly IDisposable _progressSubscription;
    private readonly IDisposable _profilesSubscription;
    private readonly AccountService _accounts;

    internal OverviewPageViewModel(IScreen screen,
        ILauncherUser user,
        IObservable<bool> onClosed,
        IGmlClientManager? gmlManager = null,
        ISystemService? systemService = null,
        IStorageService? storageService = null,
        ISettingsService? settingsService = null,
        IBackendChecker? backendChecker = null,
        LogHandler? logHandler = null) : base(screen)
    {
        _mainViewModel = screen as MainWindowViewModel ?? throw new Exception("Not valid screen");
        User = user;
        _onClosed = onClosed;
        DiagnosticContext.Set("player", user.Name);

        _logHandler = logHandler
                      ?? Locator.Current.GetService<LogHandler>()
                      ?? throw new ServiceNotFoundException(typeof(LogHandler));

        _systemService = systemService
                         ?? Locator.Current.GetService<ISystemService>()
                         ?? throw new ServiceNotFoundException(typeof(ISystemService));

        _storageService = storageService
                          ?? Locator.Current.GetService<IStorageService>()
                          ?? throw new ServiceNotFoundException(typeof(IStorageService));

        _gmlManager = gmlManager
                      ?? Locator.Current.GetService<IGmlClientManager>()
                      ?? throw new ServiceNotFoundException(typeof(IGmlClientManager));

        _backendChecker = backendChecker
                          ?? Locator.Current.GetService<IBackendChecker>()
                          ?? throw new ServiceNotFoundException(typeof(IBackendChecker));

        _settingsService = settingsService
                           ?? Locator.Current.GetService<ISettingsService>()
                           ?? throw new ServiceNotFoundException(typeof(ISettingsService));

        _accounts = Locator.Current.GetService<AccountService>()
                    ?? throw new ServiceNotFoundException(typeof(AccountService));

        Accounts = new AccountsViewModel(
            _accounts,
            Locator.Current.GetService<SiteProfileService>(),
            key => LocalizationService.GetString(key),
            SwitchAccount,
            () => screen.Router.Navigate.Execute(new LoginPageViewModel(screen, onClosed, isAddingAccount: true)),
            exception =>
            {
                ShowError(SystemConstants.Error, exception.Message);
                SentrySdk.CaptureException(exception);
            });

        this.WhenAnyValue(x => x.IsProcessing)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(processing => Accounts.IsEnabled = !processing);

        _ = Accounts.Refresh();

        GoProfileCommand = ReactiveCommand.CreateFromObservable(
            () => screen.Router.Navigate.Execute(new ProfilePageViewModel(screen, User, _gmlManager, LogoutCommand!))
        );

        GoModsCommand = ReactiveCommand.CreateFromObservable(
            () => screen.Router.Navigate.Execute(new ModsPageViewModel(
                screen,
                ListViewModel.SelectedProfile!,
                User,
                _gmlManager,
                _systemService))
        );

        GoSettingsCommand = ReactiveCommand.CreateFromObservable(
            () => screen.Router.Navigate.Execute(new SettingsPageViewModel(
                screen,
                LocalizationService,
                _settingsService,
                _gmlManager,
                User.Name))
        );

        HomeCommand = ReactiveCommand.Create(async () => await LoadProfiles());

        _progressSubscription = _gmlManager.ProgressChanged.Subscribe(percentage =>
        {
            if (LoadingPercentage != percentage)
                LoadingPercentage = percentage;
        });

        _profilesSubscription = _gmlManager.ProfilesChanges.Subscribe(LoadProfilesAsync);

        _closeEvent ??= onClosed.Subscribe(KillGameProcess);
        _profileNameChanged ??= ListViewModel.ProfileChanged.Subscribe(OnProfileChanged);

        _maxCountLoaded ??= _gmlManager.MaxFileCount.Subscribe(count => MaxCount = count);
        _loadedLoaded ??= _gmlManager.LoadedFilesCount.Subscribe(ChangeLoadProcessDescription);

        _speedSubscription = _gmlManager.DownloadedBytesDelta
            .Buffer(TimeSpan.FromSeconds(1))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(list =>
            {
                var total = list.Sum(x => (long)x);
                _downloadedBytes += total;
                LoadingSpeed = total > 0 ? $"{FormatBytes(total)}/s" : string.Empty;
            });

        LogoutCommand = ReactiveCommand.CreateFromTask(OnLogout);

        CancelCommand = ReactiveCommand.Create(() =>
        {
            CanCancel = false;
            _download?.Cancel();
        });

        PlayCommand = ReactiveCommand.CreateFromTask(StartGame);

        RemoveCommand = ReactiveCommand.CreateFromTask(RemoveGame);

        ReinstallCommand = ReactiveCommand.CreateFromTask(ReinstallGame);

        BackendIsActive = !_backendChecker.IsOffline;

        RxApp.MainThreadScheduler.Schedule(LoadData);
    }

    private async Task ReinstallGame()
    {
        try
        {
            UpdateProgress(LocalizationService.GetString(SystemConstants.Updating), LocalizationService.GetString(SystemConstants.CheckingFileIntegrity), true);

            var profileInfo = await GetProfileInfo();
            var data = profileInfo?.Data;
            if (data != null)
            {
                await _gmlManager.RemoveProfileFiles(data);
            }
        }
        catch (Exception exception)
        {
            ShowError(SystemConstants.Error, string.Join(". ", exception.Message));
            SentrySdk.CaptureException(exception);
        }
        finally
        {
            UpdateProgress(string.Empty, string.Empty, false);
        }

        // После удаления автоматически запускаем установку/игру
        await StartGame();
    }

    private async Task RemoveGame()
    {
        try
        {
            UpdateProgress(LocalizationService.GetString(SystemConstants.Updating), LocalizationService.GetString(SystemConstants.CheckingFileIntegrity), true);

            var profileInfo = await GetProfileInfo();
            var data = profileInfo?.Data;
            if (data != null)
            {
                await _gmlManager.RemoveProfileFiles(data);
            }
        }
        catch (Exception exception)
        {
            ShowError(SystemConstants.Error, string.Join(". ", exception.Message));
            SentrySdk.CaptureException(exception);
        }
        finally
        {
            UpdateProgress(string.Empty, string.Empty, false);
            ShowSuccess(SystemConstants.Success, LocalizationService.GetString(SystemConstants.ProfileSuccessRemoved));
        }
    }

    [Reactive] public bool IsModsButtonVisible { get; private set; }

    public new string Title => LocalizationService.GetString(SystemConstants.MainPageTitle);

    public ICommand GoProfileCommand { get; set; }
    public ICommand GoModsCommand { get; set; }
    public ICommand LogoutCommand { get; set; }
    public ICommand PlayCommand { get; set; }
    public ICommand RemoveCommand { get; set; }
    public ICommand ReinstallCommand { get; set; }
    public ICommand GoSettingsCommand { get; set; }
    public ICommand HomeCommand { get; set; }
    public ListViewModel ListViewModel { get; } = new();
    public AccountsViewModel Accounts { get; }
    public ILauncherUser User { get; }
    public bool BackendIsActive { get; }

    [Reactive] public int? LoadingPercentage { get; set; }
    [Reactive] public int? MaxCount { get; set; }
    [Reactive] public int? LoadedCount { get; set; }

    [Reactive] public string? Headline { get; set; }

    [Reactive] public string? Description { get; set; }

    [Reactive] public string? LoadingSpeed { get; set; }

    [Reactive] public bool IsProcessing { get; set; }

    [Reactive] public NewsEntry? LatestNews { get; private set; }
    [Reactive] public IReadOnlyList<ProfileTag> Tags { get; private set; } = [];
    [Reactive] public string? ProfileDescription { get; private set; }

    private IReadOnlyList<SiteUpdate> _siteUpdates = [];

    [Reactive] public string? SiteBalance { get; set; }
    [Reactive] public Bitmap? SiteAvatar { get; set; }

    [Reactive] public bool CanCancel { get; set; }
    public ICommand CancelCommand { get; set; }

    private bool _siteProfileLoading;
    private CancellationTokenSource? _download;
    private readonly Stopwatch _downloadTime = new();
    private long _downloadedBytes;

    public async void RefreshSiteProfile()
    {
        if (_siteProfileLoading || Locator.Current.GetService<SiteProfileService>() is not { } site)
            return;

        _siteProfileLoading = true;

        try
        {
            // on failure the last known values stay on screen
            if (await site.GetProfile(User.AccessToken) is not { } profile)
                return;

            await _accounts.SetAvatar(User.Uuid, profile.AvatarUrl);
            SiteBalance = profile.Balance;
            _siteUpdates = profile.Updates;
            UpdateLatestNews();
            SiteAvatar = await site.GetAvatar(profile.AvatarUrl) ?? SiteAvatar;
        }
        finally
        {
            _siteProfileLoading = false;
        }
    }

    private async void LoadProfilesAsync(bool eventInfo)
    {
        await LoadProfiles();
    }

    private async void UpdateLatestNews()
    {
        if (Locator.Current.GetService<NewsFeed>() is not { } feed || _backendChecker.IsOffline)
            return;

        LatestNews = (await feed.Get(_gmlManager, _siteUpdates)).FirstOrDefault();
    }

    // tags and the text under the name of the server, both from the description of the profile
    private void ShowProfileInfo(ProfileReadDto? profile)
    {
        var servers = profile?.Servers;
        var hasServers = servers is { Count: > 0 };
        var loader = profile is null ? default : (GameLoader)profile.Loader;

        var (description, tags) = ProfileTags.Read(
            profile?.Description,
            new TagValues(
                profile?.GameVersion,
                loader is GameLoader.Undefined or GameLoader.Vanilla ? null : loader.ToString(),
                hasServers ? servers!.Where(s => s.IsOnline).Sum(s => s.Online ?? 0) : null,
                hasServers ? servers!.Where(s => s.IsOnline).Sum(s => s.MaxOnline ?? 0) : null,
                hasServers ? servers!.Any(s => s.IsOnline) : null),
            new TagWords(
                LocalizationService.GetString(SystemConstants.TagOnline),
                LocalizationService.GetString(SystemConstants.TagOffline),
                Assets.Resources.Resources.Available));

        ProfileDescription = description;
        Tags = tags;
    }

    private void OnProfileChanged(ProfileReadDto? profile)
    {
        ShowProfileInfo(profile);
        SaveSelectedServer(profile);
        UpdateModsButtonVisibility(profile);
    }
    private void UpdateModsButtonVisibility(ProfileReadDto? profile)
    {
        if (profile is null)
        {
            IsModsButtonVisible = false;
            return;
        }

        var keywords = new[]
        {
            nameof(GameLoader.Forge),
            nameof(GameLoader.Fabric),
            nameof(GameLoader.Quilt),
            nameof(GameLoader.NeoForge)
        };

        var profileName = profile.Name.ToLowerInvariant();
        var gameVersion = profile.GameVersion?.ToLowerInvariant() ?? string.Empty;
        var launchVersion = profile.LaunchVersion?.ToLowerInvariant() ?? string.Empty;

        IsModsButtonVisible = keywords.Any(keyword =>
            profileName.Contains(keyword, StringComparison.CurrentCultureIgnoreCase) ||
            gameVersion.Contains(keyword, StringComparison.CurrentCultureIgnoreCase) ||
            launchVersion.Contains(keyword, StringComparison.CurrentCultureIgnoreCase));
    }

    private void ChangeLoadProcessDescription(int count)
    {
        LoadedCount = count;

        var description =
            $"{LocalizationService.GetString(SystemConstants.Stay)}: " +
            $"{MaxCount - LoadedCount} " +
            $"{LocalizationService.GetString(SystemConstants.Files)}";

        // an estimate by the number of files, shown once there is something to count from
        var seconds = _downloadTime.Elapsed.TotalSeconds;
        if (seconds > 10 && count > MaxCount / 20 && count < MaxCount)
        {
            var left = seconds / count * (MaxCount!.Value - count);
            description += left < 60 ? " · меньше минуты" : $" · около {Math.Ceiling(left / 60)} мин";
        }

        if (_downloadedBytes > 0)
            description += $" · скачано {FormatBytes(_downloadedBytes)}";

        Description = description;
    }

    private async void SaveSelectedServer(ProfileReadDto? profile)
    {
        if (profile != null)
            await _storageService.SetAsync(StorageConstants.LastSelectedProfileName, profile.Name);
    }

    private Task OnLogout(CancellationToken arg)
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            await _accounts.Remove(User.Uuid);
            Detach();
            // signs in with the next saved account, or shows the empty form
            _mainViewModel.Router.NavigateAndReset.Execute(new LoginPageViewModel(_mainViewModel, _onClosed));
        });
    }

    // the saved sign in is not accepted any more: the account stays in the list and asks for the password
    private Task OnSignInExpired()
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            await _accounts.Expire(User.Uuid);
            Detach();
            _mainViewModel.Router.NavigateAndReset.Execute(
                new LoginPageViewModel(_mainViewModel, _onClosed, login: User.Name));
        });
    }

    private async Task SwitchAccount(string uuid)
    {
        if (uuid == User.Uuid || IsProcessing || await _accounts.Find(uuid) is not { } account)
            return;

        if (_accounts.TryLock(uuid) is not { } taken)
        {
            ShowError(SystemConstants.Information,
                LocalizationService.GetString(SystemConstants.AccountBusyMessage));
            await Accounts.Refresh();
            return;
        }

        var activated = false;

        try
        {
            var signedIn = account.IsSignedIn;

            if (signedIn && !_backendChecker.IsOffline)
                signedIn = (await _gmlManager.Auth(account.User.AccessToken, _systemService.GetHwid())).User.IsAuth;

            if (!signedIn)
            {
                taken.Dispose();
                await _accounts.Expire(uuid);
                _mainViewModel.Router.Navigate.Execute(new LoginPageViewModel(_mainViewModel, _onClosed,
                    isAddingAccount: true, login: account.User.Name));
                return;
            }

            await _accounts.Activate(account, taken);
            activated = true;
            Detach();
            _mainViewModel.Router.NavigateAndReset.Execute(
                new OverviewPageViewModel(_mainViewModel, account.User, _onClosed));
        }
        catch (Exception exception)
        {
            if (!activated)
                taken.Dispose();

            ShowError(SystemConstants.Error, LocalizationService.GetString(SystemConstants.AuthServiceUnavailable));
            SentrySdk.CaptureException(exception);
        }
    }

    // a page which is left must not react to the downloads and profiles of the next account
    private bool _detached;

    internal void Detach()
    {
        _detached = true;
        _progressSubscription.Dispose();
        _profilesSubscription.Dispose();
        _closeEvent?.Dispose();
        _profileNameChanged.Dispose();
        _maxCountLoaded?.Dispose();
        _loadedLoaded?.Dispose();
        _speedSubscription?.Dispose();
    }

    private async Task StartGame()
    {
        var download = _download = new CancellationTokenSource();
        var disposable =  new CompositeDisposable();
        _downloadedBytes = 0;
        _downloadTime.Restart();

        await ExecuteFromNewThread(async () =>
        {
            try
            {
                UpdateProgress(
                    LocalizationService.GetString(SystemConstants.Updating),
                    LocalizationService.GetString(SystemConstants.CheckingFileIntegrity),
                    true);

                CanCancel = !_backendChecker.IsOffline;

                var profileInfo = await GetProfileInfo();
                download.Token.ThrowIfCancellationRequested();

                _gmlManager.Gameloader.GameLaunched
                    .ObserveOn(RxApp.MainThreadScheduler)
                    .Subscribe(c =>
                    {
                        CanCancel = false;
                        _mainViewModel._gameLaunched.OnNext(true);
                    })
                    .DisposeWith(disposable);

                await _gmlManager.Gameloader.StartGameAsync(profileInfo, !_backendChecker.IsOffline, download.Token);
            }
            catch (OperationCanceledException) when (download.IsCancellationRequested)
            {
                // cancelled by the player: not an error, the next start continues the download
            }
            catch (UnauthorizedAccessException)
            {
                await OnSignInExpired();
            }
            catch (ProfileNotLoadedException exception)
            {
                ShowError(SystemConstants.Error,
                    LocalizationService.GetString(SystemConstants.ProfileNotConfigured));
                SentrySdk.CaptureException(exception);
                Console.WriteLine(exception);
            }
            catch (FileNotFoundException exception)
            {
                ShowError(SystemConstants.Error,
                    LocalizationService.GetString(SystemConstants.JavaNotFound));
                SentrySdk.CaptureException(exception);
                Console.WriteLine(exception);
            }
            catch (IOException ioException) when (_systemService.IsDiskFull(ioException))
            {
                ShowError(SystemConstants.Error,
                    LocalizationService.GetString(SystemConstants.IsDiskFull));

                SentrySdk.CaptureException(ioException);
                Console.WriteLine(ioException);
            }
            catch (MinecraftException exception)
            {
                _logHandler.RecentLogs.Clear();
                ShowError(SystemConstants.Error,
                    LocalizationService.GetString(SystemConstants.MinecraftExceptionStartException));

                SentrySdk.CaptureException(exception);
            }
            catch (TaskCanceledException exception)
            {
                ShowError(SystemConstants.Error,
                    LocalizationService.GetString(SystemConstants.MinecraftExceptionStartException));

                SentrySdk.CaptureException(exception);
                Console.WriteLine(exception);
                _logHandler.RecentLogs.Clear();
            }
            catch (Exception exception)
            {
                ShowError(SystemConstants.Error, string.Join(". ", exception.Message));

                SentrySdk.CaptureException(exception);
                Console.WriteLine(exception);
            }
            finally
            {
                CanCancel = false;
                disposable.Dispose();
                Dispatcher.UIThread.Invoke(() => _mainViewModel._gameLaunched.OnNext(false));
                UpdateProgress(string.Empty, string.Empty, false);
                if (!_backendChecker.IsOffline)
                {
                    await _gmlManager.UpdateDiscordRpcState(
                        LocalizationService.GetString(SystemConstants.DefaultDRpcText));
                }
            }
        });
    }

    private async Task<ResponseMessage<ProfileReadInfoDto?>?> GetProfileInfo()
    {
        UpdateProgress(
            LocalizationService.GetString(SystemConstants.Updating),
            LocalizationService.GetString(SystemConstants.UpdatingDescription),
            true);

        if (!_backendChecker.IsOffline)
        {
            await _gmlManager.UpdateDiscordRpcState(
                $"{LocalizationService.GetString(SystemConstants.PlayDRpcText)} \"{ListViewModel.SelectedProfile!.Name}\"");
        }

        var settings = await _storageService.GetAsync<SettingsInfo>(StorageConstants.Settings) ?? SettingsInfo.Default;

        DiagnosticContext.Set("profile", ListViewModel.SelectedProfile?.Name);
        DiagnosticContext.Set("game.version", ListViewModel.SelectedProfile?.GameVersion);
        DiagnosticContext.Set("ram.auto", settings.IsDynamicRam);
        DiagnosticContext.Set("ram.setting_mb", settings.RamValue);
        DiagnosticContext.Set("ram.requested_mb", CalculateRecommendedRam(settings));

        var localProfile = new ProfileCreateInfoDto
        {
            ProfileName = ListViewModel.SelectedProfile!.Name,
            RamSize = CalculateRecommendedRam(settings),
            IsFullScreen = settings.FullScreen,
            OsType = ((int)_systemService.GetOsType()).ToString(),
            OsArchitecture = _systemService.GetOsArchitecture(),
            UserAccessToken = User.AccessToken,
            UserName = User.Name,
            UserUuid = User.Uuid,
            WindowWidth = settings.GameWidth,
            WindowHeight = settings.GameHeight
        };

        ResponseMessage<ProfileReadInfoDto?>? profileInfo;

        if (_backendChecker.IsOffline)
        {
            profileInfo = await _gmlManager.GetProfileInfoOffline(localProfile);
        }
        else
        {
            profileInfo = await _gmlManager.GetProfileInfo(localProfile);
        }

        return profileInfo;
    }

    private int CalculateRecommendedRam(SettingsInfo settings)
    {
        var maxRam = (int)_systemService.GetMaxRam();
        var recommendedRam = settings.IsDynamicRam ? ListViewModel.SelectedProfile?.RecommendedRam ?? 1024 : Convert.ToInt32(settings.RamValue);

        var minValue = Math.Min(recommendedRam, maxRam);

        // The game does not start with less than 512 MB: an empty or broken setting gets the default.
        return minValue < 512 ? 1024 : minValue;
    }

    private static string FormatBytes(long bytes)
    {
        const int scale = 1024;
        string[] orders = ["B", "KB", "MB", "GB", "TB"];
        double max = bytes;
        int order = 0;
        while (max >= scale && order < orders.Length - 1)
        {
            order++;
            max /= scale;
        }
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.##} {1}", max, orders[order]);
    }

    private void UpdateProgress(string headline, string description, bool isProcessing, int? percentage = null)
    {

        Dispatcher.UIThread.Invoke(() =>
        {
            Headline = headline;
            Description = description;
            IsProcessing = isProcessing;
            LoadingPercentage = percentage;
            if (!IsProcessing)
                LoadingSpeed = string.Empty;
        });
    }

    private async void KillGameProcess(bool isClosed)
    {
        try
        {
            _gmlManager.Gameloader.ForceStop();
        }
        catch (Exception exception)
        {
            SentrySdk.CaptureException(exception);
        }
    }

    private async void LoadData()
    {
        // a lost connection is retried again and again: not by a page which is left
        if (_detached)
            return;

        try
        {
            await LoadProfiles();
            UpdateLatestNews();

            if (!_backendChecker.IsOffline)
            {
                await _gmlManager.LoadDiscordRpc();
                await _gmlManager.UpdateDiscordRpcState(
                    LocalizationService.GetString(SystemConstants.DefaultDRpcText));
            }
        }
        catch (TaskCanceledException exception)
        {
            SentrySdk.CaptureException(exception);
            Console.WriteLine(exception);
            await Reconnect();
        }
        catch (HttpRequestException exception)
        {
            SentrySdk.CaptureException(exception);
            Console.WriteLine(exception);
            await Reconnect();
        }
        catch (Exception exception)
        {
            SentrySdk.CaptureException(exception);
        }
    }

    private async Task LoadProfiles()
    {
        ResponseMessage<List<ProfileReadDto>> profilesData;
        if (_backendChecker.IsOffline)
        {
            profilesData = await _gmlManager.GetOfflineProfiles();
        }
        else
        {
            profilesData = await _gmlManager.GetProfiles(User.AccessToken);
        }

        ListViewModel.Profiles = new ObservableCollection<ProfileReadDto>(profilesData.Data ?? []);

        var lastSelectedProfileName = await _storageService.GetAsync<string>(StorageConstants.LastSelectedProfileName);

        if (!string.IsNullOrEmpty(lastSelectedProfileName) &&
            ListViewModel.Profiles.FirstOrDefault(c => c.Name == lastSelectedProfileName) is { } profile)
            ListViewModel.SelectedProfile = profile;

        ListViewModel.SelectedProfile ??= ListViewModel.Profiles.FirstOrDefault();

        // НОВОЕ: Устанавливаем начальное состояние видимости кнопки при первой загрузке
        UpdateModsButtonVisibility(ListViewModel.SelectedProfile);
    }

    private async Task Reconnect()
    {
        _mainViewModel.Manager
            .CreateMessage()
            .Accent("#F15B19")
            .Background("#111111")
            .HasHeader(LocalizationService.GetString(SystemConstants.LostConnection))
            .HasMessage(LocalizationService.GetString(SystemConstants.Reconnecting))
            .WithOverlay(new ProgressBar
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Height = 2,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromArgb(128, 255, 255, 255)),
                Background = Brushes.Transparent,
                IsIndeterminate = true,
                IsHitTestVisible = false
            })
            .Dismiss()
            .WithDelay(TimeSpan.FromSeconds(5))
            .Queue();

        await Task.Delay(TimeSpan.FromSeconds(5));

        LoadData();
    }
}
