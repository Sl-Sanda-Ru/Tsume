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
/// Builds the Classic overlay's RTSS hypertext in the style of MSI Claw's Motion Assistant OSD: coloured group names,
/// white values, half-size units, white <c>|</c> separators and RTSS's own frametime graph. Each Tsume level maps to one
/// of its layouts: FPS alone, Simple, One line and Full. The text goes into Tsume's own RTSS slot, so a level, theme or
/// position change shows on the next frame without restarting RTSS.
/// </summary>
public static class ClassicOverlayFormatter
{
    private const string AppColor = "50B0FF";
    private const string FpsColor = "A0FF50";
    private const string FrametimeColor = "FF8080";
    private const string SeparatorColor = "FFFFFF";
    private const string ValueColor = "FFFFFF";
    private const string AlarmColor = "F06060";
    private const string CpuColor = "80FFFF";
    private const string GpuColor = "FF90FF";
    private const string SysColor = "FF8080";
    private const string BatColor = "FFFF80";
    private const string MemColor = "FFA050";
    private const string FanColor = "9090FF";
    private const string TdpColor = "F06060";

    private const string Graph = "<OBJ=00000000>";

    /// <summary>
    /// Text size in percent of the OSD font, and the units' size. While OverlayEditor's Essential layout is loaded it
    /// sets that font to 14 px, so these give 18 px text and 9 px units, the size of Afterburner's default OSD.
    /// </summary>
    private const int TextSize = 130;
    private const int UnitSize = 65;
    private const string Missing = "--";

    /// <summary>True when <paramref name="level"/> draws RTSS's frametime graph, which the slot's buffer must then hold.</summary>
    public static bool UsesFrametimeGraph(RtssOverlayLevel level) => level >= RtssOverlayLevel.Bar;

    /// <summary>The hypertext for <paramref name="level"/>, placed at <paramref name="x"/>, <paramref name="y"/> in the game's frame.</summary>
    public static string Format(RtssOverlayLevel level, ClassicOverlayFrame frame, int x, int y)
    {
        var text = new StringBuilder(1024);

        // The position comes first: Tsume finds the drawn overlay by it (RtssSharedMemory.IsTsumeSlotAtPosition).
        // <A0=-3> right-aligns values in a three-character field. <S0> is the text size and <S1> the units' size.
        text.Append(CultureInfo.InvariantCulture, $"<P={x},{y}><A0=-3><S0={TextSize}><S1={UnitSize}><S0>");

        switch (level)
        {
            case RtssOverlayLevel.Fps:
                AppendFps(text);
                break;
            case RtssOverlayLevel.Bar:
                AppendSimple(text, frame);
                break;
            case RtssOverlayLevel.Detailed:
                AppendOneLine(text, frame);
                break;
            case RtssOverlayLevel.Full:
                AppendFull(text, frame);
                break;
        }

        return text.ToString();
    }

    // FPS: the frame rate alone.
    private static void AppendFps(StringBuilder text) =>
        text.Append($"<C={AppColor}>FPS <C><C={FpsColor}><A0><FR><A><C>");

    // Simple: FPS and the frametime graph, then temperature, power limit, system draw and battery.
    private static void AppendSimple(StringBuilder text, ClassicOverlayFrame frame)
    {
        text.Append($"<C={AppColor}>FPS <C><C={FpsColor}><A0><FR><A><C><C={FrametimeColor}> {Graph}<C>");
        AppendField(text, "TMP", CpuColor, TempValue(frame), "C", TempColor(frame));
        AppendField(text, "TDP", TdpColor, Whole(frame.TdpWatts), "W");
        AppendField(text, "SYS", SysColor, Whole(SystemWatts(frame)), "W");
        AppendField(text, "BAT", BatColor, Whole(frame.Battery?.Percent), "%");
    }

    // One line: API, FPS, graph and frametime, then CPU, GPU, system draw, battery, memory and fan.
    private static void AppendOneLine(StringBuilder text, ClassicOverlayFrame frame)
    {
        text.Append($"<C={AppColor}><APP> <C><C={FpsColor}><A0><FR><A>{Unit("FPS")}<C>");
        text.Append($"<C={FrametimeColor}> {Graph} <A0><FT><A>{Unit("MS")}<C>");

        text.Append($"<C={SeparatorColor}> | <C><C={CpuColor}>CPU <C><C={ValueColor}>");
        text.Append(Whole(frame.CpuPercent)).Append(Unit("%")).Append(' ');
        text.Append(Decimal(frame.CpuClockMhz / 1000.0)).Append(Unit("G")).Append("<C>");

        text.Append($"<C={SeparatorColor}> | <C><C={GpuColor}>GPU <C><C={ValueColor}>");
        text.Append(Whole(frame.GpuPercent)).Append(Unit("%")).Append(' ');
        text.Append(Whole(frame.GpuWatts)).Append(Unit("W")).Append("<C>");

        AppendField(text, "SYS", SysColor, Whole(SystemWatts(frame)), "W");
        AppendField(text, "BAT", BatColor, Whole(frame.Battery?.Percent), "%");
        AppendField(text, "MEM", MemColor, Whole(frame.RamPercent), "%");
        AppendField(text, "FAN", FanColor, Whole(frame.FanRpm), "");
    }

