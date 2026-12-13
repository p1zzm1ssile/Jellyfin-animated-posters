using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.MedicPosters.Posters;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.MedicPosters.ScheduledTasks;

/// <summary>
/// Makes theme songs for films and series that don't have one yet, when theme songs are switched on. Shows up under
/// Scheduled Tasks, so it can be timed like any other task.
/// </summary>
public class MakeThemeSongsTask : IScheduledTask
{
    private readonly ThemeSongService _service;

    public MakeThemeSongsTask(ThemeSongService service)
    {
        _service = service;
    }

    public string Name => "Make theme songs";

    public string Key => "MedicPostersThemeSongs";

    public string Description => "Cuts a theme song from each film and series that doesn't have one, and puts it in its folder as theme.mp3. Does nothing until theme songs are switched on in Animated Film Posters.";

    public string Category => "Animated Film Posters";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        _service.RunAsync(progress, cancellationToken);

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return new[]
        {
            new TaskTriggerInfo
            {
                Type = TaskTriggerInfoType.DailyTrigger,
                TimeOfDayTicks = TimeSpan.FromHours(3.5).Ticks
            }
        };
    }
}
