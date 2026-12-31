using Druk.Pdf;

namespace Druk.Charts;

/// <summary>Works out one chart: how much room its words take, the axis in what is left, and then every bar and line.</summary>
internal sealed class Plot
{
    private const double Gap = 1; // between bars that stand side by side or on one another
    private const double Least = 0.7; // letters are never made smaller than this much of their size to fit
    private const int MostValues = 20_000;

    private readonly Chart _chart;
    private readonly CanvasSpace _space;
    private readonly Look _look;
    private readonly TextStyle _small, _value;
    private readonly List<Bars> _bars = [];
    private readonly List<Trend> _trends = [];
    private readonly Dictionary<Series, Colour> _colours = new(ReferenceEqualityComparer.Instance);
    private readonly List<Shape> _shapes = [];
    private readonly double _smallCaps, _valueCaps, _depth, _line; // heights of digits, how far letters go below the line, and a line of names
    private readonly int _places; // decimal places of the values
    private readonly bool _whole;
    private double _low, _high;

    public Plot(Chart chart, CanvasSpace space)
    {
        (_chart, _space, _look, _small, _value) = (chart, space, chart.Look, chart.Look.Small, chart.Look.Value);
        Check();
        (_smallCaps, _valueCaps, _depth) = (space.CapHeight(_small), space.CapHeight(_value), Math.Max(space.Depth(_small), space.Depth(_value)) + 0.1);
        _line = Math.Max(_smallCaps, _valueCaps) * 1.75;
        var values = chart.Series.SelectMany(one => one.Values).Where(double.IsFinite).ToArray();
        _whole = Array.TrueForAll(values, value => value == Math.Floor(value));
        _places = Scale.Places(values);
        Reach(values);
    }

    public Drawing Draw()
    {
        var height = _chart.Sideways ? Lying() : Standing();
        return new(_space.Width, height, _shapes) { Description = Words() };
    }

    /// <summary>A refusal in which numbers look the same everywhere.</summary>
    private Exception Refuse(FormattableString message) => _space.Refuse(FormattableString.Invariant(message));

    private void Check()
    {
        if (_chart.Series.Count == 0 || _chart.Names.Count == 0) throw _space.Refuse("A chart has nothing to show. Give it names and at least one series of numbers.");
        if ((long)_chart.Series.Count * _chart.Names.Count > MostValues) throw Refuse($"A chart shows {MostValues} numbers at the most.");
        for (var i = 0; i < _chart.Series.Count; i++)
        {
            var one = _chart.Series[i] ?? throw _space.Refuse("A chart has a series that is null.");
            var values = one.Values;
            if (values.Count != _chart.Names.Count) throw Refuse($"The series '{one.Name}' has {values.Count} numbers, and the chart has {_chart.Names.Count} names.");
            foreach (var value in values) if (!double.IsNaN(value)) Check(value, $"A number of '{one.Name}'");
            if (one.Colour is null && i >= _look.Colours.Count) throw Refuse($"The look of a chart has {_look.Colours.Count} colours, and '{one.Name}' would need another. Nobody could tell so many apart: join the smallest into one, or make several charts.");
            if (!_colours.TryAdd(one, one.Colour ?? _look.Colours[i])) throw Refuse($"The series '{one.Name}' is in the chart twice.");
            if (one is Bars bars) _bars.Add(bars);
            else if (one is Trend trend) _trends.Add(trend);
            if (one is Bars { Highlight: { } best } && (best < 0 || best >= values.Count)) throw Refuse($"The series '{one.Name}' has {values.Count} bars, counted from 0, and is to have number {best} highlighted.");
        }
        foreach (var limit in _chart.Limits) Check((limit ?? throw _space.Refuse("A chart has a limit that is null.")).Value, $"The limit '{limit.Name}'");
        var axis = _chart.Axis;
        foreach (var number in new[] { axis.From, axis.To }) Check(number ?? 0, "An end of the axis");
        if (axis.From >= axis.To || axis.To - axis.From <= 1e-9) throw Refuse($"The axis goes from {axis.From} to {axis.To}. It has to end above where it starts.");
        if (axis.Step is { } step && !(step >= 1e-6 && step <= Scale.Most)) throw Refuse($"The step of an axis is {step}.");
        if (_bars.Count > 0 && (axis.From > 0 || axis.To < 0)) throw Refuse($"The axis goes from {axis.From} to {axis.To}, and bars start at zero: their lengths would not say what their values are. Show the numbers as a {nameof(Trend)}, or leave zero in.");
        if (_chart.Sideways && _trends.Count > 0) throw Refuse($"A chart that lies {nameof(Chart.Sideways).ToLowerInvariant()} has only bars, and '{_trends[0].Name}' is a line.");
        if (!(_look.BarWidth > 0 && _look.BarWidth <= 1000 && _look.LineWidth > 0 && _look.LineWidth <= 100)) throw _space.Refuse("Bars and lines of a chart have to have some thickness.");
        if (_chart.Height is { } height && !(height >= 20 && height <= 100_000)) throw Refuse($"The height of a chart is {height}.");
    }

