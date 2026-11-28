using System.Globalization;
using System.Text;

namespace Tsume.App.Platform.Rtss;

/// <summary>One sample of everything the Classic overlay shows besides what RTSS fills in itself (FPS, frametime).</summary>
public sealed record ClassicOverlayFrame
{
    public int? CpuPercent { get; init; }
    public double? CpuClockMhz { get; init; }
    public double? CpuWatts { get; init; }
    public int? CpuTempC { get; init; }
    public int? GpuPercent { get; init; }
    public double? GpuWatts { get; init; }
    public double? GpuVramMb { get; init; }
    public double? RamUsedGb { get; init; }
    public int? RamPercent { get; init; }
    public int? FanRpm { get; init; }
    public int? TdpWatts { get; init; }
    public Battery.Reading? Battery { get; init; }

    /// <summary>Temperature at which the reading turns red.</summary>
    public int TempHotC { get; init; } = 85;
}

/// <summary>
/// Builds the Classic overlay's RTSS hypertext in the style of MangoHud's default HUD (MIT, flightlessmango): a dark
/// translucent box, coloured group names, white right-aligned values with small units, purple dividers in the
/// horizontal layout and a green frametime graph. Tsume's levels follow MangoHud's presets: FPS only, Horizontal,
/// Extended and Detailed.
/// The text is a set of positioned layers, written the way RTSS's OverlayEditor writes its own, into Tsume's own RTSS
/// slot, so a level, theme or position change shows on the next frame without restarting RTSS.
/// </summary>
public static class ClassicOverlayFormatter
{
    // MangoHud's default colours (overlay_params.cpp). Fills are AARRGGBB.
    private const string BoxFill = "80020202";       // background_color 020202 at background_alpha 0.5
    private const string SeparatorFill = "FFAD64C1"; // horizontal_separator_color
    private const string GpuColor = "2E9762";
    private const string CpuColor = "2E97CB";
    private const string VramColor = "AD64C1";
    private const string RamColor = "C26693";
    private const string EngineColor = "EB5B5B";
    private const string BatteryColor = "FF9078";
    private const string TextColor = "FFFFFF";
    private const string FrametimeColor = "00FF00";
    private const string AlarmColor = "FF453A";

    private const string Missing = "--";

    /// <summary>
    /// Text size in percent of the OSD font, and the units' size (MangoHud draws units at 55%). While OverlayEditor's
    /// Essential layout is loaded it sets that font to 14 px, so these give 18 px text and 10 px units.
    /// </summary>
    private const int TextSize = 130;
    private const int UnitSize = 72;

    // Layout grid for 18 px text.
    private const int Pad = 8;
    private const int LineHeight = 24;
    private const int ValueWidth = 46;     // right-aligned value cell: four digits
    private const int UnitGap = 2;
    private const int UnitWidth = 24;      // room for "MHz", "GiB", "FPS"

    // Vertical table (Extended and Detailed): name, then three value columns ending at these x positions.
    private const int TableWidth = 344;
    private static readonly int[] TableColumns = [140, 222, 304];
    private const int GraphCaptionHeight = 18;
    private const int TableGraphHeight = 40;

    // Horizontal row (Bar).
    private const int RowHeight = 32;
    private const int RowGraphWidth = 150;
    private const int RowGraphHeight = 24;

    /// <summary>The box <paramref name="level"/> is drawn in, for placement and the touch-drag handle.</summary>
    public static (int Width, int Height) GetSize(RtssOverlayLevel level) => level switch
    {
        RtssOverlayLevel.Fps      => (Pad + ValueWidth + Pad, RowHeight),
        RtssOverlayLevel.Bar      => (HorizontalWidth, RowHeight),
        RtssOverlayLevel.Detailed => (TableWidth, TableHeight(ExtendedRows)),
        RtssOverlayLevel.Full     => (TableWidth, TableHeight(DetailedRows)),
        _                         => (0, 0),
    };

