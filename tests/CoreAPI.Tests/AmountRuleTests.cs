using System.Text.Json;
using CoreAPI.Application.Features.Records;
using CoreAPI.Application.Forms;
using CoreAPI.Tests.Support;

namespace CoreAPI.Tests;

/// <summary>
/// Server-side number rules, checked on every form that has a required number box (amounts, quantities, passengers ...):
/// a value of 0, "0", "00", a negative number, text, or a huge number must never be stored. Each test lists the forms
/// that wrongly accepted the value, so a failure names the menu / submenu / field.
/// </summary>
public class AmountRuleTests
{
    private static readonly Catalog Cat = Catalog.Load();
    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);

    private static string KeyOf(FormSchema f) => f.PerItem ? $"{f.Menu}:i-test1:{f.Section}" : $"{f.Menu}:{f.Section}";

    private static async Task<List<string>> FormsThatAccept(object badValue, bool requiredOnly = true)
    {
        using var t = new TestDb();
        var uid = t.AddUser();
        var accepted = new List<string>();
        foreach (var f in Cat.Forms)
            foreach (var fld in f.Fields.Where(x => x.Type == "number" && (!requiredOnly || x.Required)))
            {
                var data = AllFormsDbTests.Sample(f);
                data[fld.Key] = badValue;
                if ((await t.Records(uid).CreateAsync(new CreateRecordRequest(KeyOf(f), Json(data)), default)).IsSuccess)
                    accepted.Add($"{f.Menu}/{f.Section}.{fld.Key}");
            }
        return accepted;
    }

    [Theory]
    [InlineData(0)]
    [InlineData("0")]
    [InlineData("00")]
    [InlineData("0.00")]
    public async Task Required_numbers_must_be_greater_than_zero(object zero)
    {
        var bad = await FormsThatAccept(zero);
        Assert.True(bad.Count == 0, $"{bad.Count} required number boxes accepted {zero}: {string.Join(", ", bad)}");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData("-1")]
    [InlineData(-0.01)]
    [InlineData("-100")]
    public async Task Negative_numbers_are_refused_everywhere(object negative)
    {
        var bad = await FormsThatAccept(negative, requiredOnly: false);
        Assert.True(bad.Count == 0, $"{bad.Count} number boxes accepted {negative}: {string.Join(", ", bad)}");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1e5")]
    [InlineData("1,000")]
    [InlineData("12abc")]
    [InlineData(true)]
    public async Task Text_is_refused_as_a_number(object text)
    {
        var bad = await FormsThatAccept(text, requiredOnly: false);
        Assert.True(bad.Count == 0, $"{bad.Count} number boxes accepted {text}: {string.Join(", ", bad)}");
    }

    [Fact]
    public async Task A_number_above_the_limit_is_refused()
    {
        var bad = await FormsThatAccept(1_000_000_000_001m, requiredOnly: false);
        Assert.True(bad.Count == 0, $"accepted by: {string.Join(", ", bad)}");
    }

    [Theory]
    [InlineData("05")]
    [InlineData("007")]
    public async Task Leading_zeros_are_refused(object value)
    {
        var bad = await FormsThatAccept(value);
        Assert.True(bad.Count == 0, $"{bad.Count} required number boxes accepted \"{value}\": {string.Join(", ", bad.Take(5))} ...");
    }

    [Fact]
    public async Task Valid_amounts_are_accepted_everywhere()
    {
        foreach (var v in new object[] { 1, 0.5, 80, "125.75" })
        {
            using var t = new TestDb(); var uid = t.AddUser();   // fresh database per value: one wallet debit per purchase is allowed
            foreach (var f in Cat.Forms.Where(f => f.Fields.Any(x => x.Type == "number")))
            {
                var data = AllFormsDbTests.Sample(f);
                foreach (var n in f.Fields.Where(x => x.Type == "number")) data[n.Key] = v;
                var r = await t.Records(uid).CreateAsync(new CreateRecordRequest(KeyOf(f), Json(data)), default);
                Assert.True(r.IsSuccess, $"{f.Menu}/{f.Section} refused a valid number {v}: {r.Error?.Message}");
            }
        }
    }
}