    private void Check(double value, string what)
    {
        if (!(Math.Abs(value) <= Scale.Most)) throw Refuse($"{what} is {value}; it has to be from -{Scale.Most} to {Scale.Most}.");
    }

    /// <summary>Finds the lowest and the highest place the axis has to have.</summary>
    private void Reach(double[] values)
    {
        (_low, _high) = values.Length == 0 ? (0, 1) : (values.Min(), values.Max());
        if (_chart.Stacked)
            for (var i = 0; i < _chart.Names.Count; i++)
            {
                var (below, above) = Sums(i);
                (_low, _high) = (Math.Min(_low, below), Math.Max(_high, above));
            }
        foreach (var limit in _chart.Limits) (_low, _high) = (Math.Min(_low, limit.Value), Math.Max(_high, limit.Value));
        // Bars start at zero, and so does a filled line. Any other does, unless all of it would be squeezed into the upper half.
        if (_bars.Count > 0) (_low, _high) = (Math.Min(_low, 0), Math.Max(_high, 0));
        var filled = _trends.Exists(trend => trend.Filled);
        if (_chart.Axis.From is null && _low > 0 && (filled || _low < _high / 2)) _low = 0;
        if (_chart.Axis.To is null && _high < 0 && (filled || _high > _low / 2)) _high = 0;
        if (_chart.Axis.From > _low || _chart.Axis.To < _high) throw Refuse($"The axis goes from {_chart.Axis.From ?? _low} to {_chart.Axis.To ?? _high}, and there are numbers from {_low} to {_high}. Whatever is outside would be missing.");
        Check(_low, "A sum of bars");
        Check(_high, "A sum of bars");
    }

    /// <summary>How far the bars of one name reach when they stand on one another.</summary>
    private (double Below, double Above) Sums(int name)
    {
        double below = 0, above = 0;
        foreach (var one in _bars) if (one.Values[name] is var value && value < 0) below += value; else if (value > 0) above += value;
        return (below, above);
    }

    private Scale MakeScale(double room, double apart)
    {
        var scale = Scale.Make(_low, _high, _chart.Axis with { Step = null }, Math.Clamp((int)(room / apart), 1, 8), _whole);
        if (_chart.Axis.Step is not { } step) return scale;
        if ((scale.To - scale.From) / step > 100) throw Refuse($"With a step of {step} the axis would have over 100 numbers.");
        scale = Scale.Make(_low, _high, _chart.Axis, 1, _whole);
        return scale.Ticks.Length > 0 ? scale : throw Refuse($"An axis from {scale.From} to {scale.To} has no multiple of {step} on it.");
    }

    private string Say(double value, int places, double most) => _chart.Axis.Format is { } format ? format(value) ?? "" : Scale.Write(value, places, _space.Language, most >= 10_000);

    private string Say(double value) => _chart.Format is { } format ? format(value) ?? "" : Say(value, Math.Max(_places, Math.Abs(value) < 1e9 && _chart.Stacked ? Scale.Places([Rounding.To(value, 6)]) : 0), Math.Max(-_low, _high));

    private double Wide(string text, TextStyle style) => _space.Measure(text, style);

    // ---- bars that stand, and lines ----