    /// <summary>The size in pixels of RTSS's frametime graph for <paramref name="level"/>, or null when it has none.</summary>
    public static (int Width, int Height)? FrametimeGraphSize(RtssOverlayLevel level) => level switch
    {
        RtssOverlayLevel.Bar => (RowGraphWidth, RowGraphHeight),
        RtssOverlayLevel.Detailed or RtssOverlayLevel.Full => (TableWidth - 2 * Pad, TableGraphHeight),
        _ => null,
    };

    /// <summary>The hypertext for <paramref name="level"/>, with its top-left corner at <paramref name="x"/>, <paramref name="y"/> in the game's frame.</summary>
    public static string Format(RtssOverlayLevel level, ClassicOverlayFrame frame, int x, int y)
    {
        var hud = new Hud(x, y);

        switch (level)
        {
            case RtssOverlayLevel.Fps:
                FormatFpsOnly(hud);
                break;
            case RtssOverlayLevel.Bar:
                FormatHorizontal(hud, frame);
                break;
            case RtssOverlayLevel.Detailed:
                FormatTable(hud, ExtendedRows(frame));
                break;
            case RtssOverlayLevel.Full:
                FormatTable(hud, DetailedRows(frame));
                break;
        }

        return hud.ToString();
    }

    // Preset 1, FPS only: the frame rate in a small box.
    private static void FormatFpsOnly(Hud hud)
    {
        var (width, height) = GetSize(RtssOverlayLevel.Fps);
        hud.Box(width, height);
        hud.Value(Pad + ValueWidth, (RowHeight - LineHeight) / 2, "<FR>", TextColor);
    }

    // Preset 2, Horizontal: FPS, graph, CPU, GPU, RAM, VRAM and battery in one row, split by purple dividers.
    private static void FormatHorizontal(Hud hud, ClassicOverlayFrame frame)
    {
        hud.Box(HorizontalWidth, RowHeight);
        var y = (RowHeight - LineHeight) / 2;
        var x = Pad;

        foreach (var item in HorizontalItems(frame))
        {
            if (x > Pad)
            {
                hud.Separator(x - Pad / 2 - 1, 6, RowHeight - 12);
            }

            if (item.IsGraph)
            {
                hud.Graph(x, (RowHeight - RowGraphHeight) / 2);
                x += RowGraphWidth + Pad;
                continue;
            }

            hud.Label(x, y, item.Name, item.NameColor);
            x += item.NameWidth;
            foreach (var reading in item.Readings)
            {
                x += ValueWidth;
                hud.Value(x, y, reading.Value, reading.Color);
                if (reading.Unit.Length > 0) hud.Unit(x, y, reading.Unit);
                x += UnitGap + UnitWidth;
            }
            x += Pad;
        }
    }

    // Presets 3 and 4, Extended and Detailed: one group per row in a table, then the frametime graph.
    private static void FormatTable(Hud hud, IReadOnlyList<Row> rows)
    {
        var height = TableHeight(rows);
        hud.Box(TableWidth, height);

        var y = Pad / 2;
        foreach (var row in rows)
        {
            if (row.Name.Length > 0) hud.Label(Pad, y, row.Name, row.NameColor);
            for (var i = 0; i < row.Readings.Count && i < TableColumns.Length; i++)
            {
                var reading = row.Readings[i];
                if (reading.Value.Length == 0) continue;
                hud.Value(TableColumns[i], y, reading.Value, reading.Color);
                if (reading.Unit.Length > 0) hud.Unit(TableColumns[i], y, reading.Unit);
            }
            y += LineHeight;
        }

        y += Pad / 2;
        hud.Caption(Pad, y, "Frametime", EngineColor);
        y += GraphCaptionHeight;
        hud.Graph(Pad, y);
    }

    private static int TableHeight(Func<ClassicOverlayFrame, IReadOnlyList<Row>> rows) => TableHeight(rows(new ClassicOverlayFrame()));

