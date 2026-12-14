namespace GodotNodeExtension.Component.GodotChart.Geo;

using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>
/// Parses SVG path data (the <c>d</c> attribute of a <c>&lt;path&gt;</c>) into flat subpaths: curves and elliptical
/// arcs become line segments, because a geometry here is made of rings, lines and points - and a map, a game's
/// regions or a logo drawn in a vector tool is usually a path.
/// <para>
/// The commands are the ones a drawing tool emits: <c>M/m</c>, <c>L/l</c>, <c>H/h</c>, <c>V/v</c>, <c>C/c</c>,
/// <c>S/s</c>, <c>Q/q</c>, <c>T/t</c>, <c>A/a</c> and <c>Z/z</c>, absolute (upper case) or relative (lower case).
/// A command's arguments may repeat - extra pairs after a moveto are linetos - and numbers may be written
/// compactly (<c>M10-5</c>, <c>.5</c>, <c>1e-3</c>). A path that cannot be read keeps what was read before the
/// problem and records it, which is the reader-side convention of this library.
/// </para>
/// </summary>
internal static class SvgPath
{
    /// <summary>One subpath of a decoded path: its points, and whether the data closed it.</summary>
    /// <param name="Points">The points, in order; the subpath's start is not repeated at its end.</param>
    /// <param name="Closed">True when the subpath ended with <c>Z</c>.</param>
    internal readonly record struct Subpath(List<GeoPoint> Points, bool Closed);

    /// <summary>Decode SVG path data into subpaths.</summary>
    /// <param name="data">The <c>d</c> attribute.</param>
    /// <param name="segments">Segments one curve or arc is flattened into.</param>
    /// <param name="issues">Collection that receives one line per problem found, or null to discard them.</param>
    /// <param name="yDown">
    /// True when the path's y axis grows downwards (a drawing tool's canvas), which is mirrored into the frame's
    /// y-up coordinates.
    /// </param>
    /// <returns>The subpaths that could be read, in data order.</returns>
    internal static List<Subpath> Parse(string data, int segments, ICollection<string>? issues, bool yDown)
    {
        var subpaths = new List<Subpath>();
        if (string.IsNullOrEmpty(data)) return subpaths;

        var reader = new Reader(data, Math.Clamp(segments, 2, 512), subpaths, yDown);
        reader.Run(issues);
        return subpaths;
    }

    /// <summary>The scanner and state machine of one path: where it is, and the subpath it is filling.</summary>
    private sealed class Reader(string data, int segments, List<Subpath> subpaths, bool yDown)
    {
        private readonly string _data = data;
        private readonly int _segments = segments;
        private readonly List<Subpath> _subpaths = subpaths;
        private readonly bool _yDown = yDown;

        private readonly List<GeoPoint> _points = [];
        private int _at;
        private double _x;
        private double _y;
        private double _startX;
        private double _startY;
        private double? _controlX;
        private double? _controlY;
        private char _lastCommand;
        private bool _closed;

        /// <summary>Read the whole path, stopping at the first problem (what was read stays).</summary>
        internal void Run(ICollection<string>? issues)
        {
            char? command = null;
            while (true)
            {
                Skip();
                if (AtEnd) break;

                if (IsCommand(Current))
                {
                    command = Current;
                    _at++;
                }
                else if (command is null)
                {
                    issues?.Add($"SVG path: a path must start with a command, found '{Current}' at offset {_at}");
                    Flush();
                    return;
                }

                if (command is 'Z' or 'z')
                {
                    _closed = true;
                    Flush();
                    _x = _startX;
                    _y = _startY;
                    _lastCommand = command.Value;
                    command = null;
                    continue;
                }

                // A command's arguments may repeat; after a moveto the repeats are linetos.
                while (true)
                {
                    char previous = _lastCommand;
                    _lastCommand = command.Value;
                    if (!Execute(command.Value, previous, issues))
                    {
                        Flush();
                        return;
                    }

                    Skip();
                    if (AtEnd || IsCommand(Current)) break;
                    if (!StartsNumber())
                    {
                        issues?.Add($"SVG path: unexpected '{Current}' at offset {_at}");
                        Flush();
                        return;
                    }
                    if (command is 'M') command = 'L';
                    else if (command is 'm') command = 'l';
                }
            }
            Flush();
        }

