using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;

namespace GodotNodeExtension.Example.GodotChart;

/// <summary>
/// Geographic page: one GeoJSON file of the United States - the contiguous 48 states plus the District of
/// Columbia, from Natural Earth's public domain boundaries, read at runtime and never fetched from the network -
/// drawn in thirteen sections of a scrolling page.
/// <para>
/// The map is the <b>mainland only</b>: Alaska, Hawaii and Puerto Rico are not in the file, because a Mercator
/// map draws them far away from the mainland - and larger than life, since the projection stretches with latitude
/// - so they would decide the framing and squeeze the states the page is about. A page that needs them draws them
/// in a second frame of their own.
/// </para>
/// <para>
/// The sections build on each other: a choropleth shades the states by a value; the geometry layer draws the same
/// states as outlines and nothing else, which is what a base map is; bubbles put one mark per city at the
/// coordinate the row carries; flows draw curves between cities; a layered section puts all three in one frame;
/// the field sections paint a temperature field, its isolines, classed bands and a density surface; and the
/// remaining sections bin the cities into hexagons, draw the routes as paths, the network as a graph, and the
/// states' people as dot density.
/// </para>
/// <para>
/// The value table and the city table live in this script: a map page joins its own data to a map file, and the
/// join is <see cref="GeoDataJoiner"/>'s job - by state <c>name</c> here, with a lenient comparer, warning when a
/// state finds no row. The values are approximate 2020 populations in millions, for illustration.
/// </para>
/// </summary>
public partial class ChartGeoDemo : Control
{
    /// <summary>Choropleth: the states shaded by their value.</summary>
    [Export] public ChartView Choropleth { get; set; } = null!;

    /// <summary>Geometry layer: the same states as outlines only, with no legend.</summary>
    [Export] public ChartView BaseMap { get; set; } = null!;

    /// <summary>Bubbles: one mark per city, at the coordinate its row carries.</summary>
    [Export] public ChartView Bubbles { get; set; } = null!;

    /// <summary>Flows: one curve per route, width and colour by volume.</summary>
    [Export] public ChartView Flows { get; set; } = null!;

    /// <summary>All three layers in one frame.</summary>
    [Export] public ChartView Layers { get; set; } = null!;

    /// <summary>A field over the map: the cities as a density, drawn with a colour ramp.</summary>
    [Export] public ChartView HeatMap { get; set; } = null!;

    /// <summary>The same density field with its isolines: bands and the lines through them.</summary>
    [Export] public ChartView Contours { get; set; } = null!;

    /// <summary>The cities binned into a hexagonal grid: the density the bubbles cannot show.</summary>
    [Export] public ChartView Hexbins { get; set; } = null!;

    /// <summary>The routes as plain lines, widened by their volume.</summary>
    [Export] public ChartView Paths { get; set; } = null!;

    /// <summary>The cities and routes as a graph: the network itself, drawn in the map's frame.</summary>
    [Export] public ChartView Network { get; set; } = null!;

    /// <summary>The same field in classes: flat bands whose edges are the isotherms, as a printed map has it.</summary>
    [Export] public ChartView Banded { get; set; } = null!;

    /// <summary>The same cities summed through a kernel: the density as one smooth surface.</summary>
    [Export] public ChartView HeatSpots { get; set; } = null!;

    /// <summary>The states' population as dots: one per half a million people, placed inside the state.</summary>
    [Export] public ChartView Dots { get; set; } = null!;

    /// <summary>
    /// Renders the page's field with a shader, or null (a scene without the node, a device without shader
    /// support) to let the field marks raster it themselves. The node is wired in the scene, like every other
    /// reference this page holds.
    /// </summary>
    [Export] public GodotFieldRasterizer? FieldRasterizer { get; set; }

    /// <summary>
    /// The ramp the rasteriser paints the field with: its stops say which colour a temperature gets, and its
    /// interpolation mode says how - a constant one turns the same field into the bands of a printed map. Null
    /// uses the page's own cold-to-warm default.
    /// </summary>
    [Export] public Gradient? FieldRamp { get; set; }

    /// <summary>The map file this page reads.</summary>
    private const string MapPath = "res://Example/GodotChart/Assets/geo-us-mainland.geojson";

