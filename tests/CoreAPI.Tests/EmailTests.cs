using CoreAPI.Application.Common;
using Xunit;

namespace CoreAPI.Tests;

public class EmailTests
{
    [Theory]
    [InlineData("Sandy@Gmail.com", "sandy@gmail.com")]
    [InlineData("  a.b+tag@example.co.in ", "a.b+tag@example.co.in")]
    public void Valid_addresses_are_normalised(string input, string expected) => Assert.Equal(expected, Emails.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plainaddress")]
    [InlineData("a@b")]                          // no dot in the domain
    [InlineData("Name <a@b.com>")]               // display-name form
    [InlineData("a@b.com, c@d.com")]             // two recipients
    [InlineData("a b@c.com")]
    [InlineData("a@b.com\r\nBcc: x@y.com")]      // header injection attempt
    public void Invalid_addresses_are_rejected(string? input) => Assert.Null(Emails.Normalize(input));

    [Theory]
    [InlineData("sandy@gmail.com", "s***@gmail.com")]
    [InlineData("a@b.com", "a***@b.com")]
    public void Email_is_masked_for_display_and_logs(string input, string expected) => Assert.Equal(expected, Mask.Email(input));
}