    private double Standing()
    {
        double width = _space.Width, height = _chart.Height ?? 150;
        var names = _chart.Names.Count;
        var labels = BarLabels();

        // Lines have their names beside their ends. Bars have none, so with bars the names stand above.
        var beside = _bars.Count == 0 && _trends.Count is > 1 and <= 6;
        var right = Ends(beside);
        var aside = right.Count == 0 ? 0 : right.Max(end => end.Width) + 9;
        if (beside && aside > width * 0.4) (beside, right) = (false, Ends(false));
        aside = right.Count == 0 ? 0 : right.Max(end => end.Width) + 9;
        if (aside > width * 0.5) throw Refuse($"The values beside the chart take {aside:0} of {width:0} points. Make it wider, or set {nameof(Labels)} to {nameof(Labels.None)}.");
        var above = _chart.Series.Count > 1 && !beside ? Legend(width) : 0;

        // The axis, from a first idea of how high it is: how many names of a kind fit decides about lines of text, and those about the height.
        var below = _smallCaps + _depth + 6;
        var hidden = _chart.Axis.Hidden;
        var scale = MakeScale(height - above - below, Math.Max(22, _smallCaps * 3.2));
        var numbers = Array.ConvertAll(scale.Ticks, tick => Say(tick, scale.Decimals, Math.Max(Math.Abs(scale.From), Math.Abs(scale.To))));
        var left = hidden ? 0 : numbers.Max(number => Wide(number, _small)) + 6;
        var plot = width - left - aside;
        if (!(plot >= 20)) throw Refuse($"No room is left for the bars or lines of a chart {width:0} points wide.");
        var band = plot / names;
        var (rows, every) = LayNames(band, plot);
        below += (rows.Max(row => row.Length) - 1) * _smallCaps * 1.6;

        // Lines on their own go from edge to edge. Over bars their points stand in the middle of the bars.
        var pad = Math.Min(band / 2, 6);
        double X(int name) => _bars.Count > 0 || names == 1 ? left + band * (name + 0.5) : left + pad + (plot - 2 * pad) * name / (names - 1);

        double top = above + (hidden ? 1 : _smallCaps / 2 + 1), bottom = height - below;
        var values = new List<(string Text, double Value, double X, double Y)>();
        var number = _value;
        if (labels.Count > 0)
        {
            var (longest, wide, most) = labels.Select(label => (Text: Say(label.Value), Wide: Wide(Say(label.Value), _value), Most: label.Room > 0 ? label.Room * band : Thickness(band, _bars.Count) + Gap - 1)).MaxBy(label => label.Wide / label.Most);
            if (wide * Least > most) throw Refuse($"'{longest}' does not fit on its bar. Make the chart wider, lay it {nameof(Chart.Sideways)}, or set {nameof(Labels)} to {nameof(Labels.Key)}.");
            number = Smaller(_value, wide, most);
            // The numbers need room above the highest bar and below the lowest, and the more they take, the lower are the bars.
            for (var pass = 0; pass < 20 && bottom - top >= 10; pass++)
            {
                PutValues();
                double over = above + _valueCaps + 1.5 - values.Min(value => value.Y), under = values.Max(value => value.Value < 0 ? value.Y : 0) - (height - below - 1);
                if (over <= 0.01 && under <= 0.01) break;
                (top, bottom) = (top + Math.Max(0, over), bottom - Math.Max(0, under));
            }
        }
        if (!(bottom - top >= 10)) throw Refuse($"A chart {height:0.#} points high has no room for more than its names. Make it higher.");
        double Y(double value) => bottom - scale.Share(value) * (bottom - top);

        var free = double.MaxValue; // up to where no number of the axis stands
        if (!hidden)
            for (var i = 0; i < scale.Ticks.Length; i++)
            {
                var y = Y(scale.Ticks[i]);
                _shapes.Add(new Shape.Line(left, y, left + plot, y) { Stroke = new Pen(0.6, _look.Grid) });
                if (y + _smallCaps / 2 > free) continue;
                free = y - _smallCaps;
                _shapes.Add(new Shape.Label(numbers[i], left - 6, y) { Style = _small, Anchor = Align.Right, Vertical = VerticalAlign.Middle });
            }

        var zero = Math.Clamp(0, scale.From, scale.To);
        MakeBars(band, (name, slot, thick, from, to, colour, rounded) =>
        {
            var x = X(name) + slot;
            _shapes.Add(Bar(from, to, rounded, (along, across) => new(x + across * thick, Y(along)), thick, Math.Abs(Y(to) - Y(from))));
            _shapes[^1] = (Shape.Path)_shapes[^1] with { Fill = colour };
        });
        _shapes.Add(new Shape.Line(left, Y(zero), left + plot, Y(zero)) { Stroke = new Pen(0.8, _look.Base) });
        foreach (var limit in _chart.Limits) _shapes.Add(new Shape.Line(left, Y(limit.Value), left + plot, Y(limit.Value)) { Stroke = Dashed(limit) });
        foreach (var trend in _trends) Line(trend, X, Y, zero, top, bottom);
        foreach (var (text, _, x, y) in values) Write(text, number, x, y, Y, false);

        // Letters of one size, and as many names as stand clear of one another. The first and the last are moved in from the edges.
        var thinned = every > 1 || _bars.Count == 0;
        var style = thinned ? _small : Smaller(_small, rows.Max(row => row.Max(line => Wide(line, _small))), band - 3);
        double At(int i) => Within(X(i), rows[i].Max(line => Wide(line, style)), left, width);
        while (thinned && Enumerable.Range(1, (names - 1) / every).Any(i => At(i * every) - At((i - 1) * every) < (Wide(rows[i * every][0], style) + Wide(rows[(i - 1) * every][0], style)) / 2 + 6)) every++;
        for (var i = 0; i < names; i += every)
            for (var row = 0; row < rows[i].Length; row++) _shapes.Add(new Shape.Label(rows[i][row], At(i), height - below + 6 + _smallCaps + row * _smallCaps * 1.6) { Style = style, Anchor = Align.Centre });

        Place(right, value => Y(value), above, height - below);
        foreach (var end in right)
        {
            var x = left + plot + 9;
            // A dot in the colour of the line says whose the words are, when they cannot stand right beside its end.
            if (end.Colour is { } colour && (end.Moved || _bars.Count > 0)) _shapes.Add(new Shape.Ellipse(x - 5.5, end.Y, 1.8) { Fill = colour });
            foreach (var (text, own, offset) in end.Words) _shapes.Add(new Shape.Label(text, x + offset, end.Y) { Style = own, Vertical = VerticalAlign.Middle });
        }
        return height;

        // Every value at the end of its bar. One that would lie on another goes further out.
        void PutValues()
        {
            values.Clear();
            foreach (var (at, value, _) in labels.OrderBy(label => Math.Abs(label.Value)))
            {
                var text = Say(value);
                var wide = Wide(text, number);
                double x = Within(X(at.Name) + at.Slot * (Thickness(band, _bars.Count) + Gap), wide, left, left + plot), y = value < 0 ? Y(value) + 4 + _valueCaps : Y(value) - 4;
                if (_chart.Labels != Labels.All)
                    foreach (var other in values.Where(other => other.Value < 0 == value < 0 && Math.Abs(other.X - x) < (Wide(other.Text, number) + wide) / 2 + 2))
                        if (Math.Abs(other.Y - y) < _valueCaps + 2.5) y = value < 0 ? other.Y + _valueCaps + 2.5 : other.Y - _valueCaps - 2.5;
                values.Add((text, value, x, y));
            }
        }
    }

