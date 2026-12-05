using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gml.Client.Interfaces;
using Gml.Client.Models;

namespace Gml.Launcher.Core.Services;

public sealed class LauncherAccount
{
    public AuthLauncherUser User { get; set; } = new();

    /// <summary>1..3. The first one plays in the folder the launcher always had.</summary>
    public int Slot { get; set; }

    public string? AvatarUrl { get; set; }

    public bool IsSignedIn => User.IsAuth && User.ExpiredDate > DateTime.Now;
}

/// <summary>
/// Holds an account for one launcher window. The server kicks a player from the game when a launcher
/// connection of this name is closed, and two games cannot share a folder, so two windows never use one account.
/// </summary>
public sealed class AccountLock : IDisposable
{
    private readonly FileStream _file;

    private AccountLock(string uuid, FileStream file)
    {
        Uuid = uuid;
        _file = file;
    }

    public string Uuid { get; }

    public static AccountLock? TryTake(string directory, string uuid)
    {
        Directory.CreateDirectory(directory);

        try
        {
            var name = string.Concat(uuid.Split(Path.GetInvalidFileNameChars()));

            // the system releases the file even when the launcher is killed
            return new AccountLock(uuid, new FileStream(Path.Combine(directory, $"{name}.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose() => _file.Dispose();
}

/// <summary>Up to three signed in players, each with a game folder of their own.</summary>
public sealed class AccountService
{
    public const int Limit = 3;

    private const string AccountsKey = "Accounts";
    private const string FoldersKey = "AccountFolders";

    private readonly IStorageService _storage;
    private readonly IGmlClientManager _manager;
    private readonly string _lockDirectory;
    private string _mainDirectory;
    private AccountLock? _held;

    public AccountService(IStorageService storage, IGmlClientManager manager, string lockDirectory,
        string? requestedUuid = null)
    {
        _storage = storage;
        _manager = manager;
        _lockDirectory = lockDirectory;
        _mainDirectory = manager.InstallationDirectory;
        RequestedUuid = requestedUuid;
    }

    /// <summary>The account this window was opened for ("-account" argument).</summary>
    public string? RequestedUuid { get; }

    /// <summary>The account of this window.</summary>
    public string? CurrentUuid => _held?.Uuid;

    public async Task<List<LauncherAccount>> GetAll()
    {
        var accounts = await _storage.GetAsync<List<LauncherAccount>>(AccountsKey).ConfigureAwait(false);

        if (accounts is not null)
            return accounts.OrderBy(a => a.Slot).ToList();

        // the player who signed in before there were several accounts
        var user = await _storage.GetAsync<AuthLauncherUser>(StorageConstants.User).ConfigureAwait(false);

        if (user is not { IsAuth: true } || string.IsNullOrEmpty(user.Uuid))
            return [];

        accounts = [new LauncherAccount { User = user, Slot = 1 }];
        await Save(accounts).ConfigureAwait(false);

        return accounts;
    }

    public async Task<LauncherAccount?> Find(string uuid) =>
        (await GetAll().ConfigureAwait(false)).FirstOrDefault(a => a.User.Uuid == uuid);

    public async Task<LauncherAccount?> FindByName(string? name) =>
        (await GetAll().ConfigureAwait(false)).FirstOrDefault(a =>
            string.Equals(a.User.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    public bool IsOpenElsewhere(string uuid)
    {
        if (uuid == CurrentUuid)
            return false;

        using var probe = AccountLock.TryTake(_lockDirectory, uuid);

        return probe is null;
    }

    public async Task<bool> IsAnyOpenElsewhere() =>
        (await GetAll().ConfigureAwait(false)).Any(a => IsOpenElsewhere(a.User.Uuid));

    public AccountLock? TryLock(string uuid) => AccountLock.TryTake(_lockDirectory, uuid);

    /// <summary>
    /// Takes an account for a window which has none yet: the requested one, else the last used one,
    /// else any which no other window holds.
    /// </summary>
    public async Task<LauncherAccount?> Claim()
    {
        var accounts = await GetAll().ConfigureAwait(false);

        if (CurrentUuid is { } current)
            return accounts.FirstOrDefault(a => a.User.Uuid == current);

        var last = (await _storage.GetAsync<AuthLauncherUser>(StorageConstants.User).ConfigureAwait(false))?.Uuid;

        foreach (var account in accounts
                     .OrderByDescending(a => a.User.Uuid == RequestedUuid)
                     .ThenByDescending(a => a.IsSignedIn)
                     .ThenByDescending(a => a.User.Uuid == last))
        {
            if (TryLock(account.User.Uuid) is not { } taken)
                continue;

            await Activate(account, taken).ConfigureAwait(false);

            return account;
        }

        return null;
    }

    /// <summary>Makes the account the one of this window: its lock, its folder.</summary>
    public async Task Activate(LauncherAccount account, AccountLock taken)
    {
        if (!ReferenceEquals(_held, taken))
        {
            _held?.Dispose();
            _held = taken;
        }

        _manager.ChangeInstallationFolder(await GetFolder(account.Slot).ConfigureAwait(false));

        if (account.IsSignedIn)
            await _storage.SetAsync(StorageConstants.User, account.User).ConfigureAwait(false);
    }

    /// <summary>The account of this window is the one to open first next time.</summary>
    public async Task Remember()
    {
        if (CurrentUuid is { } uuid && await Find(uuid).ConfigureAwait(false) is { IsSignedIn: true } account)
            await _storage.SetAsync(StorageConstants.User, account.User).ConfigureAwait(false);
    }

    public void Release()
    {
        _held?.Dispose();
        _held = null;
    }

    /// <summary>
    /// Remembers a signed in player and makes it the account of this window.
    /// Returns null when there are three already, or another window holds the player.
    /// </summary>
    public async Task<LauncherAccount?> SignIn(ILauncherUser user)
    {
        var accounts = await GetAll().ConfigureAwait(false);
        var account = accounts.FirstOrDefault(a => a.User.Uuid == user.Uuid);

        if (account is null && accounts.Count >= Limit)
            return null;

        var taken = user.Uuid == CurrentUuid ? _held : TryLock(user.Uuid);

        if (taken is null)
            return null;

        if (account is null)
        {
            account = new LauncherAccount
            {
                Slot = Enumerable.Range(1, Limit).First(slot => accounts.All(a => a.Slot != slot))
            };
            accounts.Add(account);
        }

        account.User = new AuthLauncherUser
        {
            Name = user.Name,
            AccessToken = user.AccessToken,
            Uuid = user.Uuid,
            ExpiredDate = user.ExpiredDate,
            TextureUrl = user.TextureUrl,
            IsAuth = user.IsAuth,
            Has2Fa = user.Has2Fa
        };

        await Save(accounts).ConfigureAwait(false);
        await Activate(account, taken).ConfigureAwait(false);

        return account;
    }

    public async Task Remove(string uuid)
    {
        var accounts = await GetAll().ConfigureAwait(false);
        accounts.RemoveAll(a => a.User.Uuid == uuid);
        await Save(accounts).ConfigureAwait(false);
        await Forget(uuid).ConfigureAwait(false);
    }

    /// <summary>The server does not accept the saved sign in any more: the password is asked again.</summary>
    public async Task Expire(string uuid)
    {
        var accounts = await GetAll().ConfigureAwait(false);

        if (accounts.FirstOrDefault(a => a.User.Uuid == uuid) is { } account)
        {
            account.User.IsAuth = false;
            account.User.AccessToken = string.Empty;
            await Save(accounts).ConfigureAwait(false);
        }

        await Forget(uuid).ConfigureAwait(false);
    }

    public async Task SetAvatar(string uuid, string url)
    {
        var accounts = await GetAll().ConfigureAwait(false);

        if (accounts.FirstOrDefault(a => a.User.Uuid == uuid) is not { } account || account.AvatarUrl == url)
            return;

        account.AvatarUrl = url;
        await Save(accounts).ConfigureAwait(false);
    }

    public async Task<string> GetFolder(int slot)
    {
        if (slot <= 1)
            return _mainDirectory;

        var folders = await GetFolders().ConfigureAwait(false);

        if (folders.TryGetValue(slot, out var folder) && !string.IsNullOrEmpty(folder))
            return folder;

        // saved at once: moving the first folder later does not move the others
        folders[slot] = folder = Path.Combine(_mainDirectory, "accounts", slot.ToString());
        await _storage.SetAsync(FoldersKey, folders).ConfigureAwait(false);

        return folder;
    }

    /// <summary>Changes the folder of the account of this window. False when another account uses it.</summary>
    public async Task<bool> SetFolder(string path)
    {
        var slot = (CurrentUuid is { } uuid ? await Find(uuid).ConfigureAwait(false) : null)?.Slot ?? 1;
        var folders = await GetFolders().ConfigureAwait(false);

        for (var other = 1; other <= Limit; other++)
        {
            var used = other == 1 ? _mainDirectory : folders.GetValueOrDefault(other);

            if (other != slot && used is not null && IsSameFolder(used, path))
                return false;
        }

        if (slot == 1)
        {
            _mainDirectory = path;
            await _storage.SetAsync(StorageConstants.InstallationDirectory, path).ConfigureAwait(false);
        }
        else
        {
            folders[slot] = path;
            await _storage.SetAsync(FoldersKey, folders).ConfigureAwait(false);
        }

        _manager.ChangeInstallationFolder(path);

        return true;
    }

    /// <summary>Starts one more launcher, signed in as the given player.</summary>
    public static void OpenWindow(string uuid)
    {
        var start = new ProcessStartInfo { FileName = Environment.ProcessPath!, UseShellExecute = false };
        start.ArgumentList.Add("-account");
        start.ArgumentList.Add(uuid);
        // this window has checked the version already, and a running exe cannot be replaced
        start.ArgumentList.Add("-skip-update");

        Process.Start(start);
    }

    private static bool IsSameFolder(string left, string right) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private async Task Forget(string uuid)
    {
        var last = await _storage.GetAsync<AuthLauncherUser>(StorageConstants.User).ConfigureAwait(false);

        if (last?.Uuid == uuid)
            await _storage.SetAsync<AuthLauncherUser?>(StorageConstants.User, null).ConfigureAwait(false);

        if (CurrentUuid == uuid)
            Release();
    }

    private async Task<Dictionary<int, string>> GetFolders() =>
        await _storage.GetAsync<Dictionary<int, string>>(FoldersKey).ConfigureAwait(false) ?? new();

    private Task Save(List<LauncherAccount> accounts) => _storage.SetAsync(AccountsKey, accounts);
}