    /// <summary>Field the value table is read with; also the join key on the map side.</summary>
    private const string JoinField = "category";

    /// <summary>Value the colour ramp is scaled to: the largest state value in the table.</summary>
    private const double ValueCeiling = 40.0;

    /// <summary>Approximate population in millions, for illustration; the join is by state name.</summary>
    private const string Population =
        "California=39.5\nTexas=29.1\nFlorida=21.5\nNew York=20.2\nPennsylvania=13.0\nIllinois=12.8\n" +
        "Ohio=11.8\nGeorgia=10.7\nNorth Carolina=10.4\nMichigan=10.1\nNew Jersey=9.3\nVirginia=8.6\n" +
        "Washington=7.7\nArizona=7.2\nMassachusetts=7.0\nTennessee=6.9\nIndiana=6.8\nMissouri=6.2\n" +
        "Maryland=6.2\nWisconsin=5.9\nColorado=5.8\nMinnesota=5.7\nSouth Carolina=5.1\nAlabama=5.0\n" +
        "Louisiana=4.7\nKentucky=4.5\nOregon=4.2\nOklahoma=4.0\nConnecticut=3.6\nUtah=3.3\nIowa=3.2\n" +
        "Nevada=3.1\nArkansas=3.0\nMississippi=3.0\nKansas=2.9\nNew Mexico=2.1\nNebraska=1.9\n" +
        "Idaho=1.8\nWest Virginia=1.8\nNew Hampshire=1.4\nMaine=1.4\nMontana=1.1\n" +
        "Rhode Island=1.1\nDelaware=1.0\nSouth Dakota=0.9\nNorth Dakota=0.8\nVermont=0.6\n" +
        "Wyoming=0.6\nDistrict of Columbia=0.7";

    // The chart instance each section has already been framed on. Keyed by instance, not a one-shot flag:
    // a section that rebuilds its chart (a resize, an edit) gets a new GeoViewport, and the frame that the
    // rebuilt chart set for itself is the one from EstimatedPlot - the estimate the title and the legend
    // cannot account for. Framing again per chart instance is what keeps one section at one scale.
    private readonly Dictionary<ChartView, Chart> _framed = [];
    private IReadOnlyList<GeoFeature> _states = [];
    private GeoBounds _bounds;
    private readonly List<string> _issues = [];

