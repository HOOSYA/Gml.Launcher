using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reactive.Concurrency;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using GamerVII.Notification.Avalonia;
using Gml.Client;
using Gml.Client.Interfaces;
using Gml.Client.Models;
using Gml.Launcher.Assets;
using Gml.Launcher.Core;
using Gml.Launcher.Core.Exceptions;
using Gml.Launcher.Core.Services;
using Gml.Launcher.ViewModels.Base;
using Newtonsoft.Json;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Sentry;
using Splat;

namespace Gml.Launcher.ViewModels.Pages;

public class LoginPageViewModel : PageViewModelBase
{
    private readonly IGmlClientManager _gmlClientManager;
    private readonly IObservable<bool> _onClosed;
    private readonly MainWindowViewModel _screen;
    private readonly IBackendChecker _backendChecker;
    private readonly IStorageService _storageService;
    private readonly ISystemService _systemService;
    private readonly AccountService _accounts;
    private ObservableCollection<string> _errorList = [];
    private bool _isProcessing;

    internal LoginPageViewModel(IScreen screen,
        IObservable<bool> onClosed,
        IGmlClientManager? gmlClientManager = null,
        IStorageService? storageService = null,
        ISystemService? systemService = null,
        IBackendChecker? backendChecker = null,
        ILocalizationService? localizationService = null,
        bool isAddingAccount = false,
        string? login = null) : base(screen, localizationService)
    {
        IsAddingAccount = isAddingAccount;
        Login = login ?? string.Empty;
        _accounts = Locator.Current.GetService<AccountService>()
                    ?? throw new ServiceNotFoundException(typeof(AccountService));

        _screen = (MainWindowViewModel)screen;
        _onClosed = onClosed;

        _storageService = storageService
                          ?? Locator.Current.GetService<IStorageService>()
                          ?? throw new ServiceNotFoundException(typeof(IStorageService));

        _systemService = systemService
                         ?? Locator.Current.GetService<ISystemService>()
                         ?? throw new ServiceNotFoundException(typeof(IStorageService));

        _gmlClientManager = gmlClientManager
                            ?? Locator.Current.GetService<IGmlClientManager>()
                            ?? throw new ServiceNotFoundException(typeof(IGmlClientManager));

        _backendChecker = backendChecker
                          ?? Locator.Current.GetService<IBackendChecker>()
                          ?? throw new ServiceNotFoundException(typeof(IBackendChecker));


        LoginCommand = ReactiveCommand.CreateFromTask(OnAuth);
        Verify2FaCommand = ReactiveCommand.CreateFromTask(OnVerify2Fa);

        // with a name given the password of that account is wanted, not another saved account
        if (!isAddingAccount && login is null)
            RxApp.MainThreadScheduler.Schedule(CheckAuth);
    }

    /// <summary>One more account next to the signed in ones: there is a way back.</summary>
    public bool IsAddingAccount { get; }

    [Reactive] public string Login { get; set; }
    [Reactive] public string Password { get; set; }
    [Reactive] public string TwoFactorCode { get; set; }
    [Reactive] public bool Is2FaVisible { get; set; }

    public bool IsProcessing
    {
        get => _isProcessing;
        set
        {
            this.RaiseAndSetIfChanged(ref _isProcessing, value);
            this.RaisePropertyChanged(nameof(IsNotProcessing));
        }
    }

    public ObservableCollection<string> Errors
    {
        get => _errorList;
        set => this.RaiseAndSetIfChanged(ref _errorList, value);
    }

    public bool IsNotProcessing => !_isProcessing;

    public bool BackendIsActive => !_backendChecker.IsOffline;

    public ICommand LoginCommand { get; set; }
    public ICommand Verify2FaCommand { get; set; }

    private async void CheckAuth()
    {
        var account = await _accounts.Claim();

        if (account is { IsSignedIn: true })
        {
            _screen.Router.Navigate.Execute(new OverviewPageViewModel(_screen, account.User, _onClosed));
            await _gmlClientManager.OpenServerConnection(account.User);
            return;
        }

        if (account is not null)
            Login = account.User.Name;
        else if ((await _accounts.GetAll()).Count > 0)
            ShowError(SystemConstants.Information,
                LocalizationService.GetString(SystemConstants.AccountBusyMessage));
    }

    /// <summary>Asked before the password is sent: signing in would already connect as this player.</summary>
    private async Task<bool> CanSignIn()
    {
        var known = await _accounts.FindByName(Login);
        string? reason = null;

        if (known is not null && _accounts.IsOpenElsewhere(known.User.Uuid))
            reason = SystemConstants.AccountBusyMessage;
        else if (known is null && (await _accounts.GetAll()).Count >= AccountService.Limit)
            reason = SystemConstants.AccountLimitMessage;

        if (reason is null)
            return true;

        ShowError(SystemConstants.InvalidAuthData, LocalizationService.GetString(reason));

        return false;
    }

    private async Task Enter(ILauncherUser user)
    {
        var previous = _accounts.CurrentUuid;

        if (await _accounts.SignIn(user) is not { } account)
        {
            ShowError(SystemConstants.InvalidAuthData, LocalizationService.GetString(
                _accounts.IsOpenElsewhere(user.Uuid)
                    ? SystemConstants.AccountBusyMessage
                    : SystemConstants.AccountLimitMessage));

            // signing in has replaced the connection of the account of this window
            if (previous is not null && await _accounts.Find(previous) is { IsSignedIn: true } current)
                await _gmlClientManager.OpenServerConnection(current.User);

            return;
        }

        foreach (var page in _screen.Router.NavigationStack.OfType<OverviewPageViewModel>())
            page.Detach();

        _screen.Router.NavigateAndReset.Execute(new OverviewPageViewModel(_screen, account.User, _onClosed));
    }