        /// <summary>One argument group of one command; false when the arguments are wrong (the path ends there).</summary>
        private bool Execute(char command, char previous, ICollection<string>? issues)
        {
            switch (command)
            {
                case 'M': return Move(absolute: true, issues);
                case 'm': return Move(absolute: false, issues);
                case 'L': return Line(absolute: true, issues);
                case 'l': return Line(absolute: false, issues);
                case 'H': return Horizontal(absolute: true, issues);
                case 'h': return Horizontal(absolute: false, issues);
                case 'V': return Vertical(absolute: true, issues);
                case 'v': return Vertical(absolute: false, issues);
                case 'C': return Cubic(absolute: true, issues);
                case 'c': return Cubic(absolute: false, issues);
                case 'S': return SmoothCubic(absolute: true, previous, issues);
                case 's': return SmoothCubic(absolute: false, previous, issues);
                case 'Q': return Quadratic(absolute: true, issues);
                case 'q': return Quadratic(absolute: false, issues);
                case 'T': return SmoothQuadratic(absolute: true, previous, issues);
                case 't': return SmoothQuadratic(absolute: false, previous, issues);
                case 'A': return Arc(absolute: true, issues);
                case 'a': return Arc(absolute: false, issues);
                default:
                    issues?.Add($"SVG path: unknown command '{command}'");
                    return false;
            }
        }

        // ── The commands ───────────────────────────────────────────

        private bool Move(bool absolute, ICollection<string>? issues)
        {
            if (!TryPair(out double x, out double y, issues)) return false;
            Flush();
            if (!absolute)
            {
                x += _x;
                y += _y;
            }
            _x = x;
            _y = y;
            _startX = x;
            _startY = y;
            _controlX = _controlY = null;
            Add(x, y);
            return true;
        }

        private bool Line(bool absolute, ICollection<string>? issues)
        {
            if (!TryPair(out double x, out double y, issues)) return false;
            if (!absolute)
            {
                x += _x;
                y += _y;
            }
            MoveTo(x, y);
            return true;
        }

        private bool Horizontal(bool absolute, ICollection<string>? issues)
        {
            if (!TryNumber(out double x, issues)) return false;
            MoveTo(absolute ? x : _x + x, _y);
            return true;
        }

        private bool Vertical(bool absolute, ICollection<string>? issues)
        {
            if (!TryNumber(out double y, issues)) return false;
            MoveTo(_x, absolute ? y : _y + y);
            return true;
        }

        private bool Cubic(bool absolute, ICollection<string>? issues)
        {
            if (!TryPair(out double x1, out double y1, issues)
                || !TryPair(out double x2, out double y2, issues)
                || !TryPair(out double x3, out double y3, issues)) return false;

            double originX = _x, originY = _y;
            double c1X = absolute ? x1 : originX + x1;
            double c1Y = absolute ? y1 : originY + y1;
            double c2X = absolute ? x2 : originX + x2;
            double c2Y = absolute ? y2 : originY + y2;
            double endX = absolute ? x3 : originX + x3;
            double endY = absolute ? y3 : originY + y3;

            // A cubic Bézier at even steps of t: enough samples that a map's coastline stays a curve at the
            // scale it is drawn, and few enough that a path with hundreds of curves is still cheap.
            for (int i = 1; i <= _segments; i++)
            {
                double t = i / (double)_segments;
                double u = 1 - t;
                double a = u * u * u;
                double b = 3 * u * u * t;
                double c = 3 * u * t * t;
                double d = t * t * t;
                Add((a * originX) + (b * c1X) + (c * c2X) + (d * endX),
                    (a * originY) + (b * c1Y) + (c * c2Y) + (d * endY));
            }

            _x = endX;
            _y = endY;
            _controlX = c2X;
            _controlY = c2Y;
            return true;
        }

        private bool SmoothCubic(bool absolute, char previous, ICollection<string>? issues)
        {
            if (!TryPair(out double x2, out double y2, issues)
                || !TryPair(out double x3, out double y3, issues)) return false;

            // The first control point is the reflection of the previous curve's last one, and the current point
            // when the previous command was not a cubic.
            bool continuing = previous is 'C' or 'c' or 'S' or 's';
            double c1X = continuing && _controlX is { } controlX ? (2 * _x) - controlX : _x;
            double c1Y = continuing && _controlY is { } controlY ? (2 * _y) - controlY : _y;
            double originX = _x, originY = _y;
            double c2X = absolute ? x2 : originX + x2;
            double c2Y = absolute ? y2 : originY + y2;
            double endX = absolute ? x3 : originX + x3;
            double endY = absolute ? y3 : originY + y3;

            for (int i = 1; i <= _segments; i++)
            {
                double t = i / (double)_segments;
                double u = 1 - t;
                double a = u * u * u;
                double b = 3 * u * u * t;
                double c = 3 * u * t * t;
                double d = t * t * t;
                Add((a * originX) + (b * c1X) + (c * c2X) + (d * endX),
                    (a * originY) + (b * c1Y) + (c * c2Y) + (d * endY));
            }

            _x = endX;
            _y = endY;
            _controlX = c2X;
            _controlY = c2Y;
            return true;
        }

