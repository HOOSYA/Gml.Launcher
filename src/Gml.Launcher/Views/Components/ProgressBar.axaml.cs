using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;

namespace Gml.Launcher.Views.Components;

public class ProgressBar : TemplatedControl
{
    public static readonly StyledProperty<string> PercentageProperty = AvaloniaProperty.Register<ProgressBar, string>(
        nameof(Percentage), "50");

    public static readonly StyledProperty<string> DescriptionProperty = AvaloniaProperty.Register<ProgressBar, string>(
        nameof(Description), "Загружено: 1596 / 6599");

    public static readonly StyledProperty<string> HeadlineProperty = AvaloniaProperty.Register<ProgressBar, string>(
        nameof(Headline), "Обновление");

    public static readonly StyledProperty<string> SpeedProperty = AvaloniaProperty.Register<ProgressBar, string>(
        nameof(Speed), string.Empty);

    public static readonly StyledProperty<ICommand?> CancelCommandProperty =
        AvaloniaProperty.Register<ProgressBar, ICommand?>(nameof(CancelCommand));

    public static readonly StyledProperty<bool> CanCancelProperty =
        AvaloniaProperty.Register<ProgressBar, bool>(nameof(CanCancel));

    public ICommand? CancelCommand
    {
        get => GetValue(CancelCommandProperty);
        set => SetValue(CancelCommandProperty, value);
    }

    public bool CanCancel
    {
        get => GetValue(CanCancelProperty);
        set => SetValue(CanCancelProperty, value);
    }

    public string Headline
    {
        get => GetValue(HeadlineProperty);
        set => SetValue(HeadlineProperty, value);
    }

    public string Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string Percentage
    {
        get => GetValue(PercentageProperty);
        set => SetValue(PercentageProperty, value);
    }

    public string Speed
    {
        get => GetValue(SpeedProperty);
        set => SetValue(SpeedProperty, value);
    }
}
