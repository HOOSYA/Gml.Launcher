using System;
using System.Collections.Generic;
using System.Globalization;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Concurrency;
using System.Windows.Input;
using Avalonia.Media;
using Gml.Launcher.Models;
using Splat;
using Gml.Client;
using System.Threading.Tasks;
using Gml.Client.Interfaces;
using Gml.Client.Models;
using Gml.Dto.News;
using Gml.Launcher.Assets;
using Gml.Launcher.Core;
using Gml.Launcher.Core.Services;
using Gml.Launcher.ViewModels.Base;
using GmlCore.Interfaces;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Sentry;

namespace Gml.Launcher.ViewModels.Pages;

public class ProfilePageViewModel : PageViewModelBase
{
    private readonly IGmlClientManager _manager;
    [Reactive] public string TextureUrl { get; set; }
    [Reactive] public ILauncherUser LauncherUser { get; set; }

    [Reactive] public ObservableCollection<NewsReadDto> News { get; set; } = [];

    [Reactive] public IReadOnlyList<SiteStat>? Stats { get; set; }
    [Reactive] public IReadOnlyList<SitePunishment>? Punishments { get; set; }
    [Reactive] public bool CanVote { get; set; }
    [Reactive] public IReadOnlyList<SiteUpdate>? Updates { get; set; }
    public ICommand LogoutCommand { get; }

    internal ProfilePageViewModel(
        IScreen screen,
        ILauncherUser launcherUser,
        IGmlClientManager manager,
        ICommand logoutCommand,
        ILocalizationService? localizationService = null) : base(screen,
        localizationService)
    {
        LauncherUser = launcherUser ?? throw new ArgumentNullException(nameof(launcherUser));
        _manager = manager;
        LogoutCommand = logoutCommand;

        LoadSiteProfile();
        RxApp.TaskpoolScheduler.Schedule(LoadData);
    }

    public new string Title => LocalizationService.GetString(SystemConstants.MainPageTitle);

    private async void LoadData()
    {
        try
        {
            await LoadNews();
            Debug.WriteLine($"[{DateTime.Now:HH:mm:ss:fff}] Loading texture data...]");
            var userTextureInfo = await _manager.GetTexturesByName(LauncherUser.Name);

            if (userTextureInfo is null)
                return;

            TextureUrl = userTextureInfo.FullSkinUrl ?? string.Empty;
            Debug.WriteLine($"[{DateTime.Now:HH:mm:ss:fff}] Textures updated: {TextureUrl}");
        }
        catch (Exception exception)
        {
            SentrySdk.CaptureException(exception);
        }
    }
    private async void LoadSiteProfile()
    {
        if (Locator.Current.GetService<SiteProfileService>() is not { } site)
            return;

        Show(site.GetLast(LauncherUser.AccessToken));
        Show(await site.GetProfile(LauncherUser.AccessToken));
    }

    private void Show(SiteProfile? profile)
    {
        if (profile is null)
            return;

        var russian = CultureInfo.GetCultureInfo("ru-RU");
        IBrush plain = Brushes.White;
        var roleBrush = Color.TryParse(profile.RoleColor, out var color) ? new SolidColorBrush(color) : plain;

        var stats = new List<SiteStat> { new("Баланс", profile.Balance, plain) };

        if (profile.RoleName.Length > 0)
            stats.Add(new("Группа", profile.RoleName, roleBrush));

        if (profile.Registered is { } registered)
            stats.Add(new("На проекте с", registered.ToLocalTime().ToString("d MMM yyyy", russian), plain));

        if (profile.PlaytimeSeconds is { } seconds)
            stats.Add(new("Наиграно", $"{seconds / 3600} ч {seconds % 3600 / 60} мин", plain));

        Stats = stats;
        Punishments = profile.Punishments;
        CanVote = profile.CanVote;
        Updates = profile.Updates;
    }

    private async Task LoadNews()
    {
        try
        {
            var news = await _manager.GetNews();

            News = new ObservableCollection<NewsReadDto>(news.Data?.Take(3) ?? []);
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
        }
    }

}
