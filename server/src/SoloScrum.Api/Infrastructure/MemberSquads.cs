using System.Text.Json;
using SoloScrum.Api.Controllers;

namespace SoloScrum.Api.Infrastructure;

/// <summary>Reads the squads ticked on the "Add member" form, each with its own hours per week.</summary>
public static class MemberSquads
{
    /// <summary>
    /// Each ticked squad needs its hours (0 to 168); a squad ticked twice counts once. <paramref name="names"/> turns an id
    /// into the squad name for messages. Throws a <see cref="UserException"/> naming the squad when its hours are missing or wrong.
    /// </summary>
    public static List<(string SquadId, double WeeklyHours)> Parse(IEnumerable<OrganizationController.SquadHoursEntry> ticked, Func<string, string> names)
    {
        var rows = new List<(string, double)>();
        foreach (var t in ticked.Where(x => !string.IsNullOrEmpty(x.SquadId)).GroupBy(x => x.SquadId!).Select(g => g.First()))
        {
            var name = names(t.SquadId!);
            var v = t.WeeklyHours;
            if (v is null || v.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined || (v.Value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(v.Value.GetString())))
                throw new UserException($"Enter the hours per week in {name}.");
            rows.Add((t.SquadId!, Check.WeeklyHours(v, name)));
        }
        return rows;
    }
}