    /// <summary>
    /// Read the map and wire the thirteen sections. Every section frames the same extent - the map's own bounds - so
    /// the sections can be compared by eye, except the point and flow sections: those place the coordinates their
    /// own rows carry, and the view frames them on its own.
    /// </summary>
    public override void _Ready()
    {
        _states = GeoJsonReader.ParseFile(MapPath, _issues);
        if (_states.Count == 0 || GeoMath.BoundsOf(_states) is not { } bounds)
        {
            GD.PushWarning($"[ChartGeoDemo] no states read from {MapPath}.");
            return;
        }
        _bounds = bounds;

        var values = ValueTable();

        Configure(Choropleth, shade: true);
        Choropleth.SetValues(values);

        Configure(BaseMap, shade: false);
        BaseMap.SetValues(values);

        // The point layer, drawn on the base map of the section above: the same recipe every map section uses
        // (the states as outlines), plus a mark that places its own rows - the rows carry the coordinates, so
        // the map only has to provide the frame.
        Configure(Bubbles, shade: false);
        AddLayer(Bubbles, LayerBubbles(), xField: "lon", yField: "lat");

        // And the flow layer, on the same base map.
        Configure(Flows, shade: false);
        AddLayer(Flows, LayerFlows(), xField: null, yField: null);

        // All three layers in one frame: the states from the map file, the cities and the routes from tables.
        Configure(Layers, shade: false);
        Layers.SetValues(values);
        AddLayer(Layers, LayerBubbles(), xField: "lon", yField: "lat");
        AddLayer(Layers, LayerFlows(), xField: null, yField: null);

        // A banded weather map: the same field as sections 6 and 7, in classes - the colour changes at the
        // isotherms, so the bands and the lines agree by construction.
        WhenVisible(Banded, () =>
        {
            var field = JanuaryField;

            // The bands are geometry: each class is the region its lower break encloses, filled as a path - so an
            // edge between two classes is a vector edge and stays one at any zoom.
            // Its key is the axis itself: one flat cell per class, the isotherms named where the cells meet. The
            // classes take the colours of the ramp the sections above draw, so the page's two readings of the same
            // field agree class for class - and the legend and the picture read the same scale, so they cannot
            // disagree either.
            Banded.Legend = LegendPosition.Bottom;
            Banded.ConfigureChart = chart => chart.Scale(
                Channel.Color,
                ClassColorScale.FromRamp(new SequentialColorScale(FieldMin, FieldMax), Isotherms()));
            AddLayer(Banded, new GeoFieldBandMark
                     {
                         Field = field,
                         Breaks = Isotherms(),
                         ClipFeatures = _states,
                         Resolution = 256,
                     },
                     xField: null, yField: null);
            // The borders over the bands, then the isotherms that name the boundaries.
            AddLayer(Banded, BaseMapLayer(), xField: null, yField: null);
            AddLayer(Banded, new GeoContourMark
            {
                Field = field,
                Levels = Isotherms(),
                LineWidth = 1.4f,
                ClipFeatures = _states,
            }, xField: null, yField: null);

            Banded.Refresh();
        });

        // Density, lines and the network: the same twelve cities and seven routes, three more readings of them.
        Configure(Hexbins, shade: false);
        // A density has no column to encode: the cells are coloured by what fell into them, not by a row's value,
        // so the layer is added without the size and colour encodes AddLayer would bind.
        AddLayerWithoutEncodes(Hexbins, LayerHexbins(), xField: "lon", yField: "lat");

        Configure(Paths, shade: false);
        AddLayer(Paths, LayerPaths(), xField: null, yField: null);

        Configure(Network, shade: false);
        AddLayer(Network, LayerNetwork(), xField: null, yField: null);

        // …and the density reading of the same cities: not which cell they fall in but the surface they make.
        Configure(HeatSpots, shade: false);
        AddLayerWithoutEncodes(HeatSpots, LayerHeatSpots(), xField: "lon", yField: "lat");

        // …and the same state values as dots: how many, not which colour - one dot per half a million people.
        Configure(Dots, shade: false);
        Dots.SetValues(values);
        AddLayer(Dots, LayerDots(), xField: null, yField: null);

        // The field sections are the expensive ones (a metre-long list of samples, a raster, a coverage mask),
        // and they sit below the fold: their layers are wired the first time the section is actually on screen, so
        // a page that opens on section 1 does not wait for a weather map nobody has scrolled to yet.
        WhenVisible(HeatMap, () =>
        {
            // The field first: building it is what reads the range the legend is drawn over.
            var field = PrepareFieldRasterizer();

            // A field is a continuous quantity, so the legend is a ramp - and the ramp it draws is the scale's own
            // default gradient, which is the gradient the rasteriser paints with (see DefaultFieldRamp).
            HeatMap.Legend = LegendPosition.Bottom;
            HeatMap.ConfigureChart = chart => chart.Scale(Channel.Color, new SequentialColorScale(FieldMin, FieldMax));
            AddLayer(HeatMap, new GeoFieldFillMark
                     {
                         Field = field, Opacity = 0.7f, ClipFeatures = _states, Rasterizer = FieldRasterizer,
                     },
                     xField: null, yField: null);
            // The map's own outlines over the field: a translucent field over thin lines leaves the lines barely
            // there, and a weather map keeps its administrative borders on top of the colours.
            AddLayer(HeatMap, BaseMapLayer(), xField: null, yField: null);

            // The layers arrive long after the node built its chart, and a chart does not look for marks it was
            // not told about: <see cref="ChartView.Repaint"/> would only draw the frame it already has, which is
            // why the section stayed empty until this became a rebuild.
            HeatMap.Refresh();
            DrawAgainWhenPublished(HeatMap, FieldRasterizer);
        });

        WhenVisible(Contours, () =>
        {
            // The field first: building it is what reads the range the legend is drawn over.
            var field = PrepareFieldRasterizer();

            Contours.Legend = LegendPosition.Bottom;
            Contours.ConfigureChart = chart => chart.Scale(Channel.Color, new SequentialColorScale(FieldMin, FieldMax));
            AddLayer(Contours, new GeoFieldFillMark
                     {
                         Field = field, Opacity = 0.7f, ClipFeatures = _states, Rasterizer = FieldRasterizer,
                     },
                     xField: null, yField: null);
            // The same base map as the section above, in the same place in the stack: the field, then the map's
            // borders, then the isolines - what a printed weather map does, the lines being the subject.
            AddLayer(Contours, BaseMapLayer(), xField: null, yField: null);
            AddLayer(Contours, new GeoContourMark
            {
                Field = JanuaryField,
                Levels = Isotherms(),
                LineWidth = 1.6f,
                ClipFeatures = _states,
            }, xField: null, yField: null);

            // As in the heat map above: the mark is new to a chart that already exists, so the node has to build
            // again rather than redraw.
            Contours.Refresh();
            DrawAgainWhenPublished(Contours, FieldRasterizer);
        });

        foreach (var view in AllSections())
        {
            view.Modulate = new Color(1f, 1f, 1f, 0f);   // revealed once the real plot framed it (see _Process)
            _framed.Remove(view);
        }
    }

