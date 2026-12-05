using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Gml.Client;
using Gml.Client.Interfaces;
using Sentry;
using Splat;

namespace Gml.Launcher.Core.Services;

/// <summary>
///     Facts about the player and the computer attached to every error report, so that the panel shows who had the
///     problem and on what. Collecting them must never become a second failure.
/// </summary>
public static class DiagnosticContext
{
    private static readonly ConcurrentDictionary<string, string> Values = new();

    public static string Release =>
        $"launcher@{Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown"}";

    /// <summary>Remembers a fact known to a screen: the nickname, the chosen profile, the memory setting.</summary>
    public static void Set(string name, object? value)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture);

        if (string.IsNullOrWhiteSpace(text))
            Values.TryRemove(name, out _);
        else
            Values[name] = text;
    }

    public static SentryEvent Attach(SentryEvent report)
    {
        foreach (var (name, value) in Values)
            report.SetTag(name, value.Length > 200 ? value[..200] : value);

        Add(report, "os.description", () => RuntimeInformation.OSDescription);
        Add(report, "os.arch", () => RuntimeInformation.OSArchitecture.ToString());
        Add(report, "cpu.threads", () => Environment.ProcessorCount);
        Add(report, "culture", () => CultureInfo.CurrentCulture.Name);
        Add(report, "ram.total_mb", () => Locator.Current.GetService<ISystemService>()?.GetMaxRam());
        Add(report, "launcher.memory_mb", () => Environment.WorkingSet / 1024 / 1024);
        Add(report, "launcher.uptime_s",
            () => (long)(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds);
        Add(report, "game.folder", () => Locator.Current.GetService<IGmlClientManager>()?.InstallationDirectory);
        Add(report, "disk.free_gb", () =>
        {
            var folder = Locator.Current.GetService<IGmlClientManager>()?.InstallationDirectory;

            return folder is null
                ? null
                : new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace / (1L << 30);
        });

        return report;
    }

    private static void Add(SentryEvent report, string name, Func<object?> value)
    {
        try
        {
            if (value() is { } result) report.SetExtra(name, result);
        }
        catch (Exception)
        {
            // The report is more important than one of its fields.
        }
    }
}
