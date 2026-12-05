using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Gml.Launcher.Core.Content;

namespace Gml.Launcher.Views.Components;

/// <summary>The text of a news item, laid out in the style of the launcher.</summary>
public class FormattedText : StackPanel
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<FormattedText, string?>(nameof(Text));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TextProperty)
            Build();
    }

    private void Build()
    {
        Children.Clear();
        NewsBlockKind? previous = null;

        foreach (var block in NewsMarkup.Read(Text).Blocks)
        {
            // items of one list stay together, everything else gets air
            var gap = previous is null ? 0 :
                block.Kind == NewsBlockKind.Item && previous == NewsBlockKind.Item ? 4 :
                block.Kind == NewsBlockKind.Heading ? 12 : 8;

            Children.Add(block.Kind == NewsBlockKind.Item ? Item(block, gap) : Line(block, gap));
            previous = block.Kind;
        }
    }

    private static TextBlock Line(NewsBlock block, double gap)
    {
        var heading = block.Kind == NewsBlockKind.Heading;
        var line = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = heading ? 14 : 13,
            LineHeight = heading ? 20 : 19,
            FontWeight = heading ? FontWeight.Bold : FontWeight.Medium,
            Foreground = new SolidColorBrush(Color.Parse(heading ? "#FFFFFF" : "#C9CDD4")),
            Margin = new Thickness(0, gap, 0, 0)
        };

        foreach (var run in block.Runs)
        {
            var inline = new Run(run.Text);

            if (run.IsBold && !heading)
            {
                inline.FontWeight = FontWeight.ExtraBold;
                inline.Foreground = Brushes.White;
            }

            line.Inlines!.Add(inline);
        }

        return line;
    }

    private static Grid Item(NewsBlock block, double gap)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("18, *"),
            Margin = new Thickness(0, gap, 0, 0)
        };

        grid.Children.Add(new TextBlock
        {
            Text = block.Marker,
            FontSize = 13,
            LineHeight = 19,
            FontWeight = FontWeight.ExtraBold,
            VerticalAlignment = VerticalAlignment.Top,
            Foreground = new SolidColorBrush(Color.Parse(block.Marker is "+" or "✓" or "▲" ? "#22c55e" : block.Marker == "▼" ? "#f87171" : "#8E949E"))
        });

        var text = Line(block with { Kind = NewsBlockKind.Paragraph }, 0);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        return grid;
    }
}