    /// <summary>
    /// Refine the frame once the chart has laid itself out. <see cref="Configure"/> frames the map while the
    /// chart is being built, when the plot rectangle can only be estimated - and a section's title and legend
    /// take room that the estimate cannot see, which would crop the map. The real plot is known after the first
    /// frame, so the fit runs again on it and the map lands inside the section.
    /// </summary>
    public override void _Process(double delta)
    {
        // A chart renders when something invalidates it, and the rasteriser's picture is not something a mark can
        // notice: the sections wired below are drawn once more as soon as the picture they draw exists.
        for (int i = _awaitingPicture.Count - 1; i >= 0; i--)
        {
            var (view, rasteriser) = _awaitingPicture[i];
            if (!rasteriser.IsAvailable) continue;
            _awaitingPicture.RemoveAt(i);
            view.Refresh();
        }

        if (_deferred.Count > 0)
        {
            var screen = GetViewportRect();
            for (int i = _deferred.Count - 1; i >= 0; i--)
            {
                var (view, wire) = _deferred[i];
                if (!view.GetGlobalRect().Intersects(screen)) continue;
                _deferred.RemoveAt(i);
                wire();
            }
        }

        foreach (var view in AllSections())
        {
            if (view.Chart is not { } chart || chart.CurrentPlotArea is not { } plot || plot.Width <= 0f)
                continue;
            if (_framed.TryGetValue(view, out var framed) && ReferenceEquals(framed, chart)) continue;

            // The real plot is the only plot a map can be fitted to: an estimate of it (taken while the chart
            // is still being built, before its size is known) fits the map into the wrong rectangle - which
            // draws it at the wrong scale and leaves it there. The section stays invisible until this runs, so
            // the frame the reader sees is the first one that was drawn.
            chart.FitGeoBounds(_bounds.MinX, _bounds.MinY, _bounds.MaxX, _bounds.MaxY, plot, 0.03f);
            // The chart was changed behind the view's back, so the view has to be told to draw again: without
            // this the surface keeps the picture from before the fit (the world, or the grid frame the view
            // built itself) and only catches up when something else rebuilds the chart - which is what made the
            // section appear to change scale when the pointer entered it.
            view.Repaint();
            view.Modulate = Colors.White;
            _framed[view] = chart;
        }
    }

    /// <summary>
    /// Draw <paramref name="view"/> once more when <paramref name="rasteriser"/> has a picture to draw: the
    /// picture is read back a tick after the field is handed over, and a chart that was already rendered in that
    /// tick would keep its own raster until something else invalidated it.
    /// </summary>
    private void DrawAgainWhenPublished(ChartView view, GodotFieldRasterizer? rasteriser)
    {
        if (rasteriser is null || rasteriser.IsAvailable) return;
        _awaitingPicture.Add((view, rasteriser));
    }

