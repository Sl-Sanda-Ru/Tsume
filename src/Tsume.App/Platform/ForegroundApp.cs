using System.ComponentModel;
using System.Diagnostics;
using Tsume.App.Platform.Interop;
using Tsume.Core.Diagnostics;

namespace Tsume.App.Platform;

/// <summary>
/// The app whose window was in front when the panel opened (usually the game), and a guarded way to end it.
/// Windows' shell, system processes, and Tsume itself are never targets.
/// </summary>
public static class ForegroundApp
{
    private static readonly Journal Errors = new("errors");

    /// <summary>Processes that own shell or system windows: ending one would take Windows down with it, not an app.</summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "csrss", "winlogon", "wininit", "lsass", "services", "smss", "svchost", "sihost",
        "fontdrvhost", "ctfmon", "ShellExperienceHost", "StartMenuExperienceHost", "ShellHost", "SearchHost",
        "SearchApp", "TextInputHost", "TabTip", "ApplicationFrameHost", "LockApp", "LogonUI", "consent",
    };

    /// <summary>A window and the process behind it, captured so the close acts on exactly what the user saw.</summary>
    public sealed record Target(nint Window, int ProcessId, string Name);

    /// <summary>The app that owns <paramref name="window"/>, or null when there is nothing safe to close.</summary>
    public static Target? Find(nint window)
    {
        if (window == 0) return null;

        User32.GetWindowThreadProcessId(window, out var processId);
        if (processId == 0 || processId == (uint)Environment.ProcessId) return null;

        try
        {
            using var process = Process.GetProcessById((int)processId);
            var name = process.ProcessName;
            if (process.SessionId == 0
                || Protected.Contains(name)
                || name.StartsWith("Tsume", StringComparison.OrdinalIgnoreCase))
                return null;

            return new Target(window, (int)processId, Title(window) ?? name);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Ends the target's process at once, without asking it to save. Returns whether it was ended.</summary>
    public static bool Close(Target target)
    {
        // The window must still belong to the same process: once a process exits, Windows can reuse its ID.
        User32.GetWindowThreadProcessId(target.Window, out var processId);
        if (processId != (uint)target.ProcessId) return false;

        try
        {
            using var process = Process.GetProcessById(target.ProcessId);
            process.Kill();
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Access is denied for an app running as administrator, since Tsume's panel does not.
            Errors.Write($"Closing {target.Name} (PID {target.ProcessId}) failed: {error.Message}");
            return false;
        }
    }

    private static string? Title(nint window)
    {
        var buffer = new char[256];
        var length = User32.GetWindowText(window, buffer, buffer.Length);
        var title = length > 0 ? new string(buffer, 0, length).Trim() : "";
        return title.Length > 0 ? title : null;
    }
}
