using System.Text.Json;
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

/// <summary>Squads, lines of business and members: the organization pages.</summary>
[ApiController]
[Route("api")]
public sealed class OrganizationController(SoloScrumDbContext db, CurrentUser current, AuditService audit, SettingsService settings) : ControllerBase
{
    private static int? OptionalInt(JsonElement? value)
    {
        var n = Check.NumberOrNull(value, "Must be a whole number");
        if (n is null) return null;
        if (n != Math.Floor(n.Value)) throw new UserException("Must be a whole number");
        if (n < 1) throw new UserException("Must be at least 1");
        if (n > 365) throw new UserException("Must be 365 or less");
        return (int)n.Value;
    }

    // ================= squads =================

    [HttpGet("squads")]
    public async Task<IActionResult> Squads([FromQuery] string? q)
    {
        await current.RequireViewAsync("squads.view");
        var s = await settings.GetAsync();
        var query = db.Squad.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(x => x.Name.Contains(q));
        var squads = await query.OrderBy(x => x.Name).Select(x => new
        {
            x.Id, x.Name, x.Description, x.SprintLengthDays,
            lobs = x.LineOfBusiness.OrderBy(l => l.Name).Select(l => l.Name).ToList(),
            members = x.SquadMembership.Count(m => m.Member.Active),
            weeklyHours = x.SquadMembership.Where(m => m.Member.Active).Sum(m => (double?)m.WeeklyHours) ?? 0,
        }).ToListAsync();
        return Ok(new { squads, defaultSprintLengthDays = s.DefaultSprintLengthDays });
    }

    [HttpGet("squads/{id}")]
    public async Task<IActionResult> Squad(string id)
    {
        await current.RequireViewAsync("squads.view");
        var s = await settings.GetAsync();
        var squad = await db.Squad.AsNoTracking().Where(x => x.Id == id).Select(x => new
        {
            x.Id, x.Name, x.Description, x.SprintLengthDays, x.UpdatedAt,
            lobs = x.LineOfBusiness.OrderBy(l => l.Name).Select(l => new { l.Id, l.Name, l.SprintLengthDays }).ToList(),
            memberships = x.SquadMembership.OrderBy(m => m.Member.Name).Select(m => new { m.Id, m.WeeklyHours, member = new { m.Member.Id, m.Member.Name, m.Member.Role, m.Member.Active } }).ToList(),
        }).FirstOrDefaultAsync() ?? throw new NotFoundException();
        return Ok(new { squad, defaultSprintLengthDays = s.DefaultSprintLengthDays });
    }

    public sealed record SquadRequest(string? Name, string? Description, JsonElement? SprintLengthDays);

    [HttpPost("squads")]
    public async Task<IActionResult> CreateSquad([FromBody] SquadRequest body)
    {
        await current.RequirePermissionAsync("squads.manage");
        var squad = new Squad { Name = Check.Name(body.Name), Description = Check.Text(body.Description), SprintLengthDays = OptionalInt(body.SprintLengthDays) };
        if (await db.Squad.AnyAsync(x => x.Name == squad.Name)) throw new UserException("That name is already used. Please choose another.");
        db.Squad.Add(squad);
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Squad added.", id = squad.Id });
    }

    [HttpPut("squads/{id}")]
    public async Task<IActionResult> UpdateSquad(string id, [FromBody] SquadRequest body)
    {
        await current.RequirePermissionAsync("squads.manage");
        var squad = await db.Squad.FirstOrDefaultAsync(x => x.Id == id) ?? throw new UserException("This record no longer exists.");
        var name = Check.Name(body.Name);
        if (await db.Squad.AnyAsync(x => x.Name == name && x.Id != id)) throw new UserException("That name is already used. Please choose another.");
        squad.Name = name;
        squad.Description = Check.Text(body.Description);
        squad.SprintLengthDays = OptionalInt(body.SprintLengthDays);
        await db.SaveChangesAsync();
        return Ok(new { ok = true, redirect = "/squads" });
    }