    /// <summary>The thirteen sections, in page order.</summary>
    private IEnumerable<ChartView> AllSections()
    {
        yield return Choropleth;
        yield return BaseMap;
        yield return Bubbles;
        yield return Flows;
        yield return Layers;
        yield return HeatMap;
        yield return Contours;
        yield return Banded;
        yield return Hexbins;
        yield return Paths;
        yield return Network;
        yield return HeatSpots;
        yield return Dots;
    }

    /// <summary>
    /// Wire one map section: the geometry of every state, the layer role, and the frame. The mark joins its
    /// geometry to the view's rows by the category field, with the lenient comparer - a table out of a
    /// spreadsheet has whitespace and case to spare.
    /// </summary>
    private void Configure(ChartView view, bool shade)
    {
        view.Legend = shade ? LegendPosition.Bottom : LegendPosition.None;
        view.ConfigureMark(mark =>
        {
            if (mark is not GeoAreaMark area) return;
            area.Features = _states;
            area.RowField = JoinField;
            area.FeatureKey = "name";
            area.KeyComparer = GeoDataJoiner.LooseKeys;
            area.Shade = shade;
            // A base map has no data of its own to join: the sections that draw one put their values in the
            // layer above it, so a join that finds nothing there is not worth a warning.
            area.Missing = shade ? GeoJoinMissing.Report : GeoJoinMissing.Silent;
        });
        view.ConfigureChart = chart =>
        {
            chart.SetGeoFrame(GeoFrames.Wgs84());
            if (!shade) return;
            // One ramp for the values: the colour scale is the page's call, which is what makes "area" (a
            // category colour per region) and "choropleth" (a graded ramp) one mark in this library.
            chart.Scale(Channel.Color, new SequentialColorScale(0.0, ValueCeiling));
        };
    }

    /// <summary>
    /// Add a point or flow layer to a section that already has one, with its own table and its own encodes:
    /// marks paint in the order they were added, so this layer lands on top of the base map.
    /// </summary>
    private static void AddLayer(ChartView view, Mark layer, string? xField, string? yField)
    {
        if (xField is not null) layer.Encode(Channel.X, xField);
        if (yField is not null) layer.Encode(Channel.Y, yField);
        layer.Encode(Channel.Size, "value").Encode(Channel.Color, "value");

        var previous = view.ConfigureChart;
        view.ConfigureChart = chart =>
        {
            previous?.Invoke(chart);
            chart.Mark(layer);
        };
    }

