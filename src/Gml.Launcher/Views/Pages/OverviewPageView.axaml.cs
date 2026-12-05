using System;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.ReactiveUI;
using Gml.Launcher.ViewModels.Pages;
using ReactiveUI;

namespace Gml.Launcher.Views.Pages;

public partial class OverviewPageView : ReactiveUserControl<OverviewPageViewModel>
{
    public OverviewPageView()
    {
        this.WhenActivated(disposables => { });
        AvaloniaXamlLoader.Load(this);

        // the balance changes on the site: ask again on every return to the page and once a minute
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) => ViewModel?.RefreshSiteProfile();

        AttachedToVisualTree += (_, _) =>
        {
            ViewModel?.RefreshSiteProfile();
            timer.Start();
        };
        DetachedFromVisualTree += (_, _) => timer.Stop();
        DataContextChanged += (_, _) => ViewModel?.RefreshSiteProfile();
    }
}
