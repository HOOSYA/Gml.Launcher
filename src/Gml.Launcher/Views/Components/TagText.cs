using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Gml.Launcher.Views.Components;

/// <summary>The words of a tag, white or in the colour chosen by the administrator.</summary>
public class TagText : TextBlock
{
    public static readonly StyledProperty<string?> ColorProperty =
        AvaloniaProperty.Register<TagText, string?>(nameof(Color));

    public TagText()
    {
        FontSize = 13;
        FontWeight = FontWeight.SemiBold;
        Foreground = Brushes.White;
    }

    public string? Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    protected override System.Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ColorProperty)
            Foreground = Avalonia.Media.Color.TryParse(Color, out var color) ? new SolidColorBrush(color) : Brushes.White;
    }
}
