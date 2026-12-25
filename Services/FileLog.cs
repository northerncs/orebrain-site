using System.Collections.Concurrent;
using System.Text;

namespace OreBrain.Services;

/// <summary>
/// A lasting log on disk (2026-12-25, going-live plan step A3; audit HYG-8): warnings and errors from every part of the site, plus the
/// app's own start and stop lines, go to App_Data/logs/orebrain-yyyyMMdd.log (UTC days), one line each, written by one background
/// thread so a request never waits on the disk. Files older than Logging:File:KeepDays (30) are deleted at start and at each new day.
/// Never logs request bodies, cookies or passwords: only what the code itself passes to ILogger. Off with Logging:File:Enabled=false.
/// </summary>
public sealed class FileLogProvider : ILoggerProvider
{
    readonly string dir;
    readonly int keepDays;
    readonly LogLevel min;
    readonly BlockingCollection<string> queue = new(10_000);
    readonly Thread writer;
    string? day;
    static readonly UTF8Encoding NoBom = new(false);

    public FileLogProvider(string dir, int keepDays, LogLevel min)
    {
        this.dir = dir; this.keepDays = keepDays; this.min = min;
        Directory.CreateDirectory(dir);
        writer = new Thread(Write) { IsBackground = true, Name = "ob-file-log" };
        writer.Start();
    }

    public static void Add(WebApplicationBuilder b)
    {
        var c = b.Configuration.GetSection("Logging:File");
        if (!c.GetValue("Enabled", true)) return;
        var dir = Path.Combine(b.Environment.ContentRootPath, "App_Data", "logs");
        b.Logging.AddProvider(new FileLogProvider(dir, c.GetValue("KeepDays", 30), c.GetValue("MinLevel", LogLevel.Warning)));
    }

    public ILogger CreateLogger(string category) => new Logger(this, category);

    internal void Put(string line) { if (!queue.IsAddingCompleted) queue.TryAdd(line); }   // a full queue drops the line rather than block a request

    void Write()
    {
        foreach (var line in queue.GetConsumingEnumerable())
        {
            try
            {
                var today = DateTime.UtcNow.ToString("yyyyMMdd");
                if (today != day) { day = today; Prune(); }
                File.AppendAllText(Path.Combine(dir, $"orebrain-{today}.log"), line, NoBom);
            }
            catch { /* the log must never take the site down */ }
        }
    }

    void Prune()
    {
        foreach (var f in Directory.EnumerateFiles(dir, "orebrain-*.log"))
            if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-keepDays)) try { File.Delete(f); } catch { }
    }

    public void Dispose() { queue.CompleteAdding(); writer.Join(TimeSpan.FromSeconds(3)); }

    sealed class Logger(FileLogProvider p, string category) : ILogger
    {
        // the app's own start/stop lines are Information: keep those so a restart shows in the log
        bool Lifetime => category.StartsWith("Microsoft.Hosting.Lifetime", StringComparison.Ordinal);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level != LogLevel.None && (level >= p.min || (Lifetime && level >= LogLevel.Information));
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format)
        {
            if (!IsEnabled(level)) return;
            var sb = new StringBuilder().Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("Z ")
                .Append(level.ToString().ToUpperInvariant()[..4]).Append(' ').Append(category).Append(": ").Append(format(state, e).Replace("\r", "").Replace("\n", " | "));
            if (e is not null) sb.Append(" | ").Append(e.ToString().Replace("\r", "").Replace("\n", " | "));
            p.Put(sb.Append(Environment.NewLine).ToString());
        }
    }
}
