using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Controllers;

/// <summary>The daily standup: one status per member, squad and day, and the history of saved notes.</summary>
[ApiController]
[Route("api")]
public sealed class StandupController(SoloScrumDbContext db, CurrentUser current, SettingsService settings) : ControllerBase
{
    /// <summary>Leave created by marking someone "off" starts with this text, so it can be found and removed again.</summary>
    public const string OffNote = "Off - daily standup";
    public static string OffNoteFor(string reason) => reason.Trim().Length > 0 ? $"{OffNote}: {reason.Trim()}" : OffNote;
    public static bool IsStandupLeave(string note) => note.StartsWith(OffNote, StringComparison.Ordinal);

    private sealed record TaskLine(string AssigneeId, string Status, bool Blocked, string? BlockedReason, string Title, int Number, double? EstimateHours, string LobKey);

    public sealed record StandupQuery(string? Squad, string? Date, string? Member, string? From, string? To, string? Hsquad, string? Hmember);

    /// <summary>Notes saved in the earlier format (yesterday / today) are shown as one status.</summary>
    public static string LegacyStatus(StandupEntry e) =>
        string.Join("\n", new[] { e.Yesterday.Length > 0 ? $"Yesterday: {e.Yesterday}" : "", e.Today.Length > 0 ? $"Today: {e.Today}" : "" }.Where(s => s.Length > 0));

    public static IQueryable<StandupEntry> HistoryQuery(SoloScrumDbContext db, DateTime from, DateTime to, string? squad, string? member) =>
        db.StandupEntry.AsNoTracking().Include(e => e.Squad).Include(e => e.Member)
            .Where(e => e.Date >= from && e.Date <= to)
            .Where(e => string.IsNullOrEmpty(squad) || e.SquadId == squad)
            .Where(e => string.IsNullOrEmpty(member) || e.MemberId == member)
            .OrderByDescending(e => e.Date).ThenBy(e => e.Squad.Name).ThenBy(e => e.Member.Name);

