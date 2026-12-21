using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace SpaceShift.App.Controls;

public sealed record UsageSegment(Brush Brush, double Value);

/// <summary>A drive's space as a bar of coloured segments. Mirrors itself in right-to-left layouts.</summary>
public sealed partial class UsageBar : UserControl
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<UsageSegment>), typeof(UsageBar),
        new PropertyMetadata(null, (d, _) => ((UsageBar)d).Rebuild()));

    private readonly Grid _grid;

    public UsageBar()
    {
        _grid = new Grid { ColumnSpacing = 2 };
        Content = new Border
        {
            Height = 12,
            CornerRadius = new CornerRadius(6),
            Background = Res.Brush("ChartFreeBrush"),
            Child = _grid,
        };
        IsTabStop = false;
    }

    public IReadOnlyList<UsageSegment>? Segments
    {
        get => (IReadOnlyList<UsageSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    private void Rebuild()
    {
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        var segments = Segments ?? [];
        int column = 0;
        foreach (var segment in segments.Where(s => s.Value > 0))
        {
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(segment.Value, GridUnitType.Star) });
            var rect = new Rectangle { Fill = segment.Brush };
            Grid.SetColumn(rect, column++);
            _grid.Children.Add(rect);
        }
    }
}
