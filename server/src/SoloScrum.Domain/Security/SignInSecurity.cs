namespace SoloScrum.Domain.Security;

/// <summary>Sign-in protection rules (BR-58): password rule, lockout, idle timeout.</summary>
public static class SignInSecurity
{
    public sealed record Settings(int MinPasswordLength, int MaxFailedSignIns, int LockMinutes, int IdleMinutes);

    public static readonly Settings Defaults = new(8, 5, 15, 120);

    public sealed record Limit(int Min, int Max, string Label);

    public static readonly IReadOnlyDictionary<string, Limit> Limits = new Dictionary<string, Limit>
    {
        ["minPasswordLength"] = new(8, 64, "Minimum password length"),
        ["maxFailedSignIns"] = new(3, 10, "Failed sign-ins before the account locks"),
        ["lockMinutes"] = new(5, 1440, "Lock duration (minutes)"),
        ["idleMinutes"] = new(15, 720, "End session after this many minutes without activity"),
    };

    /// <summary>A message for the first value outside its range, or null when all are fine.</summary>
    public static string? Validate(IReadOnlyDictionary<string, string?> values, out Settings? parsed)
    {
        parsed = null;
        var result = new Dictionary<string, int>();
        foreach (var (key, limit) in Limits)
        {
            var raw = values.TryGetValue(key, out var v) ? v?.Trim() : null;
            if (string.IsNullOrEmpty(raw) || !double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
                return $"{limit.Label}: enter a number";
            if (d != Math.Floor(d)) return $"{limit.Label} must be a whole number";
            if (d < limit.Min || d > limit.Max) return $"{limit.Label} must be between {limit.Min} and {limit.Max}";
            result[key] = (int)d;
        }
        parsed = new Settings(result["minPasswordLength"], result["maxFailedSignIns"], result["lockMinutes"], result["idleMinutes"]);
        return null;
    }

    // ---------- passwords ----------

    public const int MaxPasswordLength = 200;
    public const string SamePasswordMessage = "Choose a password different from the current one.";

    public static string PasswordRuleText(int minLength) => $"At least {minLength} characters, with letters and numbers.";

    /// <summary>A message, or null when the new password follows the rule ("same as current" is checked by the caller).</summary>
    public static string? PasswordProblem(string password, int minLength)
    {
        if (password.Length < minLength) return $"Use at least {minLength} characters.";
        if (password.Length > MaxPasswordLength) return $"Use at most {MaxPasswordLength} characters.";
        if (!password.Any(char.IsLetter)) return "Include at least one letter.";
        if (!password.Any(char.IsDigit)) return "Include at least one number.";
        return null;
    }

    // ---------- lockout ----------

    public sealed record LockState(int FailedSignIns, DateTime? LockedUntil);

    public static readonly LockState Cleared = new(0, null);

    public static bool IsLocked(DateTime? lockedUntil, DateTime now) => lockedUntil.HasValue && lockedUntil.Value > now;

    /// <summary>After a wrong password: count it, and lock when the count reaches the setting (the count then starts again).</summary>
    public static (LockState State, bool LockedNow) AfterFailedSignIn(LockState state, Settings settings, DateTime now)
    {
        var count = state.FailedSignIns + 1;
        if (count >= settings.MaxFailedSignIns) return (new LockState(0, now.AddMinutes(settings.LockMinutes)), true);
        return (new LockState(count, state.LockedUntil), false);
    }

    public static string SignInFailedMessage(Settings s) =>
        $"Sign-in failed. Check your user name and password. After {s.MaxFailedSignIns} failed attempts the account is locked for {s.LockMinutes} minutes.";

    // ---------- idle timeout ----------

    /// <summary>True when the previous request was longer ago than the idle limit; null (no mark yet) never counts as idle.</summary>
    public static bool IsIdleExpired(DateTime? lastActivity, DateTime now, int idleMinutes) =>
        lastActivity.HasValue && now - lastActivity.Value > TimeSpan.FromMinutes(idleMinutes);

    public static string IdleEndedMessage(int idleMinutes) => $"Your session ended after {idleMinutes} minutes without activity.";
}