    [HttpGet("standup")]
    public async Task<IActionResult> Get([FromQuery] StandupQuery f)
    {
        var me = await current.RequireViewAsync("standup.view");
        var today = Dates.TodayUtc();
        var date = Dates.Param(f.Date) ?? today;
        var hFrom = Dates.Param(f.From) ?? today.AddDays(-13);
        var hTo = Dates.Param(f.To) ?? (date > today ? date : today);

        var squads = await db.Squad.AsNoTracking().OrderBy(s => s.Name).Select(s => new { s.Id, s.Name }).ToListAsync();
        var cal = await settings.GetCalendarAsync();
        var history = await HistoryQuery(db, hFrom, hTo, f.Hsquad, f.Hmember).Take(500).ToListAsync();
        var allMembers = await db.Member.AsNoTracking().OrderBy(m => m.Name).Select(m => new { m.Id, m.Name }).ToListAsync();

        var squadId = !string.IsNullOrEmpty(f.Squad) ? f.Squad : squads.FirstOrDefault()?.Id ?? "";
        var squad = squads.FirstOrDefault(s => s.Id == squadId);

        // Previous working day (suggestions look at what was finished since then).
        var prev = date.AddDays(-1);
        for (var i = 0; i < 14 && !Capacity.IsWorkingDay(prev, cal); i++) prev = prev.AddDays(-1);

        var squadMembers = squad is null ? [] : await db.SquadMembership.AsNoTracking()
            .Where(m => m.SquadId == squadId && m.Member.Active)
            .OrderBy(m => m.Member.Name)
            .Select(m => new { m.MemberId, m.Member.Name }).ToListAsync();
        // A member filter that belongs to another squad is ignored, so changing the squad never leaves an empty page.
        var members = !string.IsNullOrEmpty(f.Member) && squadMembers.Any(m => m.MemberId == f.Member) ? squadMembers.Where(m => m.MemberId == f.Member).ToList() : squadMembers;
        var ids = members.Select(m => m.MemberId).ToList();

        var entries = await db.StandupEntry.AsNoTracking().Where(e => e.Date == date && e.SquadId == squadId && ids.Contains(e.MemberId)).ToListAsync();
        var tasks = await db.WorkItem.AsNoTracking()
            .Where(t => t.Type == "TASK" && t.AssigneeId != null && ids.Contains(t.AssigneeId) && t.Lob.SquadId == squadId
                && ((t.Status == "DONE" && t.DoneAt >= prev && t.DoneAt < date) || t.Status == "IN_PROGRESS" || (t.Blocked && t.Status != "DONE")))
            .OrderBy(t => t.Rank).ThenBy(t => t.Number)
            .Select(t => new TaskLine(t.AssigneeId!, t.Status, t.Blocked, t.BlockedReason, t.Title, t.Number, t.EstimateHours, t.Lob.Code)).ToListAsync();
        var leaves = await db.Leave.AsNoTracking().Where(l => ids.Contains(l.MemberId) && l.StartDate <= date && l.EndDate >= date).ToListAsync();
        var offAnywhere = (await db.StandupEntry.AsNoTracking().Where(e => e.Date == date && ids.Contains(e.MemberId) && e.IsOff).Select(e => e.MemberId).ToListAsync()).ToHashSet();

        var entryOf = entries.ToDictionary(e => e.MemberId);
        static string Line(TaskLine t) => $"{WorkItems.ItemKey(t.LobKey, t.Number)} {t.Title}{(t.EstimateHours is { } h ? $" ({Num.JsString(h)}h)" : "")}";

        var cards = members.Select(m =>
        {
            var e = entryOf.GetValueOrDefault(m.MemberId);
            var mine = tasks.Where(t => t.AssigneeId == m.MemberId).ToList();
            var done = mine.Where(t => t.Status == "DONE").Select(t => Line(t)).ToList();
            var doing = mine.Where(t => t.Status == "IN_PROGRESS").Select(t => Line(t)).ToList();
            var suggestion = string.Join("\n", new[]
            {
                done.Count > 0 ? $"Finished since {Dates.Format(prev)}:\n- {string.Join("\n- ", done)}" : "",
                doing.Count > 0 ? $"In progress:\n- {string.Join("\n- ", doing)}" : "",
            }.Where(s => s.Length > 0));
            var blockedList = string.Join("\n", mine.Where(t => t.Blocked).Select(t => $"{Line(t)}{(!string.IsNullOrEmpty(t.BlockedReason) ? $" — {t.BlockedReason}" : "")}"));
            var initialStatus = e is null ? "" : e.Status.Length > 0 ? e.Status : LegacyStatus(e);
            // Leave on that day: added by this page (can be undone here) or on the member's own page (cannot).
            var mineLeaves = leaves.Where(l => l.MemberId == m.MemberId).ToList();
            bool SameDay(Leave l) => l.StartDate == date && l.EndDate == date;
            var viaStandup = mineLeaves.FirstOrDefault(l => SameDay(l) && IsStandupLeave(l.Note));
            var external = mineLeaves.FirstOrDefault(l => !(SameDay(l) && IsStandupLeave(l.Note)));
            var off = (e?.IsOff ?? false) || offAnywhere.Contains(m.MemberId) || viaStandup != null || external != null;
            var leaveNote = external != null && viaStandup == null && !(e?.IsOff ?? false) && !offAnywhere.Contains(m.MemberId)
                ? (external.Note.Length > 0 ? external.Note : "recorded as leave") : null;
            var standupLeaveReason = viaStandup != null ? System.Text.RegularExpressions.Regex.Replace(viaStandup.Note, @"^Off - daily standup:?\s*", "") : "";
            return new
            {
                member = new { id = m.MemberId, name = m.Name },
                saved = e != null, updatedAt = e?.UpdatedAt is { } u ? DateTime.SpecifyKind(u, DateTimeKind.Utc) : (DateTime?)null,
                off, leaveNote, suggestion, blockedList, initialStatus,
                initialBlockers = e?.Blockers ?? "",
                initialOffReason = e != null ? e.OffReason : standupLeaveReason,
            };
        }).ToList();

        return Ok(new
        {
            squads, allMembers,
            squadId, squadName = squad?.Name,
            squadMembers = squadMembers.Select(m => new { id = m.MemberId, name = m.Name }),
            member = f.Member ?? "",
            date = Dates.ToIso(date),
            dayLabel = $"{Dates.Weekdays[(int)date.DayOfWeek]}, {Dates.Format(date)}{(Capacity.IsWorkingDay(date, cal) ? "" : " (not a working day)")}",
            canEdit = me.Permissions.Contains("standup.edit"),
            cards,
            history = new
            {
                from = Dates.ToIso(hFrom), to = Dates.ToIso(hTo), squad = f.Hsquad ?? "", member = f.Hmember ?? "",
                rows = history.Select(h => new
                {
                    h.Id, date = Dates.ToIso(h.Date), dateLabel = Dates.Format(h.Date), h.SquadId, squad = h.Squad.Name, member = h.Member.Name,
                    off = h.IsOff, h.OffReason, status = h.Status.Length > 0 ? h.Status : LegacyStatus(h), h.Blockers,
                }),
            },
        });
    }