    /// <summary>Writes a value around a middle and on a line. Where a limit would cross it, the paper lies between them.</summary>
    /// <param name="text">The value.</param>
    /// <param name="style">Its look.</param>
    /// <param name="x">Its middle.</param>
    /// <param name="y">The line it stands on.</param>
    /// <param name="place">Where a limit lies, across or down.</param>
    /// <param name="across">Whether that is across.</param>
    private void Write(string text, TextStyle style, double x, double y, Func<double, double> place, bool across)
    {
        double wide = Wide(text, style) / 2 + 1.5, top = y - _valueCaps - 1.5, bottom = y + 1.5;
        if (_chart.Limits.Any(limit => place(limit.Value) is var at && (across ? at > x - wide && at < x + wide : at > top && at < bottom))) _shapes.Add(new Shape.Rectangle(x - wide, top, 2 * wide, bottom - top) { Fill = _look.Paper });
        _shapes.Add(new Shape.Label(text, x, y) { Style = style, Anchor = Align.Centre });
    }

    private TextStyle Smaller(TextStyle style, double wide, double room)
    {
        if (wide <= room) return style;
        var size = style.Size ?? _space.Style.Size!.Value;
        return style with { Size = Math.Floor(size * room / wide * 100) / 100 };
    }

    private Pen Dashed(Limit limit) => new(1.1, limit.Colour ?? _look.Base) { Dashes = [4.5, 3] };

    private static double Within(double centre, double width, double from, double to) => width >= to - from ? (from + to) / 2 : Math.Clamp(centre, from + width / 2, to - width / 2);

    private void Line(Trend trend, Func<int, double> x, Func<double, double> y, double zero, double top, double bottom)
    {
        var colour = _colours[trend];
        var pen = new Pen(_look.LineWidth, colour) { Cap = trend.Dashed ? LineCap.Flat : LineCap.Round, Join = LineJoin.Round, Dashes = trend.Dashed ? [_look.LineWidth * 3, _look.LineWidth * 2] : [] };
        for (int start = 0, end; start < trend.Values.Count; start = end + 1)
        {
            for (end = start; end < trend.Values.Count && !double.IsNaN(trend.Values[end]); end++) { }
            if (end == start) continue;
            Shape.Point[] points = [.. Enumerable.Range(start, end - start).Select(i => new Shape.Point(x(i), y(trend.Values[i])))];
            if (points.Length == 1)
            {
                _shapes.Add(new Shape.Ellipse(points[0].X, points[0].Y, _look.LineWidth * 1.2) { Fill = colour });
                continue;
            }
            if (trend.Filled)
                _shapes.Add(new Shape.Polyline([new(points[0].X, y(zero)), .. points, new(points[^1].X, y(zero))]) { Closed = true, Fill = zero > 0 || trend.Values.Any(value => value < 0) ? colour with { Opacity = 0.1 } : new Paint.Linear(0, top, 0, bottom, new Paint.Stop(0, colour with { Opacity = 0.18 }), new Paint.Stop(1, colour with { Opacity = 0.02 })) });
            _shapes.Add(new Shape.Polyline(points) { Stroke = pen });
        }
        var last = Last(trend);
        if (last >= 0) _shapes.Add(new Shape.Ellipse(x(last), y(trend.Values[last]), _look.LineWidth * 1.9) { Fill = colour, Stroke = new Pen(_look.LineWidth * 0.8, _look.Paper) });
    }

    private static int Last(Trend trend)
    {
        var last = trend.Values.Count - 1;
        while (last >= 0 && double.IsNaN(trend.Values[last])) last--;
        return last;
    }

    // ---- bars that lie ----

