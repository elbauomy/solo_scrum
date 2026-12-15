using System.Text.Json.Nodes;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Security;

namespace SoloScrum.Tests;

public class PasswordTests
{
    [Fact]
    public void Hashes_with_a_salt_and_verifies()
    {
        var a = Passwords.Hash("correct horse battery");
        var b = Passwords.Hash("correct horse battery");
        Assert.NotEqual(a, b);
        Assert.StartsWith("scrypt$16384$8$1$", a);
        Assert.True(Passwords.Verify("correct horse battery", a));
        Assert.False(Passwords.Verify("correct horse batterY", a));
    }

    [Fact]
    public void Accepts_a_hash_made_by_the_previous_version()
    {
        // Made with Node's crypto.scryptSync, exactly as the Next.js version stores passwords.
        const string legacy = "scrypt$16384$8$1$Wo5ipLvtyqAit0nq8EkJBw==$0BXGVRsT1lyn8O7hjoeWGmpMy68kkAnBlH5RGt2TkgM=";
        Assert.True(Passwords.Verify("Secret-2026", legacy));
        Assert.False(Passwords.Verify("secret-2026", legacy));
    }

    [Fact]
    public void Never_accepts_a_missing_or_broken_hash()
    {
        Assert.False(Passwords.Verify("anything", null));
        Assert.False(Passwords.Verify("anything", ""));
        Assert.False(Passwords.Verify("anything", "plain-text"));
        Assert.False(Passwords.Verify("", "scrypt$1$1$1$x$y"));
    }

    [Fact]
    public void Temporary_passwords_pass_the_rules()
    {
        var seen = new HashSet<string>();
        for (var i = 0; i < 50; i++)
        {
            var p = Passwords.GenerateTemporary();
            Assert.Matches("^[a-zA-Z2-9]{14}$", p);
            Assert.DoesNotMatch("[01lIoO]", p);
            Assert.Null(SignInSecurity.PasswordProblem(p, 8));
            Assert.Null(SignInSecurity.PasswordProblem(Passwords.GenerateTemporary(20), 20));
            seen.Add(p);
        }
        Assert.Equal(50, seen.Count);
    }

    [Fact]
    public void User_names_are_compared_without_case_and_extra_spaces()
    {
        Assert.Equal("khaled elbauomy", Credentials.NormalizeName("  Khaled   ElBauomy "));
        Assert.Equal("Khaled Elbauomy", Credentials.DisplayName("khaled  elbauomy"));
        var accounts = Credentials.FromEnvironment(k => k == "APP_PASSWORD" ? "x1" : null);
        Assert.Equal(("khaled elbauomy", "admin", "x1"), (accounts[0].Username, accounts[0].Role, accounts[0].Password));
        Assert.Equal("remoon milad", accounts[1].Username);
    }
}

public class SignInSecurityTests
{
    private static readonly SignInSecurity.Settings S = SignInSecurity.Defaults;
    private static readonly DateTime Now = new(2026, 11, 27, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Password_rule_needs_length_letter_and_number()
    {
        Assert.Contains("at least 8 characters", SignInSecurity.PasswordProblem("abc12", 8));
        Assert.Contains("number", SignInSecurity.PasswordProblem("abcdefgh", 8));
        Assert.Contains("letter", SignInSecurity.PasswordProblem("12345678", 8));
        Assert.Null(SignInSecurity.PasswordProblem("sprint62go", 8));
        Assert.Contains("at least 10", SignInSecurity.PasswordProblem("sprint62", 10));
        Assert.Contains("at most 200", SignInSecurity.PasswordProblem(string.Concat(Enumerable.Repeat("a1", 101)), 8));
        Assert.Equal("At least 8 characters, with letters and numbers.", SignInSecurity.PasswordRuleText(8));
    }

    [Fact]
    public void Counts_wrong_passwords_and_locks_then_restarts_the_count()
    {
        var state = SignInSecurity.Cleared;
        for (var i = 1; i < S.MaxFailedSignIns; i++)
        {
            var r = SignInSecurity.AfterFailedSignIn(state, S, Now);
            Assert.False(r.LockedNow);
            Assert.Equal(i, r.State.FailedSignIns);
            state = r.State;
        }
        var locked = SignInSecurity.AfterFailedSignIn(state, S, Now);
        Assert.True(locked.LockedNow);
        Assert.Equal(0, locked.State.FailedSignIns);
        Assert.Equal(new DateTime(2026, 11, 27, 10, 15, 0, DateTimeKind.Utc), locked.State.LockedUntil);
    }

    [Fact]
    public void Stays_locked_until_the_time_passes()
    {
        var until = new DateTime(2026, 11, 27, 10, 15, 0, DateTimeKind.Utc);
        Assert.True(SignInSecurity.IsLocked(until, until.AddSeconds(-1)));
        Assert.False(SignInSecurity.IsLocked(until, until));
        Assert.False(SignInSecurity.IsLocked(null, Now));
        Assert.Equal(
            "Sign-in failed. Check your user name and password. After 3 failed attempts the account is locked for 30 minutes.",
            SignInSecurity.SignInFailedMessage(new(8, 3, 30, 120)));
    }

    [Fact]
    public void Idle_timeout()
    {
        var t = new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);
        Assert.False(SignInSecurity.IsIdleExpired(t.AddMinutes(-120), t, 120));
        Assert.True(SignInSecurity.IsIdleExpired(t.AddMinutes(-120).AddSeconds(-1), t, 120));
        Assert.True(SignInSecurity.IsIdleExpired(t.AddMinutes(-16), t, 15));
        Assert.False(SignInSecurity.IsIdleExpired(t.AddSeconds(-1), t, 15));
        Assert.False(SignInSecurity.IsIdleExpired(null, t, 15));
        Assert.Equal("Your session ended after 120 minutes without activity.", SignInSecurity.IdleEndedMessage(120));
    }

