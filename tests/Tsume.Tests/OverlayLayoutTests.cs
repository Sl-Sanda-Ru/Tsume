using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tsume.App.Platform.Rtss;

namespace Tsume.Tests;

/// <summary>
/// Every overlay theme must give each level the box size Tsume's placement code assumes
/// (<see cref="RtssOverlayMetrics.GetSize"/>), or snapping, dragging and the drag hand-off would be off.
/// </summary>
public sealed partial class OverlayLayoutTests
{
    [GeneratedRegex(@"<E=(\d+),(\d+)><I=")]
    private static partial Regex PanelExtentRegex();

    [GeneratedRegex(@"^VisibilitySource=Tsume level (\d) visible$")]
    private static partial Regex LevelRegex();

    public static TheoryData<string> Layouts => new()
    {
        Path.Combine("Essential", "essential_tsume.ovl"),
        Path.Combine("Classic", "classic_tsume.ovl"),
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void EachLevelPanel_MatchesOverlayMetrics(string relativePath)
    {
        var path = Path.Combine(FindRepoRoot(), "src", "Tsume.App", "Overlays", relativePath);
        var lines = File.ReadAllLines(path, Encoding.Latin1);   // the layouts are Windows-1252; only ASCII is matched

        var panels = new Dictionary<RtssOverlayLevel, (int Width, int Height)>();
        var layerCount = 0;
        int? level = null;

        foreach (var line in lines)
        {
            if (line.StartsWith("[Layer", StringComparison.Ordinal))
            {
                layerCount++;
                level = null;
                continue;
            }

            if (LevelRegex().Match(line) is { Success: true } levelMatch)
            {
                level = int.Parse(levelMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                continue;
            }

            if (level is { } current && line.StartsWith("Text=", StringComparison.Ordinal)
                && PanelExtentRegex().Match(line) is { Success: true } extent)
            {
                panels.TryAdd((RtssOverlayLevel)current, (int.Parse(extent.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(extent.Groups[2].Value, CultureInfo.InvariantCulture)));
            }
        }

        Assert.InRange(layerCount, 1, 256);
        foreach (var expected in new[] { RtssOverlayLevel.Fps, RtssOverlayLevel.Bar, RtssOverlayLevel.Detailed, RtssOverlayLevel.Full })
        {
            Assert.True(panels.TryGetValue(expected, out var size), $"{relativePath}: no panel layer for {expected}");
            Assert.Equal(RtssOverlayMetrics.GetSize(expected), size);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Tsume.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing Tsume.slnx.");
    }
}