    private static int TableHeight(IReadOnlyList<Row> rows) =>
        Pad / 2 + rows.Count * LineHeight + Pad / 2 + GraphCaptionHeight + TableGraphHeight + Pad;

    private static IReadOnlyList<Row> ExtendedRows(ClassicOverlayFrame frame) =>
    [
        new("GPU", GpuColor, [Load(frame.GpuPercent), Watts(frame.GpuWatts)]),
        new("CPU", CpuColor, [Load(frame.CpuPercent), Temp(frame), new(Whole(frame.CpuClockMhz), "MHz")]),
        new("", CpuColor, [Watts(frame.CpuWatts)]),
        new("VRAM", VramColor, [new(Gib(frame.GpuVramMb / 1024.0), "GiB")]),
        new("RAM", RamColor, [new(Gib(frame.RamUsedGb), "GiB")]),
        BatteryRow(frame),
        new("<APP>", EngineColor, [new("<FR>", "FPS"), new("<FT>", "ms")]),
    ];

    private static IReadOnlyList<Row> DetailedRows(ClassicOverlayFrame frame)
    {
        var rows = new List<Row>(ExtendedRows(frame));
        var engine = rows[^1];
        rows.RemoveAt(rows.Count - 1);

        rows.Add(new("FAN", TextColor, [new(Whole(frame.FanRpm), "RPM")]));
        rows.Add(new("TDP", EngineColor, [Watts(frame.TdpWatts)]));
        rows.Add(engine);
        // The resolution is wide, so the clock goes in the last column.
        rows.Add(new("<RES>", EngineColor, [Empty, Empty, new("<TIME=%H:%M>", "")]));
        return rows;
    }

    private static Row BatteryRow(ClassicOverlayFrame frame)
    {
        var battery = frame.Battery;
        List<Reading> readings = [Load(battery?.Percent)];
        if (SystemWatts(frame) is { } watts) readings.Add(Watts(watts));
        if (battery?.EstimatedMinutes is { } minutes)
            readings.Add(new(string.Create(CultureInfo.InvariantCulture, $"{minutes / 60}:{minutes % 60:00}"), ""));
        return new("BATT", BatteryColor, readings);
    }

    private static IEnumerable<HorizontalItem> HorizontalItems(ClassicOverlayFrame frame)
    {
        yield return new("FPS", EngineColor, 40, [new("<FR>", "")]);
        yield return HorizontalItem.Graph;
        yield return new("CPU", CpuColor, 40, [Load(frame.CpuPercent), Watts(frame.CpuWatts)]);
        yield return new("GPU", GpuColor, 40, [Load(frame.GpuPercent), Watts(frame.GpuWatts)]);
        yield return new("RAM", RamColor, 44, [new(Gib(frame.RamUsedGb), "GiB")]);
        yield return new("VRAM", VramColor, 52, [new(Gib(frame.GpuVramMb / 1024.0), "GiB")]);

        List<Reading> battery = [Load(frame.Battery?.Percent)];
        if (SystemWatts(frame) is { } watts) battery.Add(Watts(watts));
        yield return new("BATT", BatteryColor, 52, battery);
    }

    /// <summary>The Bar level's width: each group's name, cells and padding, plus the graph.</summary>
    private static int HorizontalWidth
    {
        get
        {
            var width = Pad;
            foreach (var item in HorizontalItems(new ClassicOverlayFrame { Battery = new Battery.Reading(0, false, -1, Battery.Flow.Draining) }))
            {
                width += item.IsGraph
                    ? RowGraphWidth + Pad
                    : item.NameWidth + item.Readings.Count * (ValueWidth + UnitGap + UnitWidth) + Pad;
            }
            return width;
        }
    }

    /// <summary>An empty table cell.</summary>
    private static readonly Reading Empty = new("", "");