    /// <summary>The value table, parsed from the compact string above.</summary>
    private static List<(string Category, double Value)> ValueTable()
    {
        var values = new List<(string, double)>();
        foreach (string line in Population.Split('\n'))
        {
            int split = line.IndexOf('=');
            if (split <= 0) continue;
            if (double.TryParse(line[(split + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture,
                                out double value))
            {
                values.Add((line[..split], value));
            }
        }
        return values;
    }

    private readonly List<(ChartView View, Action Wire)> _deferred = [];

    /// <summary>
    /// The sections whose rasteriser had no picture when they were wired. Each is drawn again once its picture
    /// exists - the first render of a field section happens in the frame that wires it, a tick before the
    /// rasteriser has read its own picture back.
    /// </summary>
    private readonly List<(ChartView View, GodotFieldRasterizer Rasteriser)> _awaitingPicture = [];

    /// <summary>
    /// The page's base map as a <b>layer</b> rather than as the node's own mark: the field sections paint their
    /// field first and put this over it, which is how a weather map keeps its borders readable under a
    /// translucent colour. A mark the node configures itself (<see cref="Configure"/>) is the chart's first
    /// mark and would end up <i>under</i> the field, so the sections that need it on top add the mark this
    /// returns - declared once, added wherever it belongs.
    /// </summary>
    private GeoAreaMark BaseMapLayer() => new()
    {
        Features = _states,
        RowField = JoinField,
        FeatureKey = "name",
        KeyComparer = GeoDataJoiner.LooseKeys,
        Missing = GeoJoinMissing.Silent,
        Shade = false,
    };

    /// <summary>
    /// Run <paramref name="wire"/> the first time the section is on screen. Sections below the fold carry the
    /// expensive layers, and the whole page is one frame: wiring them up front made every other section wait for
    /// them, which is what "the page takes a second to appear" was.
    /// </summary>
    private void WhenVisible(ChartView view, Action wire) => _deferred.Add((view, wire));

    /// <summary>The newline the temperature table is split on (no escape to lose in the source).</summary>
    private const char Newline = (char)10;

    private RasterField? _januaryField;

    /// <summary>
    /// The page's one temperature field: the stations interpolated onto a 0.25 degree raster, built once and read
    /// by every field mark of the page.
    /// <para>
    /// The interpolation is the expensive part (each sample reads two dozen stations), so it runs over a grid
    /// <b>once</b> and everything downstream - the colour map's million pixels, the isolines' grid - reads the
    /// raster with a bilinear lookup instead. Handing the marks the scattered field directly made the page take
    /// seconds to appear: an image of a million samples times two dozen stations is a lot of square roots, even
    /// for a computer.
    /// </para>
    /// </summary>
    private RasterField JanuaryField => _januaryField ??= BuildJanuaryField();

    /// <summary>
    /// The page's field, and the rasteriser ready to draw it: the node gets the field and the ramp once, and the
    /// field marks are handed the node. The field comes back either way - without a rasteriser the marks draw it
    /// themselves, which is the fallback and not an error.
    /// </summary>
    private RasterField PrepareFieldRasterizer()
    {
        var field = JanuaryField;
        if (FieldRasterizer is { } rasteriser)
        {
            rasteriser.Ramp = FieldRamp ?? DefaultFieldRamp();
            rasteriser.SetField(field);
        }
        return field;
    }

    /// <summary>
    /// The ramp the rasteriser paints with: the library's own sequential gradient, stop for stop. The field
    /// sections draw their legend from a <see cref="SequentialColorScale"/>, and a picture whose colours came from
    /// somewhere else would disagree with its own key.
    /// </summary>
    private static Gradient DefaultFieldRamp()
    {
        var stops = SequentialColorScale.DefaultGradient;
        var offsets = new float[stops.Length];
        for (int i = 0; i < stops.Length; i++) offsets[i] = (float)i / (stops.Length - 1);

        // Both arrays, not SetOffset/SetColor: those edit the points a gradient already has, and a new one has two.
        return new Gradient { Offsets = offsets, Colors = stops };
    }

    /// <summary>The temperature field as a raster: the station table, interpolated once onto a grid.</summary>
    private RasterField BuildJanuaryField()
    {
        var scatter = JanuaryTemperature();

        var values = new double[GridColumns * GridRows];
        for (int row = 0; row < GridRows; row++)
        {
            double latitude = 24.0 + (row * 0.25);
            for (int column = 0; column < GridColumns; column++)
            {
                double longitude = -125.0 + (column * 0.25);
                values[(row * GridColumns) + column] = scatter.TrySample(longitude, latitude, out double value)
                    ? value
                    : double.NaN;
            }
        }

        // The range the page's own legend is drawn over, read while the grid is built: a raster field does not
        // hand its values out, and a legend needs the domain.
        foreach (double value in values)
        {
            if (!double.IsFinite(value)) continue;
            _fieldMin = Math.Min(_fieldMin, value);
            _fieldMax = Math.Max(_fieldMax, value);
        }

        return new RasterField(GridColumns, GridRows, values, new Rect2(-125f, 24f, 59f, 26f), noData: double.NaN);
    }

    private double _fieldMin = double.PositiveInfinity;
    private double _fieldMax = double.NegativeInfinity;

    /// <summary>Lowest temperature the page's field holds, for the legend the field sections draw.</summary>
    private double FieldMin => _fieldMin < double.PositiveInfinity ? _fieldMin : 0.0;

    /// <summary>Highest temperature the page's field holds, for the legend the field sections draw.</summary>
    private double FieldMax => _fieldMax > double.NegativeInfinity ? _fieldMax : 1.0;

    /// <summary>Samples per row of the page's field: 0.25 degrees from 125 W to 66 W.</summary>
    private const int GridColumns = 237;

    /// <summary>Rows of the page's field: 0.25 degrees from 24 N to 50 N.</summary>
    private const int GridRows = 105;

    /// <summary>The temperature table this page reads.</summary>
    private const string TemperaturePath = "res://Example/GodotChart/Assets/us-january-temperature.csv";

    /// <summary>
    /// The January temperature field, built from the real data set: twenty-four stations with a value each, read
    /// at runtime and interpolated with inverse distance weighting. The radius is what keeps the field smooth
    /// between the stations - without it every station shows as a bullseye.
    /// </summary>
    private static ScatterField JanuaryTemperature()
    {
        var samples = new List<(double X, double Y, double Value)>();
        foreach (string line in FileAccess.GetFileAsString(TemperaturePath).Split(Newline))
        {
            string row = line.Trim();
            if (row.Length == 0 || row.StartsWith('#')) continue;

            string[] parts = row.Split(',');
            if (parts.Length < 4) continue;
            if (double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude)
                && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude)
                && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                samples.Add((longitude, latitude, value));
            }
        }

        // The field covers the mainland's own rectangle (not a circle around each station), and the
        // interpolation reaches everywhere inside it, so the map is filled without an edge that follows the
        // stations' reach.
        return new ScatterField(samples,
                                domain: new Rect2(-125f, 24f, 59f, 26f),
                                interpolator: ScalarInterpolators.InverseDistance(power: 2.0));
    }

