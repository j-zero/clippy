using System.Globalization;

namespace Clippy.App;

/// <summary>Looks for updates at most once a day, no matter how often Clippy is started.</summary>
public sealed class UpdateSchedule(string stateFile, Func<bool> enabled, Func<Task> check, TimeProvider? clock = null) : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1), Poll = TimeSpan.FromHours(1);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private ITimer? _timer;

    public void Start() => _timer = _clock.CreateTimer(_ => Log.Observe(RunIfDueAsync(), "Updates"), null, TimeSpan.FromMinutes(1), Poll);

    internal async Task RunIfDueAsync()
    {
        var now = _clock.GetUtcNow();
        if (!enabled() || now - LastCheck() < Interval) return;
        // Written first: a server that is down must not be asked every hour either.
        await File.WriteAllTextAsync(stateFile, now.ToString("O", CultureInfo.InvariantCulture));
        await check();
    }

    private DateTimeOffset LastCheck() =>
        File.Exists(stateFile) && DateTimeOffset.TryParse(File.ReadAllText(stateFile), CultureInfo.InvariantCulture, out var last) && last <= _clock.GetUtcNow()
            ? last : DateTimeOffset.MinValue;

    public void Dispose() => _timer?.Dispose();
}
