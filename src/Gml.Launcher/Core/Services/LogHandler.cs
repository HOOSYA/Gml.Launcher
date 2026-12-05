using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.RegularExpressions;
using Gml.Launcher.Core.Exceptions;
using Gml.Launcher.Core.Services;
using Sentry;

public class LogHandler
{
    private const int TailLines = 200;
    private const int TailLength = 30_000;
    // The game may print its launch arguments, a session token must not leave the computer in a report.
    private static readonly Regex Credential =
        new(@"(?i)(access_?token|password)([""']?\s*[,=:]?\s*[""']?)([A-Za-z0-9_\-\.]{6,})", RegexOptions.Compiled);
    private readonly Queue<string> _tail = new();
    private readonly ReportThrottle _throttle = new();
    private readonly Subject<string> _errorDataSubject = new();
    private readonly Queue<string> _recentLogs = new();
    private readonly List<string> _logBuffer = new();
    private static readonly string[] LogLevels = { "[INFO]", "[WARNING]", "[ERROR]", "[DEBUG]" };
    public Queue<string> RecentLogs => _recentLogs;
    public List<string> LogBuffer => _logBuffer;

    public LogHandler()
    {
        _errorDataSubject
            .Where(data => !string.IsNullOrEmpty(data)
                           && !data.Contains("[gml-patch]", StringComparison.OrdinalIgnoreCase)
                           && !data.Contains("/api/v1/integrations/texture/skins/", StringComparison.OrdinalIgnoreCase)
                           && !data.Contains("/api/v1/integrations/texture/capes/", StringComparison.OrdinalIgnoreCase)
                           )
            .Subscribe(ProcessLogLine);

        Observable.Interval(TimeSpan.FromSeconds(1))
            .Subscribe(_ => FlushLogBuffer());
    }

    private void ProcessLogLine(string logLine)
    {
        if (LogLevels.Any(level => logLine.Contains(level, StringComparison.OrdinalIgnoreCase)))
        {
            FlushLogBuffer();
        }

        lock (_tail)
        {
            _tail.Enqueue(logLine);
            while (_tail.Count > TailLines) _tail.Dequeue();
        }

        _recentLogs.Enqueue(logLine);

        if (_recentLogs.Count > 30)
        {
            _recentLogs.Dequeue();
        }

        _logBuffer.Add(logLine);
    }

    private void FlushLogBuffer()
    {
        if (_logBuffer.Count > 0)
        {
            HandleErrorData(string.Join(Environment.NewLine, _logBuffer));
            _logBuffer.Clear();
        }
    }

    private void HandleErrorData(string data)
    {
        Debug.WriteLine(data);

        try
        {
            if (IsErrorLog(data))
            {
                var exception = data.Contains("java.")
                    ? ExtractJavaException(data)
                    : ExtractException(data);

                ShowError(ResourceKeysDictionary.GameProfileError, data);
                Report(data, exception);
            }
            else if (data.Contains("Exception", StringComparison.OrdinalIgnoreCase))
            {
                ShowError(ResourceKeysDictionary.GameProfileError, data);
                Report(data, new MinecraftException(Redact(data)));
            }
        }
        catch (Exception exception)
        {
            SentrySdk.CaptureException(exception);
        }
    }

    /// <summary>Sends a problem of the game once, together with the log which led to it.</summary>
    private void Report(string data, Exception exception)
    {
        if (!_throttle.Allow(data)) return;

        string tail;

        lock (_tail)
            tail = string.Join(Environment.NewLine, _tail);

        if (tail.Length > TailLength) tail = tail[^TailLength..];

        SentrySdk.CaptureException(exception, scope => scope.SetExtra("log.tail", Redact(tail)));
    }

    private static string Redact(string text) => Credential.Replace(text, "$1$2***");

    private bool IsErrorLog(string data)
    {
        var errorLogRegex = new Regex(@"\blevel=""ERROR""\b", RegexOptions.Singleline);
        var throwableRegex = new Regex(@"<log4j:Throwable><!\[CDATA\[(.*?)\]\]></log4j:Throwable>", RegexOptions.Singleline);

        return errorLogRegex.IsMatch(data) || throwableRegex.IsMatch(data) ||
               (data.Contains("Exception", StringComparison.OrdinalIgnoreCase) &&
                !data.Contains("INFO", StringComparison.OrdinalIgnoreCase) &&
                !data.Contains("WARN", StringComparison.OrdinalIgnoreCase));
    }

    private Exception ExtractException(string data)
    {
        var throwableRegex = new Regex(@"<log4j:Throwable><!\[CDATA\[(.*?)\]\]></log4j:Throwable>", RegexOptions.Singleline);
        var match = throwableRegex.Match(data);

        if (match.Success)
        {
            var stackTrace = match.Groups[1].Value;
            return new MinecraftException(Redact(stackTrace));
        }

        return new MinecraftException(Redact(data));
    }

    private Exception ExtractJavaException(string data)
    {
        var javaExceptionRegex = new Regex(@"(java\.(.*?)\.)Exception: (.*?)\n", RegexOptions.Singleline);
        var match = javaExceptionRegex.Match(data);

        if (match.Success)
        {
            var exceptionMessage = match.Groups[3].Value;
            return new MinecraftException(Redact(exceptionMessage));
        }

        return new MinecraftException(Redact(data));
    }

    private void ShowError(string key, string message)
    {
    }

    private static class ResourceKeysDictionary
    {
        public static string GameProfileError = "GameProfileError";
    }

    public void ProcessLogs(string data)
    {
        _errorDataSubject.OnNext(data);
    }
}