    /// <summary>The isotherms drawn over the field, in degrees Celsius: a January weather map's usual set.</summary>
    private static List<double> Isotherms() => [-10.0, -5.0, 0.0, 5.0, 10.0, 15.0];

    /// <summary>
    /// Add a layer that brings its own table and encodes nothing itself - a density, a network: the mark reads
    /// what it needs from its own rows, and a colour column would only colour every cell alike.
    /// </summary>
    private static void AddLayerWithoutEncodes(ChartView view, Mark layer, string? xField, string? yField)
    {
        if (xField is not null) layer.Encode(Channel.X, xField);
        if (yField is not null) layer.Encode(Channel.Y, yField);

        var previous = view.ConfigureChart;
        view.ConfigureChart = chart =>
        {
            previous?.Invoke(chart);
            chart.Mark(layer);
        };
    }

    /// <summary>The bubble layer of a section: twelve cities, sized by their own value.</summary>
    private static GeoBubbleMark LayerBubbles()
        => new() { Data = CityRows(), MinRadius = 5f, MaxRadius = 16f };

    /// <summary>The flow layer of a section: seven routes, curved and weighed.</summary>
    private static GeoFlowMark LayerFlows()
        => new() { Data = RouteRows(), MinWidth = 1.5f, MaxWidth = 6f, Curvature = 0.18f };

    /// <summary>The hexbin layer of a section: the twelve cities counted into hexagonal cells.</summary>
    private static GeoHexbinMark LayerHexbins()
        => new() { Data = CityRows(), StrokeWidth = 0f, Aggregate = GeoHexbinAggregate.Count };

    /// <summary>
    /// The heat map layer of a section: the twelve cities summed through a kernel. Three degrees is what makes the
    /// surface readable on this map - the default radius (a sixth of the rows' own spread) blurs the cities into
    /// one warm patch - and the threshold cuts the pale skirt off, so the picture ends where the density does.
    /// </summary>
    private static GeoHeatmapMark LayerHeatSpots()
        => new() { Data = CityRows(), FieldRadius = 3.0, Threshold = 0.15 };

    /// <summary>
    /// The dot layer of a section: one dot per half a million people, inside the state the population belongs to.
    /// The states come in as geometry on the mark and are joined to the page's value table by category, the same
    /// join the shaded sections use.
    /// </summary>
    private GeoDotDensityMark LayerDots() => new()
    {
        Features = _states,
        RowField = JoinField,
        FeatureKey = "name",
        KeyComparer = GeoDataJoiner.LooseKeys,
        Unit = 0.5,
        DotRadius = 1.7f,
    };

