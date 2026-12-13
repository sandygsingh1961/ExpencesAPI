namespace CoreAPI.Application.Common;

public static class Mask
{
    /// <summary>9876543210 -> ******3210, so phone numbers never appear in full in the logs.</summary>
    public static string Mobile(string m) => m.Length > 4 ? new string('*', m.Length - 4) + m[^4..] : "****";

    /// <summary>sandy@gmail.com -> s***@gmail.com</summary>
    public static string Email(string e)
    {
        var at = e.IndexOf('@');
        return at < 1 ? "***" : e[0] + "***" + e[at..];
    }
}