    [Fact]
    public void Settings_accept_the_edges_and_refuse_outside_values()
    {
        Dictionary<string, string?> V(int a, int b, int c, string d) =>
            new() { ["minPasswordLength"] = a.ToString(), ["maxFailedSignIns"] = b.ToString(), ["lockMinutes"] = c.ToString(), ["idleMinutes"] = d };
        Assert.Null(SignInSecurity.Validate(V(8, 5, 15, "120"), out var p));
        Assert.Equal(SignInSecurity.Defaults, p);
        Assert.Null(SignInSecurity.Validate(V(64, 10, 1440, "720"), out _));
        Assert.Null(SignInSecurity.Validate(V(8, 3, 5, "15"), out _));
        foreach (var bad in new[] { V(7, 5, 15, "120"), V(65, 5, 15, "120"), V(8, 2, 15, "120"), V(8, 11, 15, "120"), V(8, 5, 4, "120"), V(8, 5, 1441, "120"), V(8, 5, 15, "14"), V(8, 5, 15, "721"), V(8, 5, 15, "30.5") })
            Assert.NotNull(SignInSecurity.Validate(bad, out _));
    }
}

public class PermissionTests
{
    [Fact]
    public void Every_key_is_unique_and_belongs_to_its_group()
    {
        Assert.Equal(Permissions.All.Count, Permissions.All.Distinct().Count());
        foreach (var g in Permissions.Groups) foreach (var p in g.Items) Assert.StartsWith(g.Key + ".", p.Key);
    }

    [Fact]
    public void Any_permission_brings_its_view_and_unknown_keys_are_dropped()
    {
        Assert.Equal(["sprints.view", "sprints.run", "board.view", "board.move"], Permissions.Normalize(["sprints.run", "nonsense.x", "board.move"]));
        Assert.Equal(["users.manage"], Permissions.Normalize(["users.manage"]));
        Assert.Equal(["data.backup"], Permissions.Normalize(["data.backup"]));
    }

    [Fact]
    public void Viewer_sees_every_page_and_changes_nothing()
    {
        foreach (var k in Permissions.ViewerPermissions) Assert.True(k.EndsWith(".view") || k is "reports.export" or "data.backup");
        Assert.DoesNotContain("users.manage", Permissions.ViewerPermissions);
        Assert.DoesNotContain("audit.view", Permissions.ViewerPermissions);
        Assert.Contains("utilization.view", Permissions.ViewerPermissions);
    }

    [Fact]
    public void Sends_people_to_the_first_page_they_may_open()
    {
        Assert.Equal("/", Permissions.FirstAllowedPath(new HashSet<string>(Permissions.All)));
        Assert.Equal("/board", Permissions.FirstAllowedPath(new HashSet<string> { "board.view", "standup.view" }));
        Assert.Equal("/profile", Permissions.FirstAllowedPath(new HashSet<string>()));
        Assert.Equal("/board", Permissions.FirstAllowedPath(new HashSet<string> { "releases.view", "board.view" }));
    }

    [Fact]
    public void Releases_are_hidden_but_kept()
    {
        Assert.DoesNotContain(Permissions.Pages, p => p.Path == "/releases");
        Assert.DoesNotContain(Permissions.VisibleGroups, g => g.Key == "releases");
        Assert.True(Permissions.IsHidden("releases.manage"));
        Assert.False(Permissions.IsHidden("sprints.manage"));
        Assert.Equal(["releases.view", "releases.manage"], Permissions.Normalize(["releases.manage"]));
    }

    [Fact]
    public void Which_menu_page_a_path_belongs_to()
    {
        Assert.Equal("/", Permissions.PageFor("/")?.Path);
        Assert.Equal("/sprints", Permissions.PageFor("/sprints/abc")?.Path);
        Assert.Equal(["users.manage"], Permissions.PageFor("/users/u1")!.AnyOf);
        Assert.Null(Permissions.PageFor("/profile"));
        Assert.Null(Permissions.PageFor("/items/x"));
        Assert.Null(Permissions.PageFor("/squadsx"));
    }
}