    private double Lying()
    {
        var width = _space.Width;
        var names = _chart.Names.Count;
        var labels = BarLabels();
        var above = _chart.Series.Count > 1 ? Legend(width) : 0;
        var slots = _chart.Stacked ? 1 : _bars.Count;
        var hidden = _chart.Axis.Hidden;
        var below = hidden ? 1 + _depth : _smallCaps + _depth + 6;

        // Names over two fifths of the width are set in two lines, or made a little smaller.
        var most = width * 0.4;
        var rows = _chart.Names.Select(name => Fit(name, most) ?? throw Refuse($"The name '{name}' takes more than two fifths of the chart. Make the chart wider or the name shorter.")).ToArray();
        var left = Math.Min(most, rows.Max(row => row.Max(line => Wide(line, _small)))) + 7;

        // Limits have their words above the bars, in as few rows as they fit in.
        var limits = Array.ConvertAll([.. _chart.Limits.OrderBy(limit => limit.Value)], limit => (limit.Value, Words: LimitWords(limit)));

        var tall = rows.Max(row => row.Length) * _smallCaps * 1.6;
        var need = names * Math.Max(Math.Max(15, tall + 4), slots * Math.Max(11, _valueCaps * 1.6) + (slots - 1) * Gap + 5);
        var right = width - (hidden ? 1 : 2);
        Scale scale;
        string[] numbers;
        for (var apart = 45.0; ; apart *= 1.5)
        {
            scale = MakeScale(right - left, apart);
            numbers = Array.ConvertAll(scale.Ticks, tick => Say(tick, scale.Decimals, Math.Max(Math.Abs(scale.From), Math.Abs(scale.To))));
            if (hidden || apart > right - left || _chart.Axis.Step is not null || numbers.Max(number => Wide(number, _small)) + 8 <= (right - left) / (numbers.Length - 1)) break;
        }
        if (!hidden) right = Math.Min(right, width - Wide(numbers[^1], _small) / 2 * (scale.Ticks[^1] >= scale.To ? 1 : 0));
        var start = left;
        for (var (pass, before) = (0, double.NaN); pass < 20 && right - start != before; pass++)
        {
            // Room for a number at the end of the longest bar, on either side. What one side takes moves the bars of the other.
            before = right - start;
            foreach (var (_, value, _) in labels)
            {
                double share = scale.Share(value), text = Wide(Say(value), _value) + 5.5;
                if (value >= 0) right = Math.Min(right, start + (width - text - start) / Math.Max(share, 1e-9));
                else start = Math.Max(start, right - (right - left - text) / Math.Max(1 - share, 1e-9));
            }
        }
        if (!(right - start >= 20)) throw Refuse($"No room is left for the bars of a chart {width:0} points wide.");
        double X(double value) => start + scale.Share(value) * (right - start);

        var taken = new List<double>(); // how far every row of limits is used
        foreach (var (value, words) in limits)
        {
            var wide = words.Sum(word => word.Width) + 3;
            if (wide > width) throw _space.Refuse("The name of a limit is wider than the chart.");
            var from = Within(X(value), wide, 0, width) - wide / 2;
            var row = taken.FindIndex(end => end + 8 <= from);
            if (row < 0) (row, taken) = (taken.Count, [.. taken, 0]);
            taken[row] = from + wide;
            foreach (var word in words)
            {
                _shapes.Add(new Shape.Label(word.Text, from, above + row * _line) { Style = word.Style, Vertical = VerticalAlign.Top });
                from += word.Width + 3;
            }
        }
        var top = above + taken.Count * _line + 1;
        var height = _chart.Height ?? top + need + below;
        var bottom = height - below;
        var band = (bottom - top) / names;
        if (!(band >= Math.Max(Math.Max(4, tall), labels.Count == 0 ? 0 : _valueCaps * 1.2 / 0.8 * (_chart.Labels == Labels.All ? slots : 1)))) throw Refuse($"{names} names do not fit in a chart {height:0.#} points high. Leave its {nameof(Chart.Height)} out, and it will be as high as it needs.");
        double Y(int name) => top + band * (name + 0.5);

        var free = double.MinValue; // from where on no number of the axis stands
        if (!hidden)
            for (var i = 0; i < scale.Ticks.Length; i++)
            {
                var x = X(scale.Ticks[i]);
                _shapes.Add(new Shape.Line(x, top, x, bottom) { Stroke = new Pen(0.6, _look.Grid) });
                var wide = Wide(numbers[i], _small);
                x = Within(x, wide, 0, width);
                if (x - wide / 2 < free) continue;
                free = x + wide / 2 + 4;
                _shapes.Add(new Shape.Label(numbers[i], x, bottom + 6) { Style = _small, Anchor = Align.Centre, Vertical = VerticalAlign.Top });
            }
        MakeBars(band, (name, slot, thick, from, to, colour, rounded) =>
        {
            var y = Y(name) + slot;
            _shapes.Add(Bar(from, to, rounded, (along, across) => new(X(along), y + across * thick), thick, Math.Abs(X(to) - X(from))));
            _shapes[^1] = (Shape.Path)_shapes[^1] with { Fill = colour };
        });
        var zero = Math.Clamp(0, scale.From, scale.To);
        _shapes.Add(new Shape.Line(X(zero), top, X(zero), bottom) { Stroke = new Pen(0.8, _look.Base) });
        foreach (var limit in _chart.Limits) _shapes.Add(new Shape.Line(X(limit.Value), top, X(limit.Value), bottom) { Stroke = Dashed(limit) });
        foreach (var (at, value, _) in labels)
        {
            var text = Say(value);
            var wide = Wide(text, _value) / 2 + 4;
            Write(text, _value, value < 0 ? X(value) - wide : X(value) + wide, Y(at.Name) + at.Slot * (Thickness(band, slots) + Gap) + _valueCaps / 2, X, true);
        }
        for (var i = 0; i < names; i++)
            for (var row = 0; row < rows[i].Length; row++)
                _shapes.Add(new Shape.Label(rows[i][row], left - 7, Y(i) + _smallCaps / 2 + (row - (rows[i].Length - 1) / 2.0) * _smallCaps * 1.6) { Style = Smaller(_small, rows.Max(lines => lines.Max(line => Wide(line, _small))), most), Anchor = Align.Right });
        return height;
    }