    private static Reading Load(int? percent) => new(Whole(percent), "%");

    private static Reading Watts(double? watts) => new(Whole(watts), "W");

    private static Reading Watts(int? watts) => new(Whole(watts), "W");

    private static Reading Temp(ClassicOverlayFrame frame) =>
        new(Whole(frame.CpuTempC), "°C",
            frame.CpuTempC is { } temp && temp >= frame.TempHotC ? AlarmColor : TextColor);

    /// <summary>What the machine draws from its battery; unknown on wall power.</summary>
    private static double? SystemWatts(ClassicOverlayFrame frame) =>
        frame.Battery is { Flow: Battery.Flow.Draining, Watts: { } watts } ? Math.Abs(watts) : null;

    private static string Whole(double? value) =>
        value is { } v && double.IsFinite(v) ? Math.Round(v).ToString("0", CultureInfo.InvariantCulture) : Missing;

    private static string Whole(int? value) =>
        value is { } v ? v.ToString(CultureInfo.InvariantCulture) : Missing;

    private static string Gib(double? value) =>
        value is { } v && double.IsFinite(v) ? v.ToString("0.0", CultureInfo.InvariantCulture) : Missing;

    private sealed record Reading(string Value, string Unit, string Color = TextColor);

    private sealed record Row(string Name, string NameColor, IReadOnlyList<Reading> Readings);

    private sealed record HorizontalItem(string Name, string NameColor, int NameWidth, IReadOnlyList<Reading> Readings)
    {
        public static readonly HorizontalItem Graph = new("", "", 0, []);

        public bool IsGraph => ReferenceEquals(this, Graph);
    }

    /// <summary>
    /// Writes RTSS layers the way OverlayEditor does: <c>&lt;P=x,y&gt;&lt;Ln&gt;</c>, an optional fill
    /// (<c>&lt;C=AARRGGBB&gt;&lt;B=0,0&gt;\b&lt;C&gt;</c>), an optional extent <c>&lt;E=w,h,align&gt;</c>, then the text.
    /// </summary>
    private sealed class Hud(int originX, int originY)
    {
        private readonly StringBuilder _text = new(2048);
        private int _layer;

        public void Box(int width, int height) =>
            Layer(0, 0, $"<C={BoxFill}><B=0,0>\b<C><E={width},{height}> ");

        public void Separator(int x, int y, int height) =>
            Layer(x, y, $"<C={SeparatorFill}><B=0,0>\b<C><E=2,{height}> ");

        public void Label(int x, int y, string name, string color) =>
            Layer(x, y, $"<S={TextSize}><C={color}>{name}<C><S>");

        /// <summary>A value right-aligned so that it ends at <paramref name="right"/>.</summary>
        public void Value(int right, int y, string value, string color) =>
            Layer(right - ValueWidth, y, $"<E={ValueWidth},{LineHeight},2><S={TextSize}><C={color}>{value}<C><S>\r");

        /// <summary>A small unit raised to the top of the line, just after a value ending at <paramref name="right"/>.</summary>
        public void Unit(int right, int y, string unit) =>
            Layer(right + UnitGap, y + 2, $"<S={UnitSize}><C={TextColor}>{unit}<C><S>");

        public void Caption(int x, int y, string text, string color) =>
            Layer(x, y, $"<S={UnitSize}><C={color}>{text}<C><S>");

        public void Graph(int x, int y) =>
            Layer(x, y, $"<C={FrametimeColor}><OBJ=00000000><C>");

        private void Layer(int x, int y, string body)
        {
            // The box comes first, so the slot's text starts with the overlay's own position:
            // Tsume finds the drawn overlay by it (RtssSharedMemory.IsTsumeSlotAtPosition).
            _text.Append(CultureInfo.InvariantCulture, $"<P={originX + x},{originY + y}><L{_layer++}>");
            _text.Append(body);
        }

        public override string ToString() => _text.ToString();
    }
}
