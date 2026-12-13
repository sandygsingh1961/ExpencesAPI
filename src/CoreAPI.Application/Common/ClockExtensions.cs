namespace CoreAPI.Application.Common;

public static class ClockExtensions
{
    /// <summary>UTC "now" as DateTime (what the entities store).</summary>
    public static DateTime UtcNow(this TimeProvider clock) => clock.GetUtcNow().UtcDateTime;
}
