namespace GodotNodeExtension.Component.GodotChart.Marks;

using Geo;
using System;
using System.Collections.Generic;
using Godot;
using Canvas;

/// <summary>
/// Draws a topological graph in a geographic frame: a point at each node's coordinate, a line for each edge
/// between two of them. This is the base layer of a map whose geometry is the connection rather than an outline -
/// a metro network, a star chart, a supply chain - and, like the other geometry-layer marks, it is <b>not</b>
/// hit-tested: the layers a page puts over it (bubbles on its nodes, paths or flows along its edges) are what a
/// reader interacts with.
/// <para>
/// A graph brings no coordinate system of its own: a node's position is in the frame's own units, so a plane
/// frame draws a diagram in the layout the data has and a WGS84 frame draws the same nodes on a map.
/// </para>
/// </summary>
public sealed class GeoGraphMark : GeoMark
{
    /// <inheritdoc />
    public override GeoGeometrySource Source => GeoGeometrySource.Graph;

    /// <summary>The graph to draw, or empty (the default) to draw nothing.</summary>
    public GeoGraph Graph { get; set; } = new([], []);

    /// <summary>Radius of a node, in pixels; 0 draws no node.</summary>
    public float NodeRadius { get; set; } = 3f;

    /// <summary>Colour of a node.</summary>
    public Color NodeColor { get; set; } = new(0.86f, 0.89f, 0.95f);

    /// <summary>Width of an edge, in pixels.</summary>
    public float EdgeWidth { get; set; } = 1.2f;

    /// <summary>Colour of an edge; a diagram is read under the data, so the default is a quiet one.</summary>
    public Color EdgeColor { get; set; } = new(0.55f, 0.62f, 0.72f, 0.6f);

    /// <summary>Whether an edge that has a direction is drawn with an arrow head at its target.</summary>
    public bool ShowArrowHead { get; set; } = true;

    /// <summary>Length of an arrow head, in pixels.</summary>
    public float ArrowHeadScale { get; set; } = 8f;

    /// <summary>Half the opening of an arrow head, as a multiple of its length: narrow enough to read as an arrow.</summary>
    private const double ArrowSpread = 0.45;

    private ProjectionCache<GraphLayer> _projection;
    private int _configHash;

    /// <inheritdoc />
    public override void Render(MarkContext ctx)
    {
        var layer = Projected(ctx);
        if (layer.Nodes.Count == 0 && layer.Edges.Count == 0) return;

        float animation = ComputeAnimProgress(ctx);
        float opacity = Mathf.Clamp(ctx.Animation.GlobalOpacity * animation, 0f, 1f);
        if (opacity <= 0f) return;

        var paint = ShapePaint(ctx);
        var edge = EdgeColor with { A = EdgeColor.A * opacity };
        var node = NodeColor with { A = NodeColor.A * opacity };

        // Edges first, then the nodes over them: a node the lines pass under reads as a crossing rather than as a
        // stop. Each line starts from a reset path - a stroke does not consume the path, so reusing one would
        // draw every earlier edge again at this width.
        foreach (var (from, to, arrow) in layer.Edges)
        {
            paint.SetColor(edge).SetStrokeWidth(EdgeWidth).SetAntiAlias(true).SetLineCap(LineCap.Round);
            var shape = ShapePath(ctx);
            shape.MoveTo((float)from.X, (float)from.Y).LineTo((float)to.X, (float)to.Y);
            ctx.Canvas.Stroke(shape, paint);

            if (!arrow || !(ArrowHeadScale > 0f)) continue;
            var head = ShapePath(ctx);
            var (left, right) = ArrowHead(from, to, ArrowHeadScale);
            head.MoveTo((float)left.X, (float)left.Y).LineTo((float)to.X, (float)to.Y)
                .LineTo((float)right.X, (float)right.Y);
            ctx.Canvas.Stroke(head, paint);
        }

        if (!(NodeRadius > 0f)) return;
        foreach (var (_, point) in layer.Nodes)
        {
            paint.SetColor(node);
            var shape = ShapePath(ctx).Circle((float)point.X, (float)point.Y, NodeRadius);
            ctx.Canvas.Fill(shape, paint);
        }
    }

    /// <summary>The projected graph, built once per layout and once per change of the mark's own knobs.</summary>
    private GraphLayer Projected(MarkContext ctx)
    {
        int config = HashCode.Combine(
            HashCode.Combine(Graph, NodeColor, EdgeColor),
            HashCode.Combine(NodeRadius, EdgeWidth, ShowArrowHead, ArrowHeadScale));
        if (config != _configHash)
        {
            _projection = default;
            _configHash = config;
        }
        return GetProjection(ctx, ref _projection, Build);
    }

    private GraphLayer Build(MarkContext ctx)
    {
        if (ctx.GeoViewport is not { } viewport || Graph.Nodes.Count == 0) return new GraphLayer([], []);

        var byId = new Dictionary<string, GeoPoint>(Graph.Nodes.Count);
        var nodes = new List<(string Id, GeoPoint Point)>(Graph.Nodes.Count);
        foreach (var node in Graph.Nodes)
        {
            var screen = viewport.Project(node.X, node.Y, ctx.Plot);
            var point = new GeoPoint(screen.X, screen.Y);
            byId[node.Id] = point;
            nodes.Add((node.Id, point));
        }

        var edges = new List<(GeoPoint From, GeoPoint To, bool Arrow)>(Graph.Edges.Count);
        foreach (var edge in Graph.Edges)
        {
            // The graph drops an edge whose ends are not both present, so this is a lookup that always finds
            // them - and a guard that keeps a hand-built graph from throwing mid-frame if that ever changes.
            if (!byId.TryGetValue(edge.SourceId, out var from)) continue;
            if (!byId.TryGetValue(edge.TargetId, out var to)) continue;
            edges.Add((from, to, ShowArrowHead && edge.Directed));
        }
        return new GraphLayer(nodes, edges);
    }

    /// <summary>
    /// The two base points of an arrow head: one at the target, looking back along the edge, instead of a
    /// filled triangle - a diagram's lines are what carries the direction, and a filled head would weigh more
    /// than the line it ends.
    /// </summary>
    private static (GeoPoint Left, GeoPoint Right) ArrowHead(GeoPoint from, GeoPoint to, float length)
    {
        double dx = from.X - to.X;
        double dy = from.Y - to.Y;
        double distance = Math.Sqrt((dx * dx) + (dy * dy));
        if (!(distance > 0)) return (to, to);

        double unitX = dx / distance;
        double unitY = dy / distance;
        double baseX = to.X + (unitX * length);
        double baseY = to.Y + (unitY * length);
        double wingX = -unitY * ArrowSpread * length;
        double wingY = unitX * ArrowSpread * length;
        return (new GeoPoint(baseX + wingX, baseY + wingY), new GeoPoint(baseX - wingX, baseY - wingY));
    }

    /// <summary>The graph in screen coordinates: nodes by id, and the edges that join two of them.</summary>
    private sealed record GraphLayer(IReadOnlyList<(string Id, GeoPoint Point)> Nodes,
                                     IReadOnlyList<(GeoPoint From, GeoPoint To, bool Arrow)> Edges);
}