    /// <summary>
    /// The path layer of a section: the seven routes as plain lines. A path mark draws the lines of the geometry
    /// it is handed and joins each one to a row by name, so the routes are turned into geometry here - the city
    /// names in the table are what a line is matched on.
    /// </summary>
    private static GeoPathMark LayerPaths()
    {
        var builder = new GeoGeometryBuilder();
        var features = new List<GeoFeature>();
        foreach (var row in RouteRows())
        {
            var start = (row.Get<double>("start_lon"), row.Get<double>("start_lat"));
            var end = (row.Get<double>("end_lon"), row.Get<double>("end_lat"));
            features.Add(builder.Line(start, end).Feature(row.Get<string>("route"), row.Get<string>("route")));
        }
        return new GeoPathMark
        {
            Data = RouteRows(),
            Features = features,
            RowField = "route",
            KeyComparer = GeoDataJoiner.LooseKeys,
            Missing = GeoJoinMissing.Silent,
            MinWidth = 1.5f,
            MaxWidth = 6f,
        };
    }

    /// <summary>
    /// The network layer of a section: the same cities and routes as a graph. A graph mark is a geometry layer -
    /// it draws the nodes and the edges and answers no pointer - which is what a map of connections is.
    /// </summary>
    private static GeoGraphMark LayerNetwork()
    {
        var builder = new GeoGraphBuilder();
        foreach (var row in CityRows())
            builder.Node(row.Get<string>("city"), row.Get<double>("lon"), row.Get<double>("lat"),
                         row.Get<string>("city"));
        foreach (var row in RouteRows())
            builder.Edge(row.Get<string>("from"), row.Get<string>("to"), row.Get<double>("value"));

        return new GeoGraphMark { Graph = builder.Build(), NodeRadius = 4f, EdgeWidth = 1.6f };
    }

    /// <summary>Twelve cities with a magnitude, as the bubble and flow sections' table.</summary>
    private static List<DataRow> CityRows() =>
    [
        City("New York", -74.01, 40.71, 84.0),
        City("Los Angeles", -118.24, 34.05, 39.0),
        City("Chicago", -87.63, 41.88, 27.0),
        City("Houston", -95.37, 29.76, 23.0),
        City("Phoenix", -112.07, 33.45, 17.0),
        City("Philadelphia", -75.16, 39.95, 16.0),
        City("Dallas", -96.80, 32.78, 13.0),
        City("Seattle", -122.33, 47.61, 8.0),
        City("Denver", -104.99, 39.74, 7.0),
        City("Miami", -80.19, 25.76, 6.0),
        City("Atlanta", -84.39, 33.75, 6.0),
        City("Boston", -71.06, 42.36, 5.0),
    ];

    /// <summary>Routes between those cities, as the flow section's table.</summary>
    private static List<DataRow> RouteRows() =>
    [
        Route("New York", "Chicago", 42.0),
        Route("Chicago", "Los Angeles", 33.0),
        Route("Houston", "New York", 28.0),
        Route("Seattle", "Denver", 19.0),
        Route("Miami", "Atlanta", 16.0),
        Route("Phoenix", "Dallas", 14.0),
        Route("Boston", "Philadelphia", 12.0),
    ];

    private static DataRow City(string city, double lon, double lat, double value)
        => new DataRow(4).Set("city", city).Set("lon", lon).Set("lat", lat).Set("value", value);

    private static DataRow Route(string from, string to, double value)
    {
        var start = Find(from);
        var end = Find(to);
        // The two city names travel with the row: a path layer joins its geometry to a route by name, and a graph
        // layer needs the two node ids an edge connects.
        return new DataRow(7)
            .Set("route", $"{from} - {to}")
            .Set("from", from).Set("to", to)
            .Set("start_lon", start.Lon).Set("start_lat", start.Lat)
            .Set("end_lon", end.Lon).Set("end_lat", end.Lat)
            .Set("value", value);

        static (double Lon, double Lat) Find(string city)
        {
            foreach (var row in CityRows())
                if (row.Get<string>("city") == city)
                    return (row.Get<double>("lon"), row.Get<double>("lat"));
            return (0.0, 0.0);
        }
    }

    /// <summary>The issues the reader recorded, for the page's own diagnostics (empty for this file).</summary>
    public IReadOnlyList<string> Issues => _issues;
}