        private bool Quadratic(bool absolute, ICollection<string>? issues)
        {
            if (!TryPair(out double x1, out double y1, issues)
                || !TryPair(out double x2, out double y2, issues)) return false;

            double originX = _x, originY = _y;
            double controlX = absolute ? x1 : originX + x1;
            double controlY = absolute ? y1 : originY + y1;
            double endX = absolute ? x2 : originX + x2;
            double endY = absolute ? y2 : originY + y2;

            for (int i = 1; i <= _segments; i++)
            {
                double t = i / (double)_segments;
                double u = 1 - t;
                Add((u * u * originX) + (2 * u * t * controlX) + (t * t * endX),
                    (u * u * originY) + (2 * u * t * controlY) + (t * t * endY));
            }

            _x = endX;
            _y = endY;
            _controlX = controlX;
            _controlY = controlY;
            return true;
        }

        private bool SmoothQuadratic(bool absolute, char previous, ICollection<string>? issues)
        {
            if (!TryPair(out double x, out double y, issues)) return false;

            bool continuing = previous is 'Q' or 'q' or 'T' or 't';
            double controlX = continuing && _controlX is { } lastX ? (2 * _x) - lastX : _x;
            double controlY = continuing && _controlY is { } lastY ? (2 * _y) - lastY : _y;
            double originX = _x, originY = _y;
            double endX = absolute ? x : originX + x;
            double endY = absolute ? y : originY + y;

            for (int i = 1; i <= _segments; i++)
            {
                double t = i / (double)_segments;
                double u = 1 - t;
                Add((u * u * originX) + (2 * u * t * controlX) + (t * t * endX),
                    (u * u * originY) + (2 * u * t * controlY) + (t * t * endY));
            }

            _x = endX;
            _y = endY;
            _controlX = controlX;
            _controlY = controlY;
            return true;
        }

        private bool Arc(bool absolute, ICollection<string>? issues)
        {
            if (!TryNumber(out double radiusX, issues) || !TryNumber(out double radiusY, issues)
                || !TryNumber(out double rotation, issues) || !TryFlag(out bool large, issues)
                || !TryFlag(out bool sweep, issues) || !TryPair(out double x, out double y, issues)) return false;

            double endX = absolute ? x : _x + x;
            double endY = absolute ? y : _y + y;
            FlattenArc(Math.Abs(radiusX), Math.Abs(radiusY), rotation, large, sweep, endX, endY);
            _x = endX;
            _y = endY;
            _controlX = _controlY = null;
            return true;
        }

        /// <summary>
        /// One elliptical arc from its endpoints (the SVG spec's centre parameterisation, appendix F.6.5), sampled
        /// into line segments: a zero radius is the straight line the spec says it is.
        /// </summary>
        private void FlattenArc(double radiusX, double radiusY, double rotationDegrees, bool large, bool sweep,
                                double endX, double endY)
        {
            double originX = _x, originY = _y;
            if (!(radiusX > 0) || !(radiusY > 0))
            {
                Add(endX, endY);
                return;
            }

            double phi = rotationDegrees * Math.PI / 180.0;
            double cos = Math.Cos(phi);
            double sin = Math.Sin(phi);

            // The endpoints in the ellipse's own (unrotated, origin-centred) space.
            double halfX = (originX - endX) / 2.0;
            double halfY = (originY - endY) / 2.0;
            double x1 = (cos * halfX) + (sin * halfY);
            double y1 = (-sin * halfX) + (cos * halfY);

            // The radii are too small to reach: grow both until they just do.
            double lambda = (x1 * x1 / (radiusX * radiusX)) + (y1 * y1 / (radiusY * radiusY));
            if (lambda > 1)
            {
                double scale = Math.Sqrt(lambda);
                radiusX *= scale;
                radiusY *= scale;
            }

            double numerator = (radiusX * radiusX * radiusY * radiusY)
                               - (radiusX * radiusX * y1 * y1) - (radiusY * radiusY * x1 * x1);
            double denominator = (radiusX * radiusX * y1 * y1) + (radiusY * radiusY * x1 * x1);
            double coefficient = denominator > 0 ? Math.Sqrt(Math.Max(0.0, numerator / denominator)) : 0.0;
            if (large == sweep) coefficient = -coefficient;

            double centreX1 = coefficient * (radiusX * y1 / radiusY);
            double centreY1 = coefficient * (-radiusY * x1 / radiusX);
            double centreX = (cos * centreX1) - (sin * centreY1) + ((originX + endX) / 2.0);
            double centreY = (sin * centreX1) + (cos * centreY1) + ((originY + endY) / 2.0);

            double startAngle = SignedAngle(1, 0, (x1 - centreX1) / radiusX, (y1 - centreY1) / radiusY);
            double sweepAngle = SignedAngle((x1 - centreX1) / radiusX, (y1 - centreY1) / radiusY,
                                            (-x1 - centreX1) / radiusX, (-y1 - centreY1) / radiusY);
            if (!sweep && sweepAngle > 0) sweepAngle -= 2 * Math.PI;
            else if (sweep && sweepAngle < 0) sweepAngle += 2 * Math.PI;

            for (int i = 1; i <= _segments; i++)
            {
                double angle = startAngle + (sweepAngle * i / _segments);
                Add(centreX + (radiusX * Math.Cos(angle) * cos) - (radiusY * Math.Sin(angle) * sin),
                    centreY + (radiusX * Math.Cos(angle) * sin) + (radiusY * Math.Sin(angle) * cos));
            }
        }