    // ---- what both have ----

    /// <summary>One bar on its way to the page: how far from the middle of its name it starts and how thick it is, and between which values it lies.</summary>
    private delegate void MakeBar(int name, double slot, double thick, double from, double to, Colour colour, bool rounded);

    private void MakeBars(double band, MakeBar make)
    {
        if (_bars.Count == 0) return;
        var slots = _chart.Stacked ? 1 : _bars.Count;
        var thick = Thickness(band, slots);
        if (thick < 0.3) throw Refuse($"{_chart.Names.Count * slots} bars do not fit side by side. Make the chart wider, or show the numbers as a {nameof(Trend)}.");
        for (var name = 0; name < _chart.Names.Count; name++)
        {
            double below = 0, above = 0;
            for (var i = 0; i < _bars.Count; i++)
            {
                var value = _bars[i].Values[name];
                if (double.IsNaN(value) || value == 0) continue;
                var colour = value < 0 && _bars[i].BelowZero is { } other ? other : _colours[_bars[i]];
                if ((_chart.Stacked ? Highlight : _bars[i].Highlight) is { } best && best != name) colour = Pale(colour);
                if (!_chart.Stacked)
                {
                    make(name, (i - slots / 2.0) * (thick + Gap) + Gap / 2, thick, 0, value, colour, true);
                    continue;
                }
                var from = value < 0 ? below : above;
                var outer = !_bars.Skip(i + 1).Any(next => value < 0 ? next.Values[name] < 0 : next.Values[name] > 0);
                make(name, -thick / 2, thick, from, from + value, colour, outer);
                if (value < 0) below += value;
                else above += value;
            }
        }
    }

    private double Thickness(double band, int slots) => Math.Min(_look.BarWidth, (band * 0.8 - (slots - 1) * Gap) / slots);

    private static Colour Pale(Colour colour)
    {
        static byte Lighter(byte part) => (byte)(255 - (255 - part) * 45 / 100);
        return colour with { Red = Lighter(colour.Red), Green = Lighter(colour.Green), Blue = Lighter(colour.Blue) };
    }

    /// <summary>A bar, round at its far end and square where it stands. One that stands on another leaves a thin gap.</summary>
    private static Shape.Path Bar(double from, double to, bool rounded, Func<double, double, Shape.Point> place, double thick, double length)
    {
        // Along the bar places are counted in values, so a length on the paper is a part of the whole.
        double At(double points) => to - (to - from) * Math.Min(1, points / Math.Max(length, 1e-9));
        var near = from == 0 || length < 3 * Gap ? from : At(length - Gap);
        var round = rounded ? Math.Min(3, Math.Min(thick / 2, from == 0 || length < 3 * Gap ? length : length - Gap)) : 0;
        if (round <= 0) return new(Move(place(near, 0)), Go(place(to, 0)), Go(place(to, 1)), Go(place(near, 1)), Shape.Step.Close);
        const double Soft = 0.4477; // how far from the corner the handles of a quarter of a circle are
        double side = round / thick, soft = side * Soft;
        return new(Move(place(near, 0)), Go(place(At(round), 0)), Bend(place(At(round * Soft), 0), place(to, soft), place(to, side)), Go(place(to, 1 - side)),
            Bend(place(to, 1 - soft), place(At(round * Soft), 1), place(At(round), 1)), Go(place(near, 1)), Shape.Step.Close);

        static Shape.Step Move(Shape.Point at) => Shape.Step.Move(at.X, at.Y);
        static Shape.Step Go(Shape.Point at) => Shape.Step.Line(at.X, at.Y);
        static Shape.Step Bend(Shape.Point one, Shape.Point two, Shape.Point at) => Shape.Step.Curve(one.X, one.Y, two.X, two.Y, at.X, at.Y);
    }

