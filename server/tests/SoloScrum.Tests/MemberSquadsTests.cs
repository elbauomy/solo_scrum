using System.Text.Json;
using SoloScrum.Api.Infrastructure;
using Entry = SoloScrum.Api.Controllers.OrganizationController.SquadHoursEntry;

namespace SoloScrum.Tests;

/// <summary>Squads on the Add member form (the same cases as the previous version's tests).</summary>
public class MemberSquadsTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static string Names(string id) => id switch { "a" => "Sonata", "b" => "Beta", _ => id };

    [Fact]
    public void Reads_every_ticked_squad_with_its_own_hours()
    {
        var r = MemberSquads.Parse([new("a", J("\"24\"")), new("b", J("16.5"))], Names);
        Assert.Equal([("a", 24.0), ("b", 16.5)], r);
    }

    [Fact]
    public void Allows_no_squad_at_all() => Assert.Empty(MemberSquads.Parse([], Names));

    [Fact]
    public void A_squad_ticked_twice_counts_once()
    {
        var r = MemberSquads.Parse([new("a", J("8")), new("a", J("8"))], Names);
        Assert.Equal([("a", 8.0)], r);
    }

    [Theory]
    [InlineData("b", null, "Enter the hours per week in Beta.")]
    [InlineData("b", "\"  \"", "Enter the hours per week in Beta.")]
    [InlineData("a", "\"200\"", "Sonata: Hours per week cannot exceed 168.")]
    [InlineData("a", "-1", "Sonata: Hours per week cannot be negative.")]
    [InlineData("a", "\"abc\"", "Sonata: Hours per week must be a number.")]
    public void Names_the_squad_when_its_hours_are_missing_or_wrong(string squad, string? json, string message)
    {
        var e = Assert.Throws<UserException>(() => MemberSquads.Parse([new Entry(squad, json is null ? null : J(json))], Names));
        Assert.Equal(message, e.Message);
    }
}
