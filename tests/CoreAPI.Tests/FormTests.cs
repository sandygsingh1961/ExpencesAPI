using System.Text.Json;
using CoreAPI.Application.Forms;
using Xunit;

namespace CoreAPI.Tests;

public class FormTests
{
    private static readonly FormCatalog Catalog = new();
    private static readonly FormValidator Validator = new();
    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    // A 1x1 PNG and a tiny JPEG header, as data URLs.
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    private const string Jpeg = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/";

    [Fact]
    public void Catalog_has_every_form_of_the_app()
    {
        Assert.Equal(10, Catalog.Menus.Count);
        Assert.NotNull(Catalog.Resolve("shopping:orders"));
        Assert.NotNull(Catalog.Resolve("wallet:ledger"));
        Assert.NotNull(Catalog.Resolve("home:vegetable"));
        Assert.NotNull(Catalog.Resolve("vehicle:two-wheeler:petrol"));
        Assert.NotNull(Catalog.Resolve("insurance:m-self:health"));
        Assert.NotNull(Catalog.Resolve("custom-1763200000000"));
    }

    [Fact]
    public void Wallet_ledger_lines_and_dated_purchases_are_accepted()
    {
        var ledger = Catalog.Resolve("wallet:ledger")!;
        Assert.True(Validator.Validate(ledger, Json("""{ "kind":"credit", "account":"bank", "amount":500, "note":"Money added" }""")).IsSuccess);
        Assert.False(Validator.Validate(ledger, Json("""{ "kind":"loan", "account":"bank", "amount":5 }""")).IsSuccess);

        var order = Catalog.Resolve("shopping:orders")!;
        var ok = Validator.Validate(order, Json("""
            { "category":"Groceries", "provider":"Milk", "source":"Blinkit", "buyDate":"2026-12-21T06:40", "amount":60,
              "status":"Delivered", "mode":"UPI" }
            """));
        Assert.True(ok.IsSuccess, ok.Error?.Message);
        Assert.False(Validator.Validate(order, Json("""
            { "category":"Groceries", "provider":"Milk", "source":"Blinkit", "buyDate":"21/12/2026 06:40", "amount":60, "status":"Delivered" }
            """)).IsSuccess);
    }

    [Theory]
    [InlineData("दाल")]            // Hindi: letters plus vowel marks (category M)
    [InlineData("चावल / आटा")]
    public void Hindi_item_names_with_vowel_marks_are_accepted(string item)
    {
        var form = Catalog.Resolve("home:vegetable")!;
        var r = Validator.Validate(form, Json($$"""{ "provider":"{{item}}", "number":"Mandi", "buyDate":"2026-12-22T09:00", "quantity":1, "unit":"kg", "amount":40, "mode":"UPI" }"""));
        Assert.True(r.IsSuccess, r.Error?.Message);
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("home:nope")]
    [InlineData("home:x:vegetable")]            // home has no items
    [InlineData("vehicle:petrol")]              // vehicle needs an item
    [InlineData("vehicle:bad id:petrol")]
    [InlineData("a:b:c:d")]
    public void Unknown_keys_are_rejected(string key) => Assert.Null(Catalog.Resolve(key));

    [Fact]
    public void Valid_entry_is_cleaned_and_kept()
    {
        var form = Catalog.Resolve("home:vegetable")!;
        var r = Validator.Validate(form, Json("""
            { "provider":" Tomato ", "number":"Mandi", "buyDate":"2026-11-12", "quantity":6, "unit":"kg", "amount":"320", "mode":"",
              "hacker":"<script>", "id": 99 }
            """));
        Assert.True(r.IsSuccess);
        var o = Json(r.Value.Value);
        Assert.Equal("Tomato", o.GetProperty("provider").GetString());
        Assert.Equal(320, o.GetProperty("amount").GetDecimal());   // numeric string becomes a number
        Assert.False(o.TryGetProperty("mode", out _));             // empty optional dropped
        Assert.False(o.TryGetProperty("hacker", out _));           // unknown fields never stored
        Assert.False(o.TryGetProperty("id", out _));
    }

    [Fact]
    public void Missing_required_and_bad_values_are_reported_per_field()
    {
        var form = Catalog.Resolve("home:vegetable")!;
        var r = Validator.Validate(form, Json("""{ "number":"Mandi", "buyDate":"12/11/2026", "quantity":-1, "unit":"tonne", "amount":"abc" }"""));
        Assert.False(r.IsSuccess);
        var f = r.Error!.Fields!;
        Assert.Contains("provider", f.Keys);   // required, missing
        Assert.Contains("buyDate", f.Keys);    // wrong date format
        Assert.Contains("quantity", f.Keys);   // negative
        Assert.Contains("unit", f.Keys);       // not in the list
        Assert.Contains("amount", f.Keys);     // not a number
        Assert.DoesNotContain("number", f.Keys);
    }

    [Fact]
    public void Claim_cannot_exceed_damage_amount()
    {
        var form = Catalog.Resolve("vehicle:two-wheeler:damage")!;
        Assert.False(Validator.Validate(form, Json("""{ "amount": 1000, "claim": 2000 }""")).IsSuccess);
        Assert.True(Validator.Validate(form, Json("""{ "amount": 3500, "claim": 2500 }""")).IsSuccess);
        Assert.True(Validator.Validate(form, Json("""{ "amount": 1800, "claim": "" }""")).IsSuccess);
    }

    [Fact]
    public void Uploads_must_be_real_jpeg_or_png()
    {
        var form = Catalog.Resolve("vehicle:two-wheeler:maintenance")!;
        Assert.True(Validator.Validate(form, Json($$"""{ "amount": 850, "document": "{{Png}}", "damagePhotos": ["{{Jpeg}}", "{{Png}}"] }""")).IsSuccess);
        Assert.False(Validator.Validate(form, Json("""{ "amount": 850, "document": "data:image/png;base64,AAAAAAAAAAAAAAAA" }""")).IsSuccess); // wrong bytes
        Assert.False(Validator.Validate(form, Json("""{ "amount": 850, "document": "data:text/html;base64,PHNjcmlwdD4=" }""")).IsSuccess);
        Assert.False(Validator.Validate(form, Json("""{ "amount": 850, "document": "https://evil.example/x.png" }""")).IsSuccess);
        var seven = string.Join(",", Enumerable.Repeat($"\"{Png}\"", 7));
        Assert.False(Validator.Validate(form, Json($$"""{ "amount": 850, "damagePhotos": [{{seven}}] }""")).IsSuccess); // more than 6
    }

    [Fact]
    public void Custom_menu_needs_text_and_amount()
    {
        var form = Catalog.Resolve("custom-123")!;
        Assert.True(Validator.Validate(form, Json("""{ "text": "Tea", "amount": 20 }""")).IsSuccess);
        Assert.False(Validator.Validate(form, Json("""{ "text": "Tea" }""")).IsSuccess);
    }

    [Fact]
    public void Non_object_data_is_rejected()
    {
        var form = Catalog.Resolve("home:vegetable")!;
        Assert.False(Validator.Validate(form, Json("[1,2]")).IsSuccess);
        Assert.False(Validator.Validate(form, default).IsSuccess);
    }
}
