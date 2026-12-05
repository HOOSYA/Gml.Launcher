using System.Windows.Input;
using Gml.Launcher.Core.Content;
using Gml.Launcher.ViewModels.Base;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace Gml.Launcher.ViewModels.Components;

public class NewsCardViewModel : ViewModelBase
{
    public NewsCardViewModel(NewsEntry entry, bool isExpanded)
    {
        Entry = entry;
        // a short one has nothing to unfold
        IsLong = entry.Text.Length > 450;
        IsExpanded = isExpanded || !IsLong;
        ToggleCommand = ReactiveCommand.Create(() => { IsExpanded = !IsExpanded; });
    }

    public NewsEntry Entry { get; }
    public bool IsLong { get; }
    public ICommand ToggleCommand { get; }

    [Reactive] public bool IsExpanded { get; set; }
}
