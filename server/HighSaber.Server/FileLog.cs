using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace HighSaber.Server;

public sealed class FileLogOptions
{
    /// <summary>Older files are deleted. 0: write no files.</summary>
    public int Days { get; set; } = 14;
    /// <summary>A day that gets larger than this stops being written, so a flood can't fill the disk.</summary>
    public int MostMegabytes { get; set; } = 50;
}

/// <summary>Writes the log to one file a day in the data folder.</summary>
public sealed class FileLog : ILoggerProvider
{
    readonly BlockingCollection<(DateTime Time, string Line)> waiting = new(10_000);
    readonly string folder;
    readonly FileLogOptions options;
    readonly Thread writer;

    public FileLog(string folder, FileLogOptions options)
    {
        (this.folder, this.options) = (folder, options);
        Directory.CreateDirectory(folder);
        writer = new Thread(Write) { IsBackground = true, Name = "Log" };
        writer.Start();
    }

    public ILogger CreateLogger(string category) => new Logger(this, category[(category.LastIndexOf('.') + 1)..]);

    public void Dispose()
    {
        waiting.CompleteAdding();
        writer.Join(TimeSpan.FromSeconds(3));
    }

    void Write()
    {
        StreamWriter? file = null;
        DateTime day = default;
        foreach (var (time, line) in waiting.GetConsumingEnumerable())
        {
            try
            {
                if (file == null || time.Date != day)
                {
                    file?.Dispose();
                    day = time.Date;
                    DeleteOld(day);
                    file = new StreamWriter(new FileStream(Path.Combine(folder, $"highsaber-{day:yyyy-MM-dd}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete));
                }
                if (file.BaseStream.Position < options.MostMegabytes * 1024L * 1024) file.WriteLine(line);
                if (waiting.Count == 0) file.Flush();
            }
            // A full disk mustn't stop the server
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { file = null; }
        }
        try { file?.Dispose(); } catch (IOException) { }
    }

    void DeleteOld(DateTime today)
    {
        foreach (string path in Directory.EnumerateFiles(folder, "highsaber-*.log"))
            if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path)["highsaber-".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day <= today.AddDays(-options.Days))
                File.Delete(path);
    }

    sealed class Logger(FileLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level != LogLevel.None;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> format)
        {
            var time = DateTime.Now;
            string name = level switch { LogLevel.Trace => "TRACE", LogLevel.Debug => "DEBUG", LogLevel.Information => "INFO ", LogLevel.Warning => "WARN ", _ => "ERROR" };
            // One entry, one line: names from outside can't fake entries
            var text = new StringBuilder($"{time:yyyy-MM-dd HH:mm:ss.fff} {name} {category}: ").Append(OneLine(format(state, error)));
            if (error != null) text.AppendLine().Append("    ").Append(error.ToString().ReplaceLineEndings(Environment.NewLine + "    "));
            if (!log.waiting.IsAddingCompleted) try { log.waiting.TryAdd((time, text.ToString())); } catch (InvalidOperationException) { }
        }

        static string OneLine(string text) => text.Any(char.IsControl) ? string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c)) : text;
    }
}