        /// <summary>The signed angle from one vector to another, in [-π, π].</summary>
        private static double SignedAngle(double ux, double uy, double vx, double vy)
            => Math.Atan2((ux * vy) - (uy * vx), (ux * vx) + (uy * vy));

        // ── The subpath being built ────────────────────────────────

        /// <summary>Extend the current subpath to a point.</summary>
        private void MoveTo(double x, double y)
        {
            _x = x;
            _y = y;
            _controlX = _controlY = null;
            Add(x, y);
        }

        /// <summary>Record one point, mirrored out of the drawing tool's y-down space when asked.</summary>
        private void Add(double x, double y)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y)) return;
            _points.Add(_yDown ? new GeoPoint(x, -y) : new GeoPoint(x, y));
        }

        /// <summary>Hand the current subpath over, if it has anything to hand over.</summary>
        private void Flush()
        {
            // A copy: the working list is cleared for the next subpath, and handing it over as it is would empty
            // every subpath that was already added.
            if (_points.Count > 0) _subpaths.Add(new Subpath([.. _points], _closed));
            _points.Clear();
            _closed = false;
        }

        // ── The scanner ────────────────────────────────────────────

        private bool AtEnd => _at >= _data.Length;

        private char Current => _data[_at];

        private static bool IsCommand(char c)
            => c is 'M' or 'm' or 'L' or 'l' or 'H' or 'h' or 'V' or 'v' or 'C' or 'c' or 'S' or 's'
                or 'Q' or 'q' or 'T' or 't' or 'A' or 'a' or 'Z' or 'z';

        private bool StartsNumber()
        {
            char c = Current;
            return char.IsAsciiDigit(c) || c is '+' or '-' or '.';
        }

        /// <summary>Skip the separators SVG allows between tokens: whitespace and commas.</summary>
        private void Skip()
        {
            while (!AtEnd && (Current == ',' || char.IsWhiteSpace(Current))) _at++;
        }

        /// <summary>Read two numbers (an <c>[x, y]</c> pair), or say what is missing.</summary>
        private bool TryPair(out double x, out double y, ICollection<string>? issues)
        {
            if (!TryNumber(out x, issues) || !TryNumber(out y, issues))
            {
                y = 0;
                return false;
            }
            return true;
        }

        /// <summary>Read one number, compact forms included; a value that is not finite is a problem.</summary>
        private bool TryNumber(out double value, ICollection<string>? issues)
        {
            Skip();
            int start = _at;
            if (!AtEnd && Current is '+' or '-') _at++;

            bool digits = false;
            while (!AtEnd && char.IsAsciiDigit(Current))
            {
                _at++;
                digits = true;
            }
            if (!AtEnd && Current == '.')
            {
                _at++;
                while (!AtEnd && char.IsAsciiDigit(Current))
                {
                    _at++;
                    digits = true;
                }
            }
            if (!digits)
            {
                _at = start;
                value = 0;
                issues?.Add($"SVG path: a number is expected at offset {_at}");
                return false;
            }

            if (!AtEnd && Current is 'e' or 'E')
            {
                int exponent = _at;
                _at++;
                if (!AtEnd && Current is '+' or '-') _at++;
                bool exponentDigits = false;
                while (!AtEnd && char.IsAsciiDigit(Current))
                {
                    _at++;
                    exponentDigits = true;
                }
                if (!exponentDigits) _at = exponent;   // the 'e' belonged to the next token
            }

            value = double.Parse(_data.AsSpan(start, _at - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            if (double.IsFinite(value)) return true;

            issues?.Add($"SVG path: a number at offset {start} is not finite");
            return false;
        }

        /// <summary>Read one of the arc's two flags, which SVG writes as a single 0 or 1.</summary>
        private bool TryFlag(out bool flag, ICollection<string>? issues)
        {
            Skip();
            if (!AtEnd && Current is '0' or '1')
            {
                flag = Current == '1';
                _at++;
                return true;
            }
            flag = false;
            issues?.Add($"SVG path: an arc flag (0 or 1) is expected at offset {_at}");
            return false;
        }
    }
}