public class AuditEntryTests
{
    [Fact]
    public void Has_the_25_action_codes_and_builds_rows()
    {
        Assert.Equal(25, AuditEntry.Actions.Count);
        var row = AuditEntry.Build(new("USER_UPDATED", "u1", "Khaled Elbauomy", RecordType: "User", RecordId: "x", RecordName: "Remoon", Details: new { a = 1 }, Ip: "10.0.0.1"));
        Assert.Equal(("USER_UPDATED", "u1", "User", "10.0.0.1"), (row.Action, row.UserId, row.RecordType, row.Ip));
        Assert.Equal("{\"a\":1}", row.Details);
        Assert.Throws<ArgumentException>(() => AuditEntry.Build(new("NOPE")));
    }

    [Fact]
    public void Never_stores_a_secret_at_any_depth()
    {
        var row = AuditEntry.Build(new("USER_UPDATED", Details: new
        {
            before = new { password = "old-pass-1", passwordHash = "scrypt$abc", displayName = "A" },
            after = new { newPassword = "Secret-2026", displayName = "B", nested = new[] { new { sessionToken = "jwt", clientSecret = "s", apiKey = "k", note = "ok" } } },
            Authorization = "Bearer x",
        }));
        foreach (var secret in new[] { "old-pass-1", "scrypt$abc", "Secret-2026", "jwt", "Bearer x", "\"s\"", "\"k\"" }) Assert.DoesNotContain(secret, row.Details);
        var d = JsonNode.Parse(row.Details!)!;
        Assert.Equal(AuditEntry.Redacted, d["before"]!["password"]!.GetValue<string>());
        Assert.Equal("B", d["after"]!["displayName"]!.GetValue<string>());
        Assert.Equal("ok", d["after"]!["nested"]![0]!["note"]!.GetValue<string>());
    }

    [Fact]
    public void Keeps_the_typed_user_name_cut_to_100()
    {
        var row = AuditEntry.Build(new("SIGN_IN_FAILED", TypedUsername: new string('x', 150)));
        Assert.Null(row.UserId);
        Assert.Equal(100, row.TypedUsername!.Length);
    }

    [Fact]
    public void Lists_only_changed_fields_and_reads_the_client_address()
    {
        var diff = AuditEntry.ChangedFields(new Dictionary<string, object?> { ["a"] = 1, ["b"] = "x" }, new Dictionary<string, object?> { ["a"] = 1, ["b"] = "y" });
        Assert.Equal("{\"before\":{\"b\":\"x\"},\"after\":{\"b\":\"y\"}}", System.Text.Json.JsonSerializer.Serialize(diff));
        Assert.Null(AuditEntry.ChangedFields(new Dictionary<string, object?> { ["a"] = 1 }, new Dictionary<string, object?> { ["a"] = 1 }));
        Assert.Equal("41.33.1.2", AuditEntry.ClientIp(n => n == "x-forwarded-for" ? "41.33.1.2, 10.0.0.5" : null));
        Assert.Equal("10.1.1.1", AuditEntry.ClientIp(n => n == "x-real-ip" ? "10.1.1.1" : null));
        Assert.Null(AuditEntry.ClientIp(_ => null));
    }

    [Fact]
    public void Cairo_dates_in_winter_and_summer()
    {
        Assert.Equal("2026-11-26", Dates.CairoDate(new DateTime(2026, 11, 25, 22, 30, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 11, 25, 22, 0, 0, DateTimeKind.Utc), Dates.CairoDayStart("2026-11-26"));
        Assert.Equal(new DateTime(2026, 7, 14, 21, 0, 0, DateTimeKind.Utc), Dates.CairoDayStart("2026-07-15"));
        Assert.Equal("26 Nov 2026, 12:05", Dates.FormatCairo(new DateTime(2026, 11, 26, 10, 5, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Defaults_to_the_last_7_days_and_ignores_invalid_filters()
    {
        var now = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var q = AuditEntry.BuildQuery(null, null, null, null, null, now);
        Assert.Equal(("2026-11-20", "2026-11-26", 1), (q.From, q.To, q.Page));
        Assert.Equal(new DateTime(2026, 11, 19, 22, 0, 0, DateTimeKind.Utc), q.Start);
        Assert.Equal(new DateTime(2026, 11, 26, 22, 0, 0, DateTimeKind.Utc), q.End);
        var f = AuditEntry.BuildQuery("2026-11-01", "2026-11-02", "u1", "SIGN_IN_FAILED", "3", now);
        Assert.Equal(("u1", "SIGN_IN_FAILED", 3), (f.UserId, f.Action, f.Page));
        Assert.Equal(new DateTime(2026, 10, 31, 22, 0, 0, DateTimeKind.Utc), f.Start);
        var bad = AuditEntry.BuildQuery("yesterday", null, null, "DROP TABLE", "-4", now);
        Assert.Equal(("2026-11-20", (string?)null, 1), (bad.From, bad.Action, bad.Page));
    }
}