    [HttpDelete("squads/{id}")]
    public async Task<IActionResult> DeleteSquad(string id)
    {
        await current.RequirePermissionAsync("squads.manage");
        var squad = await db.Squad.Where(x => x.Id == id).Select(x => new { lobs = x.LineOfBusiness.Count, members = x.SquadMembership.Count }).FirstOrDefaultAsync()
            ?? throw new UserException("This squad no longer exists.");
        if (squad.lobs > 0 || squad.members > 0)
            throw new UserException($"Cannot delete: this squad still has {squad.lobs} line(s) of business and {squad.members} member(s). Move or delete them first.");
        await db.Squad.Where(x => x.Id == id).ExecuteDeleteAsync();
        return Ok(new { ok = true, redirect = "/squads" });
    }

    // ================= lines of business =================

    [HttpGet("lobs")]
    public async Task<IActionResult> Lobs([FromQuery] string? squad, [FromQuery] string? q)
    {
        await current.RequireViewAsync("lobs.view");
        var s = await settings.GetAsync();
        var query = db.LineOfBusiness.AsNoTracking();
        if (!string.IsNullOrEmpty(squad)) query = query.Where(l => l.SquadId == squad);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(l => l.Name.Contains(q));
        var lobs = await query.OrderBy(l => l.Name).Select(l => new
        {
            l.Id, l.Name, key = l.Code, l.Description, l.SquadId, l.SprintLengthDays,
            squad = new { l.Squad.Id, l.Squad.Name, l.Squad.SprintLengthDays },
            items = l.WorkItem.Count,
        }).ToListAsync();
        var squads = await db.Squad.AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.SprintLengthDays }).ToListAsync();
        return Ok(new { lobs, squads, defaultSprintLengthDays = s.DefaultSprintLengthDays });
    }

    [HttpGet("lobs/{id}")]
    public async Task<IActionResult> Lob(string id)
    {
        await current.RequireViewAsync("lobs.view");
        var s = await settings.GetAsync();
        var lob = await db.LineOfBusiness.AsNoTracking().Where(l => l.Id == id).Select(l => new
        {
            l.Id, l.Name, key = l.Code, l.Description, l.SquadId, l.SprintLengthDays, l.UpdatedAt,
            squad = new { l.Squad.Id, l.Squad.Name, l.Squad.SprintLengthDays },
        }).FirstOrDefaultAsync() ?? throw new NotFoundException();
        var squads = await db.Squad.AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.SprintLengthDays }).ToListAsync();
        return Ok(new { lob, squads, defaultSprintLengthDays = s.DefaultSprintLengthDays });
    }

    public sealed record LobRequest(string? Name, string? Description, string? SquadId, JsonElement? SprintLengthDays, string? Key);

    private (string Name, string Description, string SquadId, int? Sprint, string Key) ParseLob(LobRequest b)
    {
        var name = Check.Name(b.Name);
        var description = Check.Text(b.Description);
        if (string.IsNullOrEmpty(b.SquadId)) throw new UserException("Please choose the squad that owns this line of business");
        var sprint = OptionalInt(b.SprintLengthDays);
        var key = WorkItems.NormalizeLobKey(b.Key ?? "");
        if (!WorkItems.IsValidLobKey(key)) throw new UserException("Code must be 2-6 letters or digits and start with a letter (e.g. RB)");
        return (name, description, b.SquadId, sprint, key);
    }

    private async Task EnsureUniqueLob(string name, string key, string? exceptId)
    {
        if (await db.LineOfBusiness.AnyAsync(l => (l.Name == name || l.Code == key) && l.Id != exceptId))
            throw new UserException("That name or code is already used by another line of business.");
    }

    [HttpPost("lobs")]
    public async Task<IActionResult> CreateLob([FromBody] LobRequest body)
    {
        await current.RequirePermissionAsync("lobs.manage");
        var v = ParseLob(body);
        await EnsureUniqueLob(v.Name, v.Key, null);
        if (!await db.Squad.AnyAsync(s => s.Id == v.SquadId)) throw new UserException("Please choose the squad that owns this line of business");
        db.LineOfBusiness.Add(new LineOfBusiness { Name = v.Name, Description = v.Description, SquadId = v.SquadId, SprintLengthDays = v.Sprint, Code = v.Key, NextItemNumber = 1 });
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Line of business added." });
    }

    [HttpPut("lobs/{id}")]
    public async Task<IActionResult> UpdateLob(string id, [FromBody] LobRequest body)
    {
        await current.RequirePermissionAsync("lobs.manage");
        var v = ParseLob(body);
        var lob = await db.LineOfBusiness.FirstOrDefaultAsync(l => l.Id == id) ?? throw new UserException("This record no longer exists.");
        await EnsureUniqueLob(v.Name, v.Key, id);
        if (lob.SquadId != v.SquadId)
        {
            if (await db.WorkItem.AnyAsync(w => w.LobId == id)) throw new UserException("This line of business already has work items, so its squad cannot be changed.");
            // Hours reserved for this line belong to its old squad's memberships, so they end when it moves.
            await db.MemberLobAllocation.Where(a => a.LobId == id).ExecuteDeleteAsync();
        }
        lob.Name = v.Name;
        lob.Description = v.Description;
        lob.SquadId = v.SquadId;
        lob.SprintLengthDays = v.Sprint;
        lob.Code = v.Key;
        await db.SaveChangesAsync();
        return Ok(new { ok = true, redirect = "/lobs" });
    }

    [HttpDelete("lobs/{id}")]
    public async Task<IActionResult> DeleteLob(string id)
    {
        await current.RequirePermissionAsync("lobs.manage");
        var items = await db.WorkItem.CountAsync(w => w.LobId == id);
        if (items > 0) throw new UserException($"Cannot delete: this line of business has {items} work item(s). Delete them first.");
        var sprints = await db.Sprint.CountAsync(s => s.LobId == id);
        var releases = await db.Release.CountAsync(r => r.LobId == id);
        if (sprints > 0 || releases > 0) throw new UserException($"Cannot delete: this line of business has {sprints} sprint(s) and {releases} release(s). Delete them first.");
        await db.LineOfBusiness.Where(l => l.Id == id).ExecuteDeleteAsync();
        return Ok(new { ok = true, redirect = "/lobs" });
    }

    // ================= members =================

    [HttpGet("members")]
    public async Task<IActionResult> Members([FromQuery] string? squad, [FromQuery] string? status, [FromQuery] string? q)
    {
        await current.RequireViewAsync("members.view");
        var s = await settings.GetAsync();
        var today = Dates.TodayUtc();
        status ??= "active";
        var query = db.Member.AsNoTracking();
        if (!string.IsNullOrEmpty(squad)) query = query.Where(m => m.SquadMembership.Any(x => x.SquadId == squad));
        if (status == "active") query = query.Where(m => m.Active);
        else if (status == "inactive") query = query.Where(m => !m.Active);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(m => m.Name.Contains(q) || m.Role.Contains(q));
        var members = await query.OrderBy(m => m.Name).Select(m => new
        {
            m.Id, m.Name, m.Role, m.Active,
            memberships = m.SquadMembership.OrderBy(x => x.Id).Select(x => new
            {
                squadName = x.Squad.Name, x.WeeklyHours,
                split = x.MemberLobAllocation.OrderBy(a => a.Id).Select(a => new { key = a.Lob.Code, a.WeeklyHours }).ToList(),
            }).ToList(),
            onLeave = m.Leave.Any(l => l.StartDate <= today && l.EndDate >= today),
        }).ToListAsync();
        var squads = await db.Squad.AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync();
        return Ok(new { members, squads, suggestedWeekly = s.DefaultDailyHours * SettingsService.ParseWorkingDays(s.WorkingDays).Length });
    }

    [HttpGet("members/{id}")]
    public async Task<IActionResult> Member(string id)
    {
        var me = await current.RequireViewAsync("members.view");
        var s = await settings.GetAsync();
        var cal = await settings.GetCalendarAsync();
        var today = Dates.TodayUtc();
        var m = await db.Member.AsNoTracking().Where(x => x.Id == id).Select(x => new
        {
            x.Id, x.Name, x.Role, x.Active, x.EmployeeCode, x.Company, x.Team, x.HiringDate, x.UpdatedAt,
            memberships = x.SquadMembership.OrderBy(ms => ms.Squad.Name).Select(ms => new
            {
                ms.Id, ms.SquadId, ms.WeeklyHours, squadName = ms.Squad.Name,
                lobs = ms.Squad.LineOfBusiness.OrderBy(l => l.Name).Select(l => new { l.Id, key = l.Code, l.Name }).ToList(),
                allocations = ms.MemberLobAllocation.Select(a => new { a.LobId, a.WeeklyHours }).ToList(),
            }).ToList(),
            leaves = x.Leave.OrderByDescending(l => l.StartDate).Select(l => new { l.Id, l.StartDate, l.EndDate, l.Note }).ToList(),
            user = x.User == null ? null : new { x.User.Id, x.User.Username, x.User.Active, role = x.User.Role.Name },
        }).FirstOrDefaultAsync() ?? throw new NotFoundException();
        var squads = await db.Squad.AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync();
        var weekStart = Dates.StartOfWeek(today, 0);
        var weeks = Enumerable.Range(0, 4).Select(i => weekStart.AddDays(i * 7)).ToList();
        var leaves = m.leaves.Select(l => new LeaveRange(l.StartDate, l.EndDate)).ToList();
        return Ok(new
        {
            member = new
            {
                m.Id, m.Name, m.Role, m.Active, m.EmployeeCode, m.Company, m.Team, hiringDate = m.HiringDate is null ? null : Dates.ToIso(m.HiringDate.Value), m.UpdatedAt,
                memberships = m.memberships.Select(ms => new
                {
                    ms.Id, ms.SquadId, ms.WeeklyHours, ms.squadName,
                    lobs = ms.lobs.Select(l => new { l.Id, l.key, l.Name, hours = ms.allocations.FirstOrDefault(a => a.LobId == l.Id)?.WeeklyHours }),
                    capacity = weeks.Select(w => m.Active ? Capacity.Between(w, w.AddDays(6), ms.WeeklyHours, cal, leaves) : (double?)null),
                }),
                leaves = m.leaves.Select(l => new
                {
                    l.Id, startDate = Dates.ToIso(l.StartDate), endDate = Dates.ToIso(l.EndDate), l.Note,
                    when = l.StartDate <= today && l.EndDate >= today ? "now" : l.EndDate < today ? "past" : "upcoming",
                }),
                user = me.Permissions.Contains("users.manage") ? m.user : null,
            },
            squads,
            weeks = weeks.Select(Dates.ToIso),
            today = Dates.ToIso(today),
            suggestedWeekly = s.DefaultDailyHours * SettingsService.ParseWorkingDays(s.WorkingDays).Length,
            canManageUsers = me.Permissions.Contains("users.manage"),
        });
    }

    public sealed record SquadHoursEntry(string? SquadId, JsonElement? WeeklyHours);
    public sealed record CreateMemberRequest(string? Name, string? Role, List<SquadHoursEntry>? Squads);

    /// <summary>A new member, in as many squads as ticked, each with its own hours per week.</summary>
    [HttpPost("members")]
    public async Task<IActionResult> CreateMember([FromBody] CreateMemberRequest body)
    {
        await current.RequirePermissionAsync("members.manage");
        var name = Check.Name(body.Name);
        var role = Check.Text(body.Role, 100, "Role is too long");
        var ticked = (body.Squads ?? []).Where(x => !string.IsNullOrEmpty(x.SquadId)).GroupBy(x => x.SquadId!).Select(g => g.First()).ToList();
        var squads = await db.Squad.Where(s => ticked.Select(t => t.SquadId).Contains(s.Id)).Select(s => new { s.Id, s.Name }).ToListAsync();
        if (squads.Count != ticked.Count) throw new UserException("One of the chosen squads no longer exists. Reload the page and try again.");
        var member = new Member { Name = name, Role = role, Active = true, EmployeeCode = "", Company = "", Team = "" };
        foreach (var t in ticked)
        {
            var squadName = squads.First(s => s.Id == t.SquadId).Name;
            if (t.WeeklyHours is null || (t.WeeklyHours.Value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(t.WeeklyHours.Value.GetString())))
                throw new UserException($"Enter the hours per week in {squadName}.");
            member.SquadMembership.Add(new SquadMembership { SquadId = t.SquadId!, WeeklyHours = Check.WeeklyHours(t.WeeklyHours, squadName) });
        }
        db.Member.Add(member);
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Member added.", id = member.Id });
    }

    public sealed record UpdateMemberRequest(string? Name, string? Role, bool? Active, string? EmployeeCode, string? Company, string? Team, string? HiringDate);

    [HttpPut("members/{id}")]
    public async Task<IActionResult> UpdateMember(string id, [FromBody] UpdateMemberRequest body)
    {
        await current.RequirePermissionAsync("members.manage");
        var m = await db.Member.FirstOrDefaultAsync(x => x.Id == id) ?? throw new UserException("This record no longer exists.");
        m.Name = Check.Name(body.Name);
        m.Role = Check.Text(body.Role, 100, "Role is too long");
        m.EmployeeCode = Check.Text(body.EmployeeCode, 30, "Employee code is too long");
        m.Company = Check.Text(body.Company, 100, "Company is too long");
        m.Team = Check.Text(body.Team, 100, "Team is too long");
        m.HiringDate = Check.OptionalDate(body.HiringDate);
        m.Active = body.Active ?? false;
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Saved." });
    }

    [HttpDelete("members/{id}")]
    public async Task<IActionResult> DeleteMember(string id)
    {
        await current.RequirePermissionAsync("members.manage");
        await DeleteMembersAsync([id]);
        return Ok(new { ok = true, redirect = "/members" });
    }

    public sealed record IdsRequest(List<string>? Ids);

    /// <summary>Delete the selected members: their tasks become unassigned; squad hours, leave, capacity and standup notes go with them.</summary>
    [HttpPost("members/delete")]
    public async Task<IActionResult> DeleteMembers([FromBody] IdsRequest body)
    {
        var me = await current.RequirePermissionAsync("members.manage");
        var ids = (body.Ids ?? []).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
        if (ids.Count == 0) throw new UserException("Tick at least one member first.");
        var found = await db.Member.Where(m => ids.Contains(m.Id)).Select(m => new { m.Id, m.Name }).ToListAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        await DeleteMembersAsync(found.Select(f => f.Id).ToList());
        audit.Add(AuditService.For(me, "BULK_DELETE", "Members", null, null, new { recordType = "Member", count = found.Count, members = found.Select(f => f.Name) }));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true, message = $"Deleted {found.Count} member{(found.Count == 1 ? "" : "s")}." });
    }

    private async Task DeleteMembersAsync(List<string> ids)
    {
        // A user account linked to the member keeps working, without the link.
        await db.User.Where(u => u.MemberId != null && ids.Contains(u.MemberId)).ExecuteUpdateAsync(u => u.SetProperty(x => x.MemberId, (string?)null));
        await db.Member.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync();
    }

    public sealed record MembershipRequest(string? SquadId, JsonElement? WeeklyHours);

    [HttpPost("members/{id}/memberships")]
    public async Task<IActionResult> SaveMembership(string id, [FromBody] MembershipRequest body)
    {
        await current.RequirePermissionAsync("members.manage");
        if (string.IsNullOrEmpty(body.SquadId)) throw new UserException("Please choose a squad");
        var hours = Check.WeeklyHours(body.WeeklyHours);
        var existing = await db.SquadMembership.Include(x => x.MemberLobAllocation).FirstOrDefaultAsync(x => x.MemberId == id && x.SquadId == body.SquadId);
        var reserved = existing?.MemberLobAllocation.Sum(a => a.WeeklyHours) ?? 0;
        if (hours + 1e-9 < reserved)
            throw new UserException($"{Fmt(reserved)} h/week are already reserved for lines of business in this squad. Reduce those hours first, or enter at least {Fmt(reserved)}.");
        if (existing is null) db.SquadMembership.Add(new SquadMembership { MemberId = id, SquadId = body.SquadId, WeeklyHours = hours });
        else existing.WeeklyHours = hours;
        await db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    private static string Fmt(double n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [HttpDelete("memberships/{membershipId}")]
    public async Task<IActionResult> RemoveMembership(string membershipId)
    {
        await current.RequirePermissionAsync("members.manage");
        await db.SquadMembership.Where(x => x.Id == membershipId).ExecuteDeleteAsync();
        return Ok(new { ok = true });
    }

    public sealed record SplitRequest(Dictionary<string, JsonElement?>? Hours);

    /// <summary>Reserve hours per week for lines of business inside one squad membership; empty or 0 removes a reservation.</summary>
    [HttpPut("memberships/{membershipId}/split")]
    public async Task<IActionResult> SaveSplit(string membershipId, [FromBody] SplitRequest body)
    {
        await current.RequirePermissionAsync("members.manage");
        var ms = await db.SquadMembership.Include(x => x.Squad).ThenInclude(s => s.LineOfBusiness).Include(x => x.MemberLobAllocation)
            .FirstOrDefaultAsync(x => x.Id == membershipId) ?? throw new UserException("This squad membership no longer exists.");
        var wanted = new List<(string LobId, double Hours)>();
        foreach (var lob in ms.Squad.LineOfBusiness)
        {
            if (body.Hours is null || !body.Hours.TryGetValue(lob.Id, out var raw)) continue;
            var h = Check.NumberOrNull(raw, "Hours per week must be a number");
            if (h is null) continue;
            if (h < 0) throw new UserException("Hours per week cannot be negative");
            if (h > 168) throw new UserException("Hours per week cannot exceed 168");
            if (h > 0) wanted.Add((lob.Id, h.Value));
        }
        var total = wanted.Sum(w => w.Hours);
        if (total > ms.WeeklyHours + 1e-9)
            throw new UserException($"The lines add up to {Fmt(total)} h/week, but the member has {Fmt(ms.WeeklyHours)} h/week in {ms.Squad.Name}. Lower the hours or raise the squad hours first.");
        foreach (var a in ms.MemberLobAllocation.Where(a => !wanted.Any(w => w.LobId == a.LobId)).ToList()) db.MemberLobAllocation.Remove(a);
        foreach (var w in wanted)
        {
            var a = ms.MemberLobAllocation.FirstOrDefault(x => x.LobId == w.LobId);
            if (a is null) db.MemberLobAllocation.Add(new MemberLobAllocation { MembershipId = ms.Id, LobId = w.LobId, WeeklyHours = w.Hours });
            else a.WeeklyHours = w.Hours;
        }
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Saved." });
    }

    public sealed record LeaveRequest(string? StartDate, string? EndDate, string? Note);

    [HttpPost("members/{id}/leave")]
    public async Task<IActionResult> AddLeave(string id, [FromBody] LeaveRequest body)
    {
        await current.RequirePermissionAsync("members.manage");
        var start = Check.Date(body.StartDate);
        var end = Check.Date(body.EndDate);
        if (end < start) throw new UserException("End date must be on or after the start date");
        db.Leave.Add(new Leave { MemberId = id, StartDate = start, EndDate = end, Note = Check.Text(body.Note) });
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Leave added." });
    }

    [HttpDelete("leave/{leaveId}")]
    public async Task<IActionResult> DeleteLeave(string leaveId)
    {
        await current.RequirePermissionAsync("members.manage");
        await db.Leave.Where(l => l.Id == leaveId).ExecuteDeleteAsync();
        return Ok(new { ok = true });
    }
}