    // Full: one line per group, then the clock, the API with the frame rate, and the graph with the frametime.
    private static void AppendFull(StringBuilder text, ClassicOverlayFrame frame)
    {
        text.Append($"<C={CpuColor}>CPU:<C><C={ValueColor}> ");
        text.Append(Whole(frame.CpuPercent)).Append(Unit("%")).Append(' ');
        text.Append(Whole(frame.CpuClockMhz)).Append(Unit("MHz")).Append(' ');
        text.Append($"<C={TempColor(frame)}>").Append(TempValue(frame)).Append(Unit("C")).Append("<C> ");
        text.Append(Whole(frame.CpuWatts)).Append(Unit("W")).Append("<C>\n");

        text.Append($"<C={GpuColor}>GPU:<C><C={ValueColor}> ");
        text.Append(Whole(frame.GpuPercent)).Append(Unit("%")).Append(' ');
        text.Append(Decimal(frame.GpuVramMb / 1024.0)).Append(Unit("GB")).Append(' ');
        text.Append(Whole(frame.GpuWatts)).Append(Unit("W")).Append("<C>\n");

        text.Append($"<C={SysColor}>SYS:<C><C={ValueColor}> ").Append(Whole(SystemWatts(frame))).Append(Unit("W")).Append("<C>\n");

        text.Append($"<C={BatColor}>BAT:<C><C={ValueColor}> ").Append(Whole(frame.Battery?.Percent)).Append(Unit("%"));
        if (frame.Battery?.EstimatedMinutes is { } minutes)
        {
            text.Append(' ');
            if (minutes >= 60) text.Append(Whole(minutes / 60)).Append(Unit("h")).Append(' ');
            text.Append(Whole(minutes % 60)).Append(Unit("min"));
        }
        text.Append("<C>\n");

        text.Append($"<C={MemColor}>MEM:<C><C={ValueColor}> ").Append(Decimal(frame.RamUsedGb)).Append(Unit("GB")).Append("<C>\n");
        text.Append($"<C={FanColor}>FAN:<C><C={ValueColor}> ").Append(Whole(frame.FanRpm)).Append(Unit("RPM")).Append("<C>\n");
        text.Append($"  <C={FanColor}><TIME=%H:%M:%S><C>\n");
        text.Append($"<C={AppColor}><APP> <RES><C>  <C={FpsColor}><FR>{Unit("FPS")}<C>\n");
        text.Append($"<C={FrametimeColor}>{Graph}<FT>{Unit("MS")}<C>");
    }

    /// <summary><c>| NAME value unit</c>, as Motion Assistant separates its readings.</summary>
    private static void AppendField(
        StringBuilder text, string name, string nameColor, string value, string unit, string valueColor = ValueColor)
    {
        text.Append($"<C={SeparatorColor}> | <C><C={nameColor}>{name} <C><C={valueColor}>");
        text.Append(value);
        if (unit.Length > 0) text.Append(Unit(unit));
        text.Append("<C>");
    }

    private static string Unit(string unit) => $"<S1>{unit}<S0>";

    private static string TempValue(ClassicOverlayFrame frame) => Whole(frame.CpuTempC);

    private static string TempColor(ClassicOverlayFrame frame) =>
        frame.CpuTempC is { } temp && temp >= frame.TempHotC ? AlarmColor : ValueColor;

    /// <summary>What the machine draws from its battery; unknown on wall power.</summary>
    private static double? SystemWatts(ClassicOverlayFrame frame) =>
        frame.Battery is { Flow: Battery.Flow.Draining, Watts: { } watts } ? Math.Abs(watts) : null;

    private static string Whole(double? value) =>
        value is { } v && double.IsFinite(v) ? Math.Round(v).ToString("0", CultureInfo.InvariantCulture) : Missing;

    private static string Whole(int? value) =>
        value is { } v ? v.ToString(CultureInfo.InvariantCulture) : Missing;

    private static string Decimal(double? value) =>
        value is { } v && double.IsFinite(v) ? v.ToString("0.0", CultureInfo.InvariantCulture) : Missing;
}