    /// <summary>
    /// The numbers to be written at bars: whose they are, how many bars from the middle of the name, and how much of the room of the name they have.
    /// </summary>
    private List<((int Name, double Slot) At, double Value, double Room)> BarLabels()
    {
        var labels = new List<((int, double), double, double)>();
        if (_bars.Count == 0 || _chart.Labels == Labels.None) return labels;
        var all = _chart.Labels == Labels.All;
        if (_chart.Stacked)
        {
            var sums = Enumerable.Range(0, _chart.Names.Count).Select(Sums).ToArray();
            var best = Highlight ?? Best([.. sums.Select(sum => sum.Above > 0 ? sum.Above : sum.Below)]);
            for (var name = 0; name < sums.Length; name++)
            {
                if (!all && name != best) continue;
                if (sums[name].Above > 0) labels.Add(((name, 0), sums[name].Above, 1));
                if (sums[name].Below < 0) labels.Add(((name, 0), sums[name].Below, 1));
            }
            return labels;
        }
        var slots = _bars.Count;
        for (var i = 0; i < slots; i++)
        {
            var values = _bars[i].Values;
            var best = _bars[i].Highlight ?? (slots == 1 ? Best(values) : -1);
            for (var name = 0; name < values.Count; name++)
                if (!double.IsNaN(values[name]) && (all || name == best)) labels.Add(((name, i - (slots - 1) / 2.0), values[name], all ? slots == 1 ? 0.95 : 0 : 1));
        }
        return labels;
    }

    /// <summary>The name that a stack of bars is about, if any.</summary>
    private int? Highlight => _bars.Find(one => one.Highlight is not null)?.Highlight;

    /// <summary>The place of the highest value, or of the lowest when none is above zero.</summary>
    private static int Best(IReadOnlyList<double> values)
    {
        var best = -1;
        for (var i = 0; i < values.Count; i++) if (!double.IsNaN(values[i]) && (best < 0 || values[i] > values[best])) best = i;
        if (best >= 0 && values[best] <= 0) for (var i = 0; i < values.Count; i++) if (values[i] < values[best]) best = i;
        return best;
    }

