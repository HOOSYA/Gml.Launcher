using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Gml.Launcher.Core;
using Gml.Launcher.Core.Services;
using Gml.Launcher.ViewModels.Base;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Sentry;

namespace Gml.Launcher.ViewModels.Components;

public class AccountItem : ViewModelBase
{
    public required string Uuid { get; init; }
    public required string Name { get; init; }
    public required string Initial { get; init; }
    public required string Status { get; init; }
    public required string Folder { get; init; }
    public required bool IsCurrent { get; init; }
    public required bool IsBusy { get; init; }
    public bool CanSwitch => !IsCurrent && !IsBusy;
    [Reactive] public Bitmap? Avatar { get; set; }
}

public class AccountsViewModel : ViewModelBase
{
    private readonly AccountService _accounts;
    private readonly SiteProfileService? _site;
    private readonly Func<string, string> _text;

    public AccountsViewModel(
        AccountService accounts,
        SiteProfileService? site,
        Func<string, string> text,
        Func<string, Task> switchTo,
        Action add,
        Action<Exception> failed)
    {
        _accounts = accounts;
        _site = site;
        _text = text;

        SwitchCommand = ReactiveCommand.CreateFromTask<string>(switchTo);
        AddCommand = ReactiveCommand.Create(add);
        OpenWindowCommand = ReactiveCommand.Create<string>(uuid =>
        {
            try
            {
                AccountService.OpenWindow(uuid);
            }
            catch (Exception exception)
            {
                failed(exception);
            }
        });
    }

    public ReactiveCommand<string, Unit> SwitchCommand { get; }
    public ReactiveCommand<string, Unit> OpenWindowCommand { get; }
    public ReactiveCommand<Unit, Unit> AddCommand { get; }

    [Reactive] public IReadOnlyList<AccountItem> All { get; private set; } = [];

    [Reactive] public bool CanAdd { get; private set; }
    [Reactive] public string Counter { get; private set; } = string.Empty;

    /// <summary>False while files are being downloaded: they go to the folder of the current account.</summary>
    [Reactive] public bool IsEnabled { get; set; } = true;

    public async Task Refresh()
    {
        try
        {
            var saved = await _accounts.GetAll();
            var items = new List<AccountItem>();

            foreach (var account in saved)
            {
                var current = account.User.Uuid == _accounts.CurrentUuid;
                var busy = _accounts.IsOpenElsewhere(account.User.Uuid);
                var folder = await _accounts.GetFolder(account.Slot);

                items.Add(new AccountItem
                {
                    Uuid = account.User.Uuid,
                    Name = account.User.Name,
                    Initial = account.User.Name.Length > 0 ? account.User.Name[..1].ToUpperInvariant() : "?",
                    Folder = folder,
                    IsCurrent = current,
                    IsBusy = busy,
                    Status = _text(current ? SystemConstants.AccountCurrent
                        : busy ? SystemConstants.AccountBusy
                        : account.IsSignedIn ? SystemConstants.AccountReady
                        : SystemConstants.AccountExpired),
                    Avatar = All.FirstOrDefault(a => a.Uuid == account.User.Uuid)?.Avatar
                });
            }

            All = items;
            CanAdd = items.Count < AccountService.Limit;
            Counter = $"{items.Count}/{AccountService.Limit}";

            await LoadAvatars(saved, items);
        }
        catch (Exception exception)
        {
            SentrySdk.CaptureException(exception);
        }
    }

    private async Task LoadAvatars(List<LauncherAccount> saved, List<AccountItem> items)
    {
        if (_site is null)
            return;

        foreach (var item in items.Where(i => i.Avatar is null))
        {
            if (saved.First(a => a.User.Uuid == item.Uuid).AvatarUrl is { Length: > 0 } url)
                item.Avatar = await _site.GetAvatar(url);
        }
    }
}