    /// <summary>
    ///     A proxy answers with an HTML page when the server or the site behind it is silent, the parser error of
    ///     that page tells the player nothing.
    /// </summary>
    private string DescribeFailure(Exception exception) =>
        exception is JsonException or HttpRequestException or TaskCanceledException
            ? LocalizationService.GetString(SystemConstants.AuthServiceUnavailable)
            : exception.Message;

    private async Task OnAuth(CancellationToken arg)
    {
        try
        {
            IsProcessing = true;
            Errors.Clear();

            if (!await CanSignIn())
                return;

            Debug.WriteLine("Starting authentication...");
            var authInfo = await _gmlClientManager.Auth(Login, Password, _systemService.GetHwid());
            Debug.WriteLine($"Auth response - IsAuth: {authInfo.User?.IsAuth}, Has2Fa: {authInfo.User?.Has2Fa}");
            Debug.WriteLine($"Auth message: {authInfo.Message}");
            Debug.WriteLine($"Auth details: {string.Join(", ", authInfo.Details)}");

            // Проверяем, требуется ли 2FA по сообщению об ошибке
            if (authInfo.User is not null && authInfo.User.Has2Fa)
            {
                Debug.WriteLine("2FA required based on error message");
                Is2FaVisible = true;
                TwoFactorCode = string.Empty;
                return;
            }

            if (authInfo.User?.IsAuth == true)
            {
                if (authInfo.User.Has2Fa)
                {
                    Debug.WriteLine("User has 2FA enabled, showing 2FA input");
                    Is2FaVisible = true;
                    TwoFactorCode = string.Empty;
                    return;
                }

                Debug.WriteLine("Authentication successful, no 2FA required");
                await Enter(authInfo.User);
                return;
            }

            Debug.WriteLine("Authentication failed");
            if (_screen is { } mainView)
            {
                if (!authInfo.Details.Any())
                    mainView.Manager
                        .CreateMessage(true, "#D03E3E",
                            LocalizationService.GetString(SystemConstants.InvalidAuthData),
                            authInfo.Message)
                        .Dismiss()
                        .WithDelay(TimeSpan.FromSeconds(3))
                        .Queue();

                Errors = new ObservableCollection<string>(authInfo.Details);
            }
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Authentication error: {exception}");
            if (_screen is { } mainView)
            {
                mainView.Manager
                    .CreateMessage(true, "#D03E3E",
                        LocalizationService.GetString(SystemConstants.InvalidAuthData),
                        DescribeFailure(exception))
                    .Dismiss()
                    .WithDelay(TimeSpan.FromSeconds(3))
                    .Queue();
            }

            Debug.WriteLine(exception);
            SentrySdk.CaptureException(exception);
        }
        finally
        {
            IsProcessing = false;
        }
    }

    private async Task OnVerify2Fa(CancellationToken arg)
    {
        try
        {
            IsProcessing = true;
            Errors.Clear();

            Debug.WriteLine($"Verifying 2FA code: {TwoFactorCode}");
            var authInfo = await _gmlClientManager.AuthWith2Fa(Login, Password, _systemService.GetHwid(), TwoFactorCode);
            Debug.WriteLine($"2FA verification response - IsAuth: {authInfo.User?.IsAuth}, Has2Fa: {authInfo.User?.Has2Fa}");
            Debug.WriteLine($"2FA verification message: {authInfo.Message}");
            Debug.WriteLine($"2FA verification details: {string.Join(", ", authInfo.Details)}");

            if (authInfo.User?.IsAuth == true)
            {
                Debug.WriteLine("2FA verification successful");
                Is2FaVisible = false; // Скрываем окно 2FA
                await Enter(authInfo.User);
                return;
            }

            Debug.WriteLine("2FA verification failed");
            if (_screen is { } mainView)
            {
                // Если код неверный, показываем ошибку, но оставляем окно 2FA открытым
                mainView.Manager
                    .CreateMessage(true, "#D03E3E",
                        LocalizationService.GetString(SystemConstants.InvalidAuthData),
                        authInfo.Message ?? "Invalid 2FA code")
                    .Dismiss()
                    .WithDelay(TimeSpan.FromSeconds(3))
                    .Queue();

                if (authInfo.Details.Any())
                {
                    Errors = new ObservableCollection<string>(authInfo.Details);
                }

                // Очищаем поле для ввода кода
                TwoFactorCode = string.Empty;
            }
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"2FA verification error: {exception}");
            if (_screen is { } mainView)
            {
                mainView.Manager
                    .CreateMessage(true, "#D03E3E",
                        LocalizationService.GetString(SystemConstants.InvalidAuthData),
                        DescribeFailure(exception))
                    .Dismiss()
                    .WithDelay(TimeSpan.FromSeconds(3))
                    .Queue();
            }

            Debug.WriteLine(exception);
            SentrySdk.CaptureException(exception);
        }
        finally
        {
            IsProcessing = false;
        }
    }
}
