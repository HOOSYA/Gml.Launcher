using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Gml.Launcher.Core.Services;

/// <summary>
///     Mods write the same exception to the game log again and again. Every different problem is reported, its
///     repeats are not: they add nothing and fill the database of the server.
/// </summary>
public class ReportThrottle
{
    private const int SessionLimit = 100;
    private static readonly TimeSpan RepeatAfter = TimeSpan.FromMinutes(10);
    private static readonly Regex Variable = new(@"\d+|0x[0-9a-fA-F]+|@[0-9a-f]+", RegexOptions.Compiled);

    private readonly Dictionary<string, DateTime> _sent = new();
    private int _total;

    public bool Allow(string log)
    {
        // The line naming the exception identifies the problem, times and numbers in it do not.
        var line = log.Split('\n')
            .FirstOrDefault(c => c.Contains("Exception", StringComparison.OrdinalIgnoreCase)) ?? log;
        var key = Variable.Replace(line, "#");
        var now = DateTime.UtcNow;

        lock (_sent)
        {
            if (_total >= SessionLimit) return false;
            if (_sent.TryGetValue(key, out var last) && now - last < RepeatAfter) return false;

            _sent[key] = now;
            _total++;

            return true;
        }
    }
}
