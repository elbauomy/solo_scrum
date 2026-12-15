using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SoloScrum.Domain.Common;

namespace SoloScrum.Domain.Planning;

/// <summary>
/// Sprint planning sheet: reading the grid and planning the import. Pure logic, no database access.
///
/// The sheet layout (one tab, e.g. "Sprint 62"):
///   row 1      title ("Sonata - Release 6 - Sprint 62"), From / To dates, "10 Days"
///   header row "Team Member" then one column per member ("Dev (1)&lt;newline&gt;Anna")
///   capacity   availability %, Initial buffer hours, meetings, vacations (days), excuses, done-definition and special tasks, Final Buffer
///   stories    a numbered row with the story title, then one row per task type with hours in the member's column
/// </summary>
public static class SprintSheet
{
    // ------------------------------------------------------------------ CSV

    /// <summary>Parse CSV text (quoted fields, doubled quotes, line breaks inside quotes).</summary>
    public static string[][] ParseCsv(string input)
    {
        var text = input.StartsWith('﻿') ? input[1..] : input;
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString());
                rows.Add([.. row]);
                row.Clear();
                cell.Clear();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add([.. row]);
        }
        return [.. rows];
    }

    // ------------------------------------------------------------------ small helpers

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    public static string Norm(string s) => Spaces.Replace(s, " ").Trim().ToLowerInvariant();
    private static string Clean(string? s) => Spaces.Replace(s ?? "", " ").Trim();
    private static string CellAt(string[]? row, int col) => row != null && col >= 0 && col < row.Length ? row[col] ?? "" : "";
    private static string Js(double x) => Num.JsString(x);

    private static readonly Regex NumberRx = new(@"^(-?[0-9]+(?:\.[0-9]+)?)\s*%?$", RegexOptions.Compiled);

    /// <summary>"63.00", "7", "1,5", "100%" → number; text like "#REF!" → null.</summary>
    public static double? ParseNumber(string raw)
    {
        var s = raw.Trim().Replace(',', '.');
        if (s.Length == 0) return null;
        var m = NumberRx.Match(s);
        return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    private static string? ValidIso(int y, int m, int d)
    {
        if (m < 1 || m > 12 || d < 1 || y < 1 || y > 9999 || d > DateTime.DaysInMonth(y, m)) return null;
        return $"{y:D4}-{m:D2}-{d:D2}";
    }

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];
    private static readonly Regex IsoRx = new(@"^([0-9]{4})-([0-9]{1,2})-([0-9]{1,2})", RegexOptions.Compiled);
    private static readonly Regex SlashRx = new(@"^([0-9]{1,2})[/.-]([0-9]{1,2})[/.-]([0-9]{2,4})$", RegexOptions.Compiled);
    private static readonly Regex NamedRx = new(@"^([0-9]{1,2})\s+([A-Za-z]{3})[a-z]*\.?,?\s+([0-9]{4})$", RegexOptions.Compiled);

    /// <summary>
    /// Read one date. "2026-11-01", "11/1/2026" (month first, as in the ACT sheet), "1/11/2026" (day first when the
    /// first number is above 12) and "1 Nov 2026". Returns every reading that is a real date, preferred reading first.
    /// </summary>
    public static List<string> DateCandidates(string raw, string? hint = null)
    {
        var s = raw.Trim();
        if (s.Length == 0) return [];
        var m = IsoRx.Match(s);
        if (m.Success) return new[] { ValidIso(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) }.OfType<string>().ToList();
        m = SlashRx.Match(s);
        if (m.Success)
        {
            var a = int.Parse(m.Groups[1].Value);
            var b = int.Parse(m.Groups[2].Value);
            var y0 = int.Parse(m.Groups[3].Value);
            var y = y0 < 100 ? 2000 + y0 : y0;
            var monthFirst = ValidIso(y, a, b);
            var dayFirst = ValidIso(y, b, a);
            string?[] ordered = a > 12 ? [dayFirst] : b > 12 ? [monthFirst] : hint == "dmy" ? [dayFirst, monthFirst] : [monthFirst, dayFirst];
            return ordered.OfType<string>().Distinct().ToList();
        }
        m = NamedRx.Match(s);
        if (m.Success)
        {
            var mi = Array.IndexOf(Months, m.Groups[2].Value.ToLowerInvariant());
            var iso = mi >= 0 ? ValidIso(int.Parse(m.Groups[3].Value), mi + 1, int.Parse(m.Groups[1].Value)) : null;
            return iso != null ? [iso] : [];
        }
        return [];
    }

    private static readonly Regex HintRx = new(@"^([0-9]{1,2})[/.-]([0-9]{1,2})[/.-][0-9]{2,4}$", RegexOptions.Compiled);

    /// <summary>If a date like 25/12/2026 or 12/25/2026 shows which number is the day, the other dates in the sheet follow the same order.</summary>
    private static string? OrderHint(string raw)
    {
        var m = HintRx.Match(raw.Trim());
        if (!m.Success) return null;
        return int.Parse(m.Groups[1].Value) > 12 ? "dmy" : int.Parse(m.Groups[2].Value) > 12 ? "mdy" : null;
    }

    public sealed record DateRange(string From, string To);

    /// <summary>Choose the readings of From and To that make a sensible range (To not before From).</summary>
    public static DateRange? PickDateRange(string fromRaw, string toRaw, int? days)
    {
        var hint = OrderHint(fromRaw) ?? OrderHint(toRaw);
        var froms = DateCandidates(fromRaw, hint);
        var tos = DateCandidates(toRaw, hint);
        var pairs = new List<DateRange>();
        foreach (var f in froms) foreach (var t in tos) if (string.CompareOrdinal(t, f) >= 0) pairs.Add(new DateRange(f, t));
        if (pairs.Count == 0) return null;
        // Prefer the reading whose length best matches "N Days" (working days are fewer than calendar days, so allow a range).
        if (days is > 0 && pairs.Count > 1)
        {
            int Span(DateRange p) => (int)(Dates.Parse(p.To) - Dates.Parse(p.From)).TotalDays + 1;
            var fit = pairs.FirstOrDefault(p => Span(p) >= days && Span(p) <= days * 2);
            if (fit != null) return fit;
        }
        return pairs[0];
    }

    // ------------------------------------------------------------------ parsing the sheet

    public sealed record SheetMember(int Col, string Header, string Name, string Role);

    public sealed class SheetCapacity
    {
        public double AvailabilityPct { get; set; } = 100;
        public double InitialHours { get; set; }
        public double MeetingsHours { get; set; }
        public double VacationDays { get; set; }
        public double ExcuseHours { get; set; }
        public double OtherHours { get; set; }
        /// <summary>The sheet's own "Final Buffer" when it holds a number.</summary>
        public double? SheetFinal { get; set; }
    }

    public sealed record SheetTask(int Row, string TaskType, int Col, double Hours);

    public sealed record SheetStory(int Row, string Number, string Title, Dictionary<string, string> Attributes, List<SheetTask> Tasks);

    public sealed class ParsedSheet
    {
        public string Title { get; set; } = "";
        public string LobText { get; set; } = "";
        public string ReleaseText { get; set; } = "";
        public string SprintName { get; set; } = "";
        public string? From { get; set; }
        public string? To { get; set; }
        public int? Days { get; set; }
        public List<SheetMember> Members { get; } = [];
        public Dictionary<int, SheetCapacity> Capacity { get; set; } = [];
        public List<SheetStory> Stories { get; } = [];
        public List<string> Errors { get; } = [];
        public List<string> Warnings { get; } = [];
    }

    /// <summary>Is this grid a sprint planning sheet? (It has a "Team Member" header cell.)</summary>
    public static bool LooksLikePlanningSheet(string[][] grid) => grid.Any(r => r.Any(c => Norm(c ?? "") == "team member"));

    private static readonly Regex RoleRx = new(@"^((?:Dev|QC|QA|BA|UI|UX|PM|SM)\s*(?:\([0-9]+\))?)\s+(\S.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static (string Role, string Name) SplitMemberHeader(string raw)
    {
        var lines = Regex.Split(raw, @"\r?\n").Select(Clean).Where(x => x.Length > 0).ToList();
        if (lines.Count >= 2) return (lines[0], string.Join(" ", lines.Skip(1)));
        var single = lines.FirstOrDefault() ?? "";
        var m = RoleRx.Match(single);
        return m.Success ? (Clean(m.Groups[1].Value), Clean(m.Groups[2].Value)) : ("", single);
    }

    private static readonly Regex DaysRx = new(@"([0-9]+)\s*days?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TitleSplit = new(@"\s+-\s+", RegexOptions.Compiled);
    private static readonly Regex WholeNumber = new(@"^[0-9]+$", RegexOptions.Compiled);
    private static readonly Regex PctRx = new(@"^[0-9]+(\.[0-9]+)?\s*%$", RegexOptions.Compiled);
    private static readonly Regex FractionRx = new(@"^(0(\.[0-9]+)?|1(\.0+)?)$", RegexOptions.Compiled);

    public static ParsedSheet Parse(string[][] grid)
    {
        var o = new ParsedSheet();

        // ---- title row: ... title, From, <date>, To, <date>, "10 Days"
        var titleRowIdx = Array.FindIndex(grid, r => r.Any(c => Norm(c) == "from") && r.Any(c => Norm(c) == "to"));
        if (titleRowIdx < 0) o.Errors.Add("Could not find the title row with the sprint name and the From / To dates.");
        else
        {
            var r = grid[titleRowIdx];
            var fromCol = Array.FindIndex(r, c => Norm(c) == "from");
            var toCol = Array.FindIndex(r, c => Norm(c) == "to");
            var titleCell = r.Take(fromCol).Select(Clean).Where(x => x.Length > 0).LastOrDefault() ?? "";
            o.Title = titleCell;
            string FirstAfter(int col) => r.Skip(col + 1).Select(c => c.Trim()).FirstOrDefault(c => c.Length > 0) ?? "";
            var dm = r.Select(c => DaysRx.Match(c)).FirstOrDefault(m => m.Success);
            o.Days = dm != null ? int.Parse(dm.Groups[1].Value) : null;
            var range = PickDateRange(FirstAfter(fromCol), FirstAfter(toCol), o.Days);
            if (range != null) { o.From = range.From; o.To = range.To; }
            else o.Errors.Add($"The From / To dates could not be read (\"{FirstAfter(fromCol)}\" – \"{FirstAfter(toCol)}\").");
            var parts = TitleSplit.Split(titleCell).Select(Clean).Where(x => x.Length > 0).ToList();
            o.SprintName = parts.Count > 0 ? parts[^1] : "";
            if (parts.Count >= 3)
            {
                o.LobText = parts[0];
                o.ReleaseText = string.Join(" - ", parts.Skip(1).Take(parts.Count - 2));
            }
            else if (parts.Count == 2) o.LobText = parts[0];
            if (o.SprintName.Length == 0) o.Errors.Add("The sprint title is empty.");
        }

        // ---- member header row
        var hdrIdx = Array.FindIndex(grid, r => r.Any(c => Norm(c) == "team member"));
        if (hdrIdx < 0)
        {
            o.Errors.Add("Could not find the \"Team Member\" header row.");
            return o;
        }
        var hdr = grid[hdrIdx];
        var labelCol = Array.FindIndex(hdr, c => Norm(c) == "team member");
        var groupCol = labelCol - 1;
        var last = labelCol;
        for (var c = labelCol + 1; c < hdr.Length && Clean(hdr[c]).Length > 0; c++)
        {
            var (role, name) = SplitMemberHeader(hdr[c]);
            if (name.Length > 0) o.Members.Add(new SheetMember(c, Clean(Regex.Replace(hdr[c], @"\r?\n", " ")), name, role));
            last = c;
        }
        if (o.Members.Count == 0) o.Errors.Add("No team member columns were found next to the Team Member heading.");
        var attributeCols = new List<(int Col, string Label)>();
        var seenLabels = new HashSet<string>();
        for (var c = last + 1; c < hdr.Length; c++)
        {
            var label = Clean(hdr[c]);
            if (label.Length > 0 && seenLabels.Add(Norm(label))) attributeCols.Add((c, label));
        }

        // ---- first story row = first row whose group column is a whole number
        bool IsStoryRow(string[] r) => WholeNumber.IsMatch(Clean(CellAt(r, groupCol)));
        var firstStory = -1;
        for (var i = hdrIdx + 1; i < grid.Length; i++) if (IsStoryRow(grid[i])) { firstStory = i; break; }
        if (firstStory < 0) firstStory = grid.Length;

        // ---- capacity block between the header and the first story
        var memberCols = o.Members.Select(m => m.Col).ToList();
        List<double?> Numbers(string[] r) => memberCols.Select(c => ParseNumber(CellAt(r, c))).ToList();
        var caps = o.Members.ToDictionary(m => m.Col, _ => new SheetCapacity());

        var initialRow = -1;
        var finalRow = -1;
        for (var i = hdrIdx + 1; i < firstStory; i++)
        {
            var label = $"{Clean(CellAt(grid[i], groupCol))} {Clean(CellAt(grid[i], labelCol))}";
            if (Regex.IsMatch(label, @"initial\s+buffer", RegexOptions.IgnoreCase) && initialRow < 0) initialRow = i;
            if (Regex.IsMatch(label, @"final\s+buffer", RegexOptions.IgnoreCase)) finalRow = i;
        }
        // availability %: the row between the header and Initial buffer that holds percentages
        for (var i = hdrIdx + 1; i < (initialRow < 0 ? firstStory : initialRow); i++)
        {
            var raw = memberCols.Select(c => CellAt(grid[i], c).Trim()).ToList();
            var withPct = raw.Count(v => PctRx.IsMatch(v) || (FractionRx.IsMatch(v) && v != "0"));
            if (withPct >= (int)Math.Ceiling(memberCols.Count / 2.0))
            {
                for (var k = 0; k < o.Members.Count; k++)
                {
                    var v = ParseNumber(raw[k]);
                    if (v != null) caps[o.Members[k].Col].AvailabilityPct = raw[k].Contains('%') ? v.Value : v <= 1 ? v.Value * 100 : v.Value;
                }
                break;
            }
        }
        if (initialRow < 0) o.Errors.Add("Could not find the \"Initial buffer hours\" row.");
        else
        {
            var init = Numbers(grid[initialRow]);
            for (var k = 0; k < init.Count; k++) caps[o.Members[k].Col].InitialHours = init[k] ?? 0;
            var stop = finalRow > initialRow ? finalRow : firstStory;
            for (var i = initialRow + 1; i < stop; i++)
            {
                var label = Clean(CellAt(grid[i], labelCol));
                if (label.Length == 0) label = Clean(CellAt(grid[i], groupCol));
                if (label.Length == 0) continue;
                var vals = Numbers(grid[i]);
                var bad = memberCols.Where((c, k) => CellAt(grid[i], c).Trim() != "" && vals[k] == null).Any();
                if (bad) o.Warnings.Add($"Row {i + 1} ({label}) has values that are not numbers; they were counted as 0.");
                for (var k = 0; k < vals.Count; k++)
                {
                    var cap = caps[o.Members[k].Col];
                    var n = vals[k] ?? 0;
                    if (Regex.IsMatch(label, "vacation", RegexOptions.IgnoreCase)) cap.VacationDays += n;
                    else if (Regex.IsMatch(label, "excuse", RegexOptions.IgnoreCase)) cap.ExcuseHours += n;
                    else if (label.StartsWith("(-)") || Regex.IsMatch(label, "meeting|planning|retro|standup|review", RegexOptions.IgnoreCase)) cap.MeetingsHours += n;
                    else cap.OtherHours += n;
                }
            }
        }
        if (finalRow >= 0)
        {
            var fin = Numbers(grid[finalRow]);
            for (var k = 0; k < fin.Count; k++) caps[o.Members[k].Col].SheetFinal = fin[k];
        }
        o.Capacity = caps;

        // ---- stories
        SheetStory? cur = null;
        for (var i = firstStory; i < grid.Length; i++)
        {
            var r = grid[i];
            if (IsStoryRow(r))
            {
                var attributes = new Dictionary<string, string>();
                foreach (var a in attributeCols)
                {
                    var v = Clean(CellAt(r, a.Col));
                    if (v.Length > 0) attributes[a.Label] = v;
                }
                cur = new SheetStory(i + 1, Clean(CellAt(r, groupCol)), Clean(CellAt(r, labelCol)), attributes, []);
                o.Stories.Add(cur);
                continue;
            }
            if (cur is null) continue;
            var taskType = Clean(CellAt(r, labelCol));
            if (taskType.Length == 0) continue;
            foreach (var m in o.Members)
            {
                var raw = CellAt(r, m.Col).Trim();
                if (raw.Length == 0) continue;
                var hours = ParseNumber(raw);
                if (hours is null) o.Warnings.Add($"Row {i + 1}: \"{raw}\" under {m.Name} is not a number of hours and was ignored.");
                else if (hours > 0) cur.Tasks.Add(new SheetTask(i + 1, taskType, m.Col, hours.Value));
            }
        }
        if (o.Stories.Count == 0) o.Errors.Add("No story rows were found. Each story starts with a number in the first column.");
        return o;
    }

    // ------------------------------------------------------------------ planning the import

    public sealed record PlanLob(string Id, string Name, string Key, string SquadId, string SquadName);
    public sealed record PlanMember(string Id, string Name, string Role, bool Active, IReadOnlyCollection<string> SquadIds);
    public sealed record PlanItem(string Id, string Type, string Title, string Status, string? SprintId, string? ParentId, string? AssigneeId, double? EstimateHours, double Rank);
    public sealed record PlanRelease(string Id, string LobId, string Name);
    public sealed record PlanSprint(string Id, string LobId, string Name, string State, string? ReleaseId);

    public sealed class PlanContext
    {
        public List<PlanLob> Lobs { get; init; } = [];
        /// <summary>LOB chosen in the form; wins over the sheet title.</summary>
        public string? LobOverrideId { get; init; }
        public List<PlanMember> Members { get; init; } = [];
        public List<PlanRelease> Releases { get; init; } = [];
        public List<PlanSprint> Sprints { get; init; } = [];
        /// <summary>Stories, bugs and tasks of the chosen line of business.</summary>
        public List<PlanItem> Items { get; init; } = [];
        public int WorkingDaysPerWeek { get; init; } = 5;
        /// <summary>Working days between From and To according to Settings.</summary>
        public int CalendarDays { get; init; }
    }

    /// <summary>An existing record (ExistingId) or one created by the import (NewIndex into the new list).</summary>
    public sealed record Ref(string? ExistingId, int? NewIndex)
    {
        public static Ref Existing(string id) => new(id, null);
        public static Ref New(int i) => new(null, i);
    }

    public sealed record SprintOp(string? ExistingId, string Name, string StartDate, string EndDate, string? ReleaseId);
    public sealed record NewMemberOp(string Name, string Role);
    public sealed record MembershipOp(Ref Member, double WeeklyHours);
    public sealed record PlanOp(Ref Member, double AvailabilityPct, double InitialHours, double MeetingsHours, double VacationHours, double ExcuseHours, double OtherHours, double CapacityHours);
    public sealed record NewStoryOp(string Title, string Description);
    public sealed record NewTaskOp(Ref Story, string Title, Ref Member, double Hours);
    public sealed record UpdateTaskOp(string Id, double Hours, double? OldHours);

    public sealed record ImportOps(
        string LobId, string SquadId, SprintOp Sprint, List<NewMemberOp> NewMembers, List<MembershipOp> Memberships, List<PlanOp> Plans,
        List<NewStoryOp> NewStories, List<string> MoveStories, List<NewTaskOp> NewTasks, List<UpdateTaskOp> UpdateTasks);

    public sealed record PreviewMember(string Header, string Name, string Role, string Status, double Capacity, double InitialHours, double MeetingsHours, double VacationHours, double OtherHours, double Assigned, double Remaining);
    public sealed record PreviewTask(string Type, string Member, double Hours, string Action);
    public sealed record PreviewStory(string Number, string Title, bool IsNew, double Hours, string Note, List<PreviewTask> Tasks);
    public sealed record PreviewSprint(string Name, string LobName, string LobKey, string SquadName, string From, string To, int? Days, int CalendarDays, bool Exists, string? ReleaseName);
    public sealed record PreviewTotals(int Stories, int NewStories, int Tasks, int NewTasks, int UpdatedTasks, double Hours, int NewMembers, int AddedToSquad);
    public sealed record Preview(PreviewSprint Sprint, List<PreviewMember> Members, List<PreviewStory> Stories, List<string> Skipped, PreviewTotals Totals, List<string> Warnings, List<string> Errors);

    public sealed record PlanResult(Preview? Preview, ImportOps? Ops, List<string> Errors, List<string> Warnings);

    public static (PlanLob? Lob, string? Error) ResolveLob(ParsedSheet parsed, IReadOnlyList<PlanLob> lobs, string? overrideId)
    {
        if (!string.IsNullOrEmpty(overrideId))
        {
            var l = lobs.FirstOrDefault(x => x.Id == overrideId);
            return l != null ? (l, null) : (null, "The chosen line of business no longer exists.");
        }
        var t = Norm(parsed.LobText);
        if (t.Length == 0) return (null, "The sheet title does not name a line of business. Choose one in the form.");
        var exact = lobs.Where(l => Norm(l.Name) == t || Norm(l.Key) == t).ToList();
        if (exact.Count == 1) return (exact[0], null);
        var loose = lobs.Where(l => Norm(l.Name).StartsWith(t) || t.StartsWith(Norm(l.Name))).ToList();
        if (loose.Count == 1) return (loose[0], null);
        return (null, $"No single line of business matches \"{parsed.LobText}\". Choose one in the form.");
    }

    private static string FirstWord(string role) => Regex.Split(Norm(role), @"[\s(]")[0];

    public static PlanResult Plan(ParsedSheet parsed, PlanContext ctx)
    {
        var errors = new List<string>(parsed.Errors);
        var warnings = new List<string>(parsed.Warnings);
        var (lob, lobError) = ResolveLob(parsed, ctx.Lobs, ctx.LobOverrideId);
        if (lobError != null) errors.Add(lobError);
        if (lob is null || parsed.From is null || parsed.To is null || errors.Count > 0) return new PlanResult(null, null, errors, warnings);

        // ---- sprint
        var sprint = ctx.Sprints.FirstOrDefault(s => s.LobId == lob.Id && Norm(s.Name) == Norm(parsed.SprintName));
        if (sprint?.State == "CLOSED") errors.Add($"{parsed.SprintName} is already closed, so it cannot be changed.");
        PlanRelease? release = null;
        if (parsed.ReleaseText.Length > 0)
        {
            var rt = Norm(parsed.ReleaseText);
            var rel = ctx.Releases.Where(r => r.LobId == lob.Id && (Norm(r.Name) == rt || Norm(r.Name).Contains(rt))).ToList();
            if (rel.Count >= 1) release = rel.FirstOrDefault(r => Norm(r.Name) == rt) ?? rel[0];
            else warnings.Add($"Release \"{parsed.ReleaseText}\" was not found for {lob.Name}. The sprint is not attached to a release; create it on the Releases page and add the sprint there.");
        }
        if (parsed.Days is > 0 && ctx.CalendarDays != parsed.Days)
            warnings.Add($"The sheet says {parsed.Days} days, but Settings (working days and holidays) give {ctx.CalendarDays} working days between {parsed.From} and {parsed.To}. Capacity comes from the sheet either way; check Settings if this is not expected.");

        // ---- members
        var newMembers = new List<NewMemberOp>();
        var memberRef = new Dictionary<int, Ref>();
        var used = new HashSet<string>();
        var previewMembers = new List<PreviewMember>();
        var memberships = new List<MembershipOp>();
        var plans = new List<PlanOp>();
        var days = parsed.Days ?? ctx.CalendarDays;
        var assignedByCol = new Dictionary<int, double>();
        foreach (var s in parsed.Stories) foreach (var t in s.Tasks) assignedByCol[t.Col] = assignedByCol.GetValueOrDefault(t.Col) + t.Hours;

        foreach (var m in parsed.Members)
        {
            var cap = parsed.Capacity[m.Col];
            var candidates = ctx.Members.Where(x => Norm(x.Name) == Norm(m.Name) && !used.Contains(x.Id)).ToList();
            PlanMember? match = null;
            var ambiguous = false;
            if (candidates.Count == 1) match = candidates[0];
            else if (candidates.Count > 1)
            {
                var byRole = candidates.Where(x => m.Role.Length > 0 && Norm(x.Role) == Norm(m.Role)).ToList();
                var byKind = candidates.Where(x => m.Role.Length > 0 && FirstWord(x.Role) == FirstWord(m.Role)).ToList();
                match = byRole.Count == 1 ? byRole[0] : byKind.Count == 1 ? byKind[0] : null;
                if (match is null)
                {
                    ambiguous = true;
                    errors.Add($"More than one member is named \"{m.Name}\". Give them different roles (for example \"{(m.Role.Length > 0 ? m.Role : "Dev (1)")}\") on the Members page so the sheet columns can be told apart.");
                }
            }

            var dayHours = days > 0 && cap.AvailabilityPct > 0 ? cap.InitialHours / (cap.AvailabilityPct / 100) / days : 7;
            var vacationHours = Num.Round2(cap.VacationDays * dayHours);
            var computed = Num.Round2(cap.InitialHours - cap.MeetingsHours - vacationHours - cap.ExcuseHours - cap.OtherHours);
            var capacity = computed;
            if (cap.SheetFinal is { } sf && Math.Abs(sf - computed) > 0.5)
            {
                warnings.Add($"{m.Name}: the sheet's Final Buffer ({Js(sf)}h) differs from its own rows ({Js(computed)}h). The sheet's value is used.");
                capacity = sf;
            }
            else if (cap.SheetFinal is { } sf2) capacity = sf2;
            capacity = Math.Max(0, capacity);

            string status;
            Ref? r = null;
            double WeeklyHours() { var w = Num.Round2(cap.InitialHours / Math.Max(1, days) * ctx.WorkingDaysPerWeek); return w == 0 || double.IsNaN(w) ? 40 : w; }
            if (ambiguous) status = "ambiguous";
            else if (match != null)
            {
                used.Add(match.Id);
                r = Ref.Existing(match.Id);
                if (!match.Active) warnings.Add($"{match.Name} is inactive in the system. Reactivate them on the Members page so their tasks are scheduled.");
                if (match.SquadIds.Contains(lob.SquadId)) status = "matched";
                else
                {
                    status = "added-to-squad";
                    memberships.Add(new MembershipOp(r, WeeklyHours()));
                }
            }
            else
            {
                status = "new";
                r = Ref.New(newMembers.Count);
                newMembers.Add(new NewMemberOp(m.Name, m.Role));
                memberships.Add(new MembershipOp(r, WeeklyHours()));
            }
            if (r != null)
            {
                memberRef[m.Col] = r;
                plans.Add(new PlanOp(r, cap.AvailabilityPct, cap.InitialHours, cap.MeetingsHours, vacationHours, cap.ExcuseHours, cap.OtherHours, capacity));
            }
            var assigned = assignedByCol.GetValueOrDefault(m.Col);
            previewMembers.Add(new PreviewMember(m.Header, m.Name, m.Role, status, capacity, cap.InitialHours, cap.MeetingsHours, vacationHours,
                Num.Round2(cap.OtherHours + cap.ExcuseHours), Num.Round2(assigned), Num.Round2(capacity - assigned)));
            if (assigned > capacity + 0.01)
                warnings.Add($"{m.Name} is assigned {Js(Num.Round2(assigned))}h but has only {Js(capacity)}h available ({Js(Num.Round2(assigned - capacity))}h over).");
        }

        // ---- stories and tasks
        var stories = ctx.Items.Where(i => i.Type is "STORY" or "BUG").ToList();
        List<PlanItem> TasksOf(string id) => ctx.Items.Where(i => i.Type == "TASK" && i.ParentId == id).ToList();
        var newStories = new List<NewStoryOp>();
        var moveStories = new List<string>();
        var newTasks = new List<NewTaskOp>();
        var updateTasks = new List<UpdateTaskOp>();
        var previewStories = new List<PreviewStory>();
        var skipped = new List<string>();
        var seenTitles = new Dictionary<string, Ref>();
        var sprintId = sprint?.Id;
        double totalHours = 0;
        var taskCount = 0;

        foreach (var s in parsed.Stories)
        {
            if (s.Title.Length == 0)
            {
                if (s.Tasks.Count > 0) warnings.Add($"Row {s.Row}: story {s.Number} has hours but no title, so it was skipped.");
                continue;
            }
            if (s.Tasks.Count == 0) { skipped.Add(s.Title); continue; }
            var key = Norm(s.Title);
            var r = seenTitles.GetValueOrDefault(key);
            var isNew = false;
            var note = "";
            PlanItem? existing = null;
            if (r is null)
            {
                existing = stories.Where(i => Norm(i.Title) == key)
                    .OrderByDescending(i => sprintId != null && i.SprintId == sprintId)
                    .ThenBy(i => i.Status == "DONE")
                    .FirstOrDefault();
                if (existing?.Status == "DONE")
                {
                    warnings.Add($"\"{s.Title}\" already exists and is Done, so it was skipped.");
                    continue;
                }
                if (existing != null)
                {
                    r = Ref.Existing(existing.Id);
                    if (sprintId is null || existing.SprintId != sprintId)
                    {
                        moveStories.Add(existing.Id);
                        note = existing.SprintId != null ? "moves into this sprint" : "taken from the backlog";
                    }
                    else note = "already in this sprint";
                }
                else
                {
                    r = Ref.New(newStories.Count);
                    isNew = true;
                    newStories.Add(new NewStoryOp(s.Title, string.Join("\n", s.Attributes.Select(a => $"{a.Key}: {a.Value}"))));
                    note = "new story";
                }
                seenTitles[key] = r;
            }
            else warnings.Add($"The story \"{s.Title}\" appears twice in the sheet; its tasks were merged.");

            var known = existing != null ? TasksOf(existing.Id) : r.ExistingId != null ? TasksOf(r.ExistingId) : [];
            var pt = new List<PreviewTask>();
            double sh = 0;
            foreach (var t in s.Tasks)
            {
                if (!memberRef.TryGetValue(t.Col, out var mref)) continue; // ambiguous member; an error is already recorded
                var memberName = parsed.Members.FirstOrDefault(m => m.Col == t.Col)?.Name ?? "";
                var memberId = mref.ExistingId;
                var match = memberId != null ? known.FirstOrDefault(k => Norm(k.Title) == Norm(t.TaskType) && k.AssigneeId == memberId) : null;
                sh += t.Hours;
                taskCount++;
                if (match != null)
                {
                    if (match.Status == "DONE")
                    {
                        warnings.Add($"{t.TaskType} for \"{s.Title}\" ({memberName}) is already Done, so its hours were left alone.");
                        pt.Add(new PreviewTask(t.TaskType, memberName, t.Hours, "same"));
                    }
                    else if (match.EstimateHours != t.Hours)
                    {
                        updateTasks.Add(new UpdateTaskOp(match.Id, t.Hours, match.EstimateHours));
                        pt.Add(new PreviewTask(t.TaskType, memberName, t.Hours, "update"));
                    }
                    else pt.Add(new PreviewTask(t.TaskType, memberName, t.Hours, "same"));
                }
                else
                {
                    newTasks.Add(new NewTaskOp(r, t.TaskType, mref, t.Hours));
                    pt.Add(new PreviewTask(t.TaskType, memberName, t.Hours, "new"));
                }
            }
            totalHours += sh;
            previewStories.Add(new PreviewStory(s.Number, s.Title, isNew, Num.Round2(sh), note, pt));
        }
        if (previewStories.Count == 0 && errors.Count == 0) warnings.Add("No story in the sheet has any hours, so there is nothing to import.");

        var preview = new Preview(
            new PreviewSprint(parsed.SprintName, lob.Name, lob.Key, lob.SquadName, parsed.From, parsed.To, parsed.Days, ctx.CalendarDays, sprint != null, release?.Name),
            previewMembers, previewStories, skipped,
            new PreviewTotals(previewStories.Count, newStories.Count, taskCount, newTasks.Count, updateTasks.Count, Num.Round2(totalHours), newMembers.Count, memberships.Count - newMembers.Count),
            warnings, errors);
        if (errors.Count > 0) return new PlanResult(preview, null, errors, warnings);
        var ops = new ImportOps(lob.Id, lob.SquadId,
            new SprintOp(sprint?.Id, parsed.SprintName, parsed.From, parsed.To, release?.Id ?? sprint?.ReleaseId),
            newMembers, memberships, plans, newStories, moveStories, newTasks, updateTasks);
        return new PlanResult(preview, ops, errors, warnings);
    }
}
