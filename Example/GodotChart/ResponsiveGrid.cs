namespace GodotNodeExtension.Example.GodotChart;

using Godot;

/// <summary>
/// A chart-demo grid that keeps its designed maximum column count on a wide page but drops to fewer
/// columns when the page cannot give each cell <see cref="MinCellWidth"/> pixels. The chart demos use
/// this so a narrow window stacks the charts instead of squeezing their axes and titles below the
/// chart's content minimum.
/// <para>
/// The scene still carries its original <c>columns</c> value for the editor preview; this grid adjusts
/// the runtime value from the parent Control's width and never goes above <see cref="MaxColumns"/>.
/// Direct child cells receive the minimum width too, so the grid container cannot compress them below
/// their readable size.
/// </para>
/// </summary>
public partial class ResponsiveGrid : GridContainer
{
    /// <summary>Column count the page is designed for; the grid never exceeds it.</summary>
    [Export]
    public int MaxColumns { get; set; } = 2;

    /// <summary>Width every direct child cell reserves; the chart's content minimum is above 220px.</summary>
    [Export]
    public float MinCellWidth { get; set; } = 300f;

    private Control? _observed;
    private VScrollBar? _verticalBar;

    /// <inheritdoc />
    public override void _Ready()
    {
        // The ScrollContainer is the page's viewport; the VBox directly above this grid can be pushed
        // wider by the grid's own minimum and would then report a width the page does not really have.
        ScrollContainer? scroll = FindAncestor<ScrollContainer>(this);
        _observed = scroll ?? GetParent<Control>();
        if (_observed is not null)
            _observed.Resized += UpdateColumns;
        _verticalBar = scroll?.GetVScrollBar();
        if (_verticalBar is not null)
            _verticalBar.VisibilityChanged += UpdateColumns;

        // Choose the column count before raising the cells' minimum widths. If the two-column minimum
        // were applied first, it could make the surrounding VBox wider than the page and the grid would
        // then measure that inflated width and keep two columns instead of stacking.
        UpdateColumns();

        foreach (Node child in GetChildren())
        {
            if (child is Control cell && cell.CustomMinimumSize.X < MinCellWidth)
                cell.CustomMinimumSize = new Vector2(MinCellWidth, cell.CustomMinimumSize.Y);
        }
    }

    /// <inheritdoc />
    public override void _ExitTree()
    {
        if (_observed is not null)
            _observed.Resized -= UpdateColumns;
        if (_verticalBar is not null)
            _verticalBar.VisibilityChanged -= UpdateColumns;
        _observed = null;
        _verticalBar = null;
    }

    private void UpdateColumns()
    {
        float available = _observed?.Size.X ?? Size.X;
        if (_verticalBar is { Visible: true } bar) available -= bar.Size.X;
        float separation = GetThemeConstant("h_separation");
        float cell = Mathf.Max(1f, MinCellWidth);
        int fits = Mathf.FloorToInt((available + separation) / (cell + separation));
        Columns = Mathf.Clamp(fits, 1, Mathf.Max(1, MaxColumns));
    }

    private static T? FindAncestor<T>(Node node) where T : Node
    {
        for (Node? current = node.GetParent(); current is not null; current = current.GetParent())
            if (current is T match) return match;
        return null;
    }
}
