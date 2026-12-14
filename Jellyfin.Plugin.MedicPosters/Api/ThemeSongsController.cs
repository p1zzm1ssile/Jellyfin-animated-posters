using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.MedicPosters.Posters;
using Jellyfin.Plugin.MedicPosters.ScheduledTasks;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.MedicPosters.Api;

/// <summary>Theme songs, under /MedicPosters/ThemeSongs, for admins only: they're written into the media folders.</summary>
[ApiController]
[Route("MedicPosters/ThemeSongs")]
[Authorize(Policy = "RequiresElevation")]
[Produces(MediaTypeNames.Application.Json)]
public class ThemeSongsController : ControllerBase
{
    private readonly ThemeSongService _service;
    private readonly PosterStore _store;
    private readonly ITaskManager _taskManager;

    public ThemeSongsController(ThemeSongService service, PosterStore store, ITaskManager taskManager)
    {
        _service = service;
        _store = store;
        _taskManager = taskManager;
    }

    [HttpGet("Status")]
    public ActionResult GetStatus()
    {
        var titles = _service.Titles();
        var ids = titles.Select(t => t.Id).ToHashSet();
        var (songs, failures, lastRun) = _store.Read(s => (
            s.ThemeSongs.Values.OrderByDescending(r => r.MadeUtc).ToList(),
            s.ThemeFailures.Values.Where(f => ids.Contains(f.ItemId)).OrderByDescending(f => f.Utc).Take(50).ToList(),
            s.LastThemeRun));
        var mine = songs.Where(r => ids.Contains(r.ItemId)).ToList();
        var progress = _service.Progress;
        bool running = progress is not null
            || _taskManager.ScheduledTasks.Any(t => t.ScheduledTask is MakeThemeSongsTask && t.State != TaskState.Idle);
        return Json(new
        {
            titles = titles.Count,
            made = mine.Count,
            bytes = songs.Sum(r => r.Bytes),
            running,
            progress,
            lastRun,
            failures,
            recent = mine.Take(24).Select(Song)
        });
    }

    private static object Song(ThemeSongRecord r) => new
    {
        itemId = r.ItemId.ToString("N"),
        title = r.Title,
        from = r.From,
        sourceName = r.SourceName,
        start = r.Start,
        seconds = r.Seconds,
        bytes = r.Bytes,
        madeUtc = r.MadeUtc
    };

    /// <summary>Starts the Make theme songs task now; with redoAll, the ones it made already are made again too.</summary>
    [HttpPost("Run")]
    public ActionResult Run([FromQuery] bool redoAll = false)
    {
        if (!Plugin.Instance!.Configuration.MakeThemeSongs)
        {
            return Conflict(new { error = "Switch theme songs on and save first." });
        }

        if (_service.Progress is not null)
        {
            return Conflict(new { error = "Theme songs are already being made." });
        }

        _service.RedoAllNextRun = redoAll;
        _taskManager.QueueScheduledTask<MakeThemeSongsTask>();
        return Accepted();
    }

    [HttpPost("Stop")]
    public ActionResult Stop()
    {
        _taskManager.CancelIfRunning<MakeThemeSongsTask>();
        return NoContent();
    }

    /// <summary>Makes a title's theme song into the preview file, from a picked film or episode and time if given, without changing anything.</summary>
    [HttpPost("Preview")]
    public async Task<ActionResult> Preview([FromBody] ThemePreviewRequest request, CancellationToken ct)
    {
        if (request is null || request.ItemId == Guid.Empty)
        {
            return BadRequest(new { error = "Pick a film or series." });
        }

        var (item, info, error) = await _service.PreviewAsync(request.ItemId, request.SourceId, request.Start, request.Seconds, ct).ConfigureAwait(false);
        return Json(new { ok = error is null, error, itemId = item?.Id.ToString("N"), title = item?.Name, song = info is null ? null : Song(info) });
    }

    [HttpGet("Preview/Audio")]
    [Produces("audio/mpeg")]
    public ActionResult PreviewAudio()
    {
        if (!System.IO.File.Exists(_store.ThemePreviewPath))
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(_store.ThemePreviewPath, "audio/mpeg");
    }

    /// <summary>Puts the preview in as that title's theme song.</summary>
    [HttpPost("Preview/Use")]
    public async Task<ActionResult> UsePreview(CancellationToken ct)
    {
        var (item, error) = await _service.UsePreviewAsync(ct).ConfigureAwait(false);
        return Json(new { ok = error is null, error, itemId = item?.Id.ToString("N"), title = item?.Name });
    }

    /// <summary>A theme song it made, for playing on the settings page.</summary>
    [HttpGet("Audio/{itemId}")]
    [Produces("audio/mpeg")]
    public ActionResult Audio([FromRoute] Guid itemId)
    {
        var record = _store.Read(s => s.ThemeSongs.GetValueOrDefault(itemId));
        if (record is null || !System.IO.File.Exists(record.Path))
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(record.Path, "audio/mpeg");
    }

    [HttpPost("Remove/{itemId}")]
    public async Task<ActionResult> Remove([FromRoute] Guid itemId) =>
        await _service.RemoveAsync(itemId).ConfigureAwait(false) ? NoContent() : NotFound();

    /// <summary>Takes away every theme song it made; ones you added yourself stay.</summary>
    [HttpPost("RemoveAll")]
    public async Task<ActionResult> RemoveAll()
    {
        if (_service.Progress is not null)
        {
            return Conflict(new { error = "Stop making theme songs first." });
        }

        int count = await _service.RemoveAllAsync().ConfigureAwait(false);
        return Json(new { removed = count });
    }

    private ContentResult Json(object body) =>
        Content(JsonSerializer.Serialize(body, PosterStore.JsonOptions), MediaTypeNames.Application.Json);
}

public class ThemePreviewRequest
{
    public Guid ItemId { get; set; }

    /// <summary>For a series, the episode to cut it from; for a film, the film. Only used with a start.</summary>
    public Guid? SourceId { get; set; }

    /// <summary>Seconds into the film or episode; none for where it would be made from.</summary>
    public double? Start { get; set; }

    public double? Seconds { get; set; }
}