    /// <summary>The names below the bars, in lines, and whether only every second, third and so on is printed.</summary>
    private (string[][] Rows, int Every) LayNames(double band, double plot)
    {
        var rows = new string[_chart.Names.Count][];
        var fit = true;
        for (var i = 0; i < rows.Length && fit && _bars.Count > 0; i++) fit = (rows[i] = Fit(_chart.Names[i], band - 3)!) is not null;
        if (fit && _bars.Count > 0 && rows.All(row => row.Length == 1 || _chart.Names.Count <= 12)) return (rows, 1);
        // Many names, or those under a line, are a sequence, in which the reader fills in what is left out.
        if (_bars.Count > 0 && _chart.Names.Count <= 12) throw Refuse($"The name '{_chart.Names[Array.FindIndex(rows, row => row is null)]}' does not fit under its bar. Lay the chart {nameof(Chart.Sideways)}, make it wider, or shorten the name.");
        var longest = _chart.Names.MaxBy(name => Wide(name ?? "", _small)) ?? "";
        var widest = Wide(longest, _small) + 8;
        if (widest > plot) throw Refuse($"The name '{longest}' is wider than the chart.");
        return ([.. _chart.Names.Select(name => new[] { name ?? "" })], _bars.Count == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(widest / band)));
    }

    /// <summary>A name in one line, or in two of about the same width, or nothing when even those would have to be made too small.</summary>
    private string[]? Fit(string? name, double room)
    {
        name ??= "";
        if (Wide(name, _small) <= room) return [name];
        string[]? best = null;
        var least = double.MaxValue;
        for (var at = name.IndexOf(' '); at >= 0; at = name.IndexOf(' ', at + 1))
        {
            string[] two = [name[..at].Trim(), name[(at + 1)..].Trim()];
            if (Math.Max(Wide(two[0], _small), Wide(two[1], _small)) is var wide && wide < least) (best, least) = (two, wide);
        }
        if (Wide(name, _small) * Least <= room && !(least <= room)) return [name];
        return least * Least <= room ? best : null;
    }

    /// <summary>Which colour is which, in as many lines as it takes. Returns how high that is.</summary>
    private double Legend(double width)
    {
        double x = 0, y = 0, high = Math.Max(7, _smallCaps + 1);
        foreach (var one in _chart.Series)
        {
            var name = one.Name ?? "";
            var wide = 11 + Wide(name, _small);
            if (wide > width) throw Refuse($"The name '{name}' is wider than the chart.");
            if (x > 0 && x + wide > width) (x, y) = (0, y + Math.Max(high + 4, _smallCaps * 2));
            var middle = y + high / 2;
            if (one is Trend trend) _shapes.Add(new Shape.Line(x, middle, x + 8, middle) { Stroke = new Pen(_look.LineWidth, _colours[one]) { Dashes = trend.Dashed ? [2.4, 1.6] : [] } });
            else _shapes.Add(new Shape.Rectangle(x, middle - 3.5, 7, 7) { CornerRadius = 1.5, Fill = _colours[one] });
            _shapes.Add(new Shape.Label(name, x + 11, middle) { Style = _small, Vertical = VerticalAlign.Middle });
            x += wide + 14;
        }
        return y + high + 9;
    }

    /// <summary>Words to the right of the chart, at the height of what they are about.</summary>
    private sealed class End(double value, Colour? colour, List<(string Text, TextStyle Style, double Offset)> words, double width)
    {
        public double Value => value;

        public Colour? Colour => colour;

        public List<(string Text, TextStyle Style, double Offset)> Words => words;

        public double Width => width;

        public double Y { get; set; }

        public bool Moved { get; set; }
    }

    private List<End> Ends(bool named)
    {
        var ends = new List<End>();
        foreach (var trend in _trends)
        {
            if (Last(trend) is not (>= 0 and var last)) continue;
            var words = new List<(string, TextStyle)>();
            if (named) words.Add((trend.Name ?? "", _value with { Bold = _chart.Labels == Labels.None ? _value.Bold : false }));
            if (_chart.Labels != Labels.None) words.Add((Say(trend.Values[last]), _value));
            if (words.Count > 0) Add(trend.Values[last], _colours[trend], words);
        }
        foreach (var limit in _chart.Limits) Add(limit.Value, null, [.. LimitWords(limit).Select(word => (word.Text, word.Style))]);
        return ends;

        void Add(double value, Colour? colour, List<(string Text, TextStyle Style)> words)
        {
            var placed = new List<(string, TextStyle, double)>();
            var at = 0.0;
            foreach (var (text, style) in words)
            {
                if (text.Length == 0) continue;
                placed.Add((text, style, at));
                at += Wide(text, style) + 3;
            }
            if (placed.Count > 0) ends.Add(new(value, colour, placed, at - 3));
        }
    }

    private (string Text, TextStyle Style, double Width)[] LimitWords(Limit limit)
    {
        var plain = _value with { Bold = false, Colour = limit.Colour ?? _look.Base };
        var number = _chart.Format is { } format ? format(limit.Value) ?? "" : Say(limit.Value, Scale.Places([limit.Value]), Math.Max(-_low, _high));
        (string Text, TextStyle Style)[] words = [(limit.Name ?? "", plain), (number, plain with { Bold = _value.Bold })];
        return [.. words.Where(word => word.Text.Length > 0).Select(word => (word.Text, word.Style, Wide(word.Text, word.Style)))];
    }

    /// <summary>Moves words that would lie on one another apart, all of them together as little as possible.</summary>
    private void Place(List<End> ends, Func<double, double> y, double from, double to)
    {
        if (ends.Count == 0) return;
        ends = [.. ends.OrderByDescending(end => end.Value)]; // equal ones stay in their order
        var apart = _valueCaps * 1.7;
        var least = from + _valueCaps / 2 + 0.5;
        var room = to - _valueCaps / 2 - _depth - least - (ends.Count - 1) * apart;
        if (room < 0) throw Refuse($"{ends.Count} lines cannot all be named beside a chart of this height. Make it higher.");
        // Places that would come too close become one group around the middle of where they want to be.
        var groups = new List<(double Sum, int Count)>();
        for (var i = 0; i < ends.Count; i++)
        {
            groups.Add((y(ends[i].Value) - i * apart, 1));
            while (groups.Count > 1 && groups[^2].Sum / groups[^2].Count > groups[^1].Sum / groups[^1].Count)
            {
                var (sum, count) = groups[^1];
                groups.RemoveAt(groups.Count - 1);
                groups[^1] = (groups[^1].Sum + sum, groups[^1].Count + count);
            }
        }
        var next = 0;
        foreach (var (sum, count) in groups)
            for (var i = 0; i < count; i++, next++) ends[next].Y = least + Math.Clamp(sum / count - least, 0, room) + next * apart;
        var moved = ends.Exists(end => Math.Abs(end.Y - y(end.Value)) > 2);
        foreach (var end in ends) end.Moved = moved;
    }

    /// <summary>The chart in words, for those who cannot see it: all of its numbers, or for a long one those that matter. It says no words of its own, so it is right in every language.</summary>
    private string Words()
    {
        var all = _chart.Series.Count * _chart.Names.Count <= 100;
        return string.Join("; ", _chart.Series.Select(one => $"{one.Name}: {string.Join(", ", Which(one).Select(i => $"{_chart.Names[i]} {Say(one.Values[i])}"))}").Concat(_chart.Limits.Select(limit => string.Join(' ', LimitWords(limit).Select(word => word.Text)))));

        IEnumerable<int> Which(Series one)
        {
            var known = Enumerable.Range(0, one.Values.Count).Where(i => !double.IsNaN(one.Values[i]));
            if (all || !known.Any()) return known;
            return new[] { known.First(), known.MinBy(i => one.Values[i]), known.MaxBy(i => one.Values[i]), known.Last() }.Distinct().Order();
        }
    }
}