    public sealed record SaveRequest(string? Date, string? SquadId, string? MemberId, string? Status, string? Blockers, bool Off, string? OffReason);

    /// <summary>
    /// Save one member's status for one day. Marking the member "off" clears the status and adds a one-day leave so capacity and the
    /// timeline plan around that day; unmarking removes that leave. A day with no status, no blockers and not off removes the note.
    /// </summary>
    [HttpPost("standup")]
    public async Task<IActionResult> Save([FromBody] SaveRequest body)
    {
        await current.RequirePermissionAsync("standup.edit");
        var date = Check.Date(body.Date);
        if (string.IsNullOrEmpty(body.SquadId) || string.IsNullOrEmpty(body.MemberId)) throw new UserException("Please choose the squad and the member");
        static string Long(string? v)
        {
            v ??= "";
            if (v.Length > 4000) throw new UserException("Text is too long (4000 characters at most)");
            return v;
        }
        var status = body.Off ? "" : Long(body.Status);
        var blockers = body.Off ? "" : Long(body.Blockers);
        var reason = (body.OffReason ?? "").Trim();
        if (reason.Length > 200) throw new UserException("The reason is too long (200 characters at most)");
        var offReason = body.Off ? reason : "";
        if (!await db.SquadMembership.AnyAsync(m => m.SquadId == body.SquadId && m.MemberId == body.MemberId))
            throw new UserException("This person is not a member of the squad");

        await using var tx = await db.Database.BeginTransactionAsync();
        var existing = await db.StandupEntry.FirstOrDefaultAsync(e => e.Date == date && e.SquadId == body.SquadId && e.MemberId == body.MemberId);
        var empty = !body.Off && status.Trim().Length == 0 && blockers.Trim().Length == 0;
        if (empty)
        {
            if (existing != null) db.StandupEntry.Remove(existing);
        }
        else if (existing != null)
        {
            // Notes saved in the earlier format (yesterday / today) are folded into the status the first time they are edited.
            existing.Status = status; existing.Blockers = blockers; existing.IsOff = body.Off; existing.OffReason = offReason; existing.Yesterday = ""; existing.Today = "";
        }
        else
        {
            db.StandupEntry.Add(new StandupEntry { Date = date, SquadId = body.SquadId, MemberId = body.MemberId, Status = status, Blockers = blockers, IsOff = body.Off, OffReason = offReason, Yesterday = "", Today = "" });
        }
        // A person is off for every squad they are in, so the other squads' notes for that day follow.
        foreach (var other in await db.StandupEntry.Where(e => e.Date == date && e.MemberId == body.MemberId && e.SquadId != body.SquadId).ToListAsync())
        {
            other.IsOff = body.Off; other.OffReason = offReason;
        }

        var sameDay = await db.Leave.Where(l => l.MemberId == body.MemberId && l.StartDate <= date && l.EndDate >= date).ToListAsync();
        var ours = sameDay.Where(l => l.StartDate == date && l.EndDate == date && IsStandupLeave(l.Note)).ToList();
        if (body.Off)
        {
            var covered = sameDay.Any(l => !ours.Contains(l));
            if (ours.Count > 0) ours[0].Note = OffNoteFor(offReason);
            else if (!covered) db.Leave.Add(new Leave { MemberId = body.MemberId, StartDate = date, EndDate = date, Note = OffNoteFor(offReason) });
        }
        else if (ours.Count > 0)
        {
            db.Leave.RemoveRange(ours);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true, message = "Saved." });
    }
}
