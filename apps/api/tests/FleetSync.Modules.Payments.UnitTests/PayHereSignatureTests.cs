using System.Globalization;
using FleetSync.Modules.Payments.Infrastructure.PayHere;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>
/// PayHere's checkout hash and notify md5sig (payments-module-plan.md §7.1–7.2). Expected values were computed outside
/// .NET (Python hashlib) from PayHere's documented formulas, with a made-up secret, so the tests don't just repeat the code.
/// </summary>
public class PayHereSignatureTests
{
    private const string MerchantId = "1211149";
    private const string Secret = "TestSecret-NotReal-1234567890";
    private const string OrderId = "PAY-2026-000123";

    // UPPER(MD5("TestSecret-NotReal-1234567890"))
    private const string HashedSecret = "2D6DBFB7280D60AB46C6447533BF3743";

    [Theory]
    [InlineData("3750", "3750.00")]
    [InlineData("3750.5", "3750.50")]
    [InlineData("3750.05", "3750.05")]
    [InlineData("0.01", "0.01")]
    [InlineData("1234567.5", "1234567.50")]
    [InlineData("24600.00", "24600.00")]
    public void FormatAmount_always_has_two_decimals_and_no_separators(string amount, string expected)
    {
        Assert.Equal(expected, PayHereSignature.FormatAmount(decimal.Parse(amount, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void FormatAmount_ignores_the_server_culture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            // de-DE writes 1.234.567,50; PayHere needs 1234567.50.
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("1234567.50", PayHereSignature.FormatAmount(1234567.5m));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-100")]
    [InlineData("3750.005")]
    public void FormatAmount_refuses_zero_negative_and_fractions_of_a_cent(string amount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PayHereSignature.FormatAmount(decimal.Parse(amount, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void CheckoutHash_matches_the_documented_formula()
    {
        // UPPER(MD5("1211149" + "PAY-2026-000123" + "3750.00" + "LKR" + HashedSecret))
        Assert.Equal("7FE19B3051A143042847B1E8D9BC5C97", PayHereSignature.CheckoutHash(MerchantId, OrderId, 3750m, "LKR", Secret));
    }

    [Fact]
    public void CheckoutHash_formats_the_amount_before_hashing()
    {
        // 1234567.5 is signed as "1234567.50".
        Assert.Equal(
            "40869AC185D5A5D1A4DCEF56B55A2E76",
            PayHereSignature.CheckoutHash(MerchantId, "PAY-2026-000124", 1234567.5m, "LKR", Secret));
    }

    [Fact]
    public void CheckoutHash_is_upper_case_hex_and_changes_with_every_input()
    {
        var hash = PayHereSignature.CheckoutHash(MerchantId, OrderId, 3750m, "LKR", Secret);

        Assert.Matches("^[0-9A-F]{32}$", hash);
        Assert.NotEqual(hash, PayHereSignature.CheckoutHash(MerchantId, OrderId, 3750.01m, "LKR", Secret));
        Assert.NotEqual(hash, PayHereSignature.CheckoutHash(MerchantId, "PAY-2026-000124", 3750m, "LKR", Secret));
        Assert.NotEqual(hash, PayHereSignature.CheckoutHash(MerchantId, OrderId, 3750m, "USD", Secret));
        Assert.NotEqual(hash, PayHereSignature.CheckoutHash(MerchantId, OrderId, 3750m, "LKR", Secret + "x"));
    }

    [Fact]
    public void NotifySignature_matches_the_documented_formula()
    {
        // UPPER(MD5("1211149" + "PAY-2026-000123" + "3750.00" + "LKR" + "2" + HashedSecret))
        Assert.Equal(
            "CBC1009F02DD5027F4027078E029AA8E",
            PayHereSignature.NotifySignature(MerchantId, OrderId, "3750.00", "LKR", "2", Secret));
        Assert.Equal(
            "E057D70D8469F0AAE0E95AAEC5393189",
            PayHereSignature.NotifySignature(MerchantId, OrderId, "3750.00", "LKR", "-2", Secret));
    }

    [Fact]
    public void IsValidNotify_accepts_the_correct_signature_in_any_case()
    {
        Assert.True(Valid(md5sig: "CBC1009F02DD5027F4027078E029AA8E"));
        Assert.True(Valid(md5sig: "cbc1009f02dd5027f4027078e029aa8e"));
    }

    [Fact]
    public void IsValidNotify_rejects_a_wrong_signature()
    {
        Assert.False(Valid(md5sig: "CBC1009F02DD5027F4027078E029AA8F"));
        Assert.False(Valid(md5sig: "not-a-signature"));
    }

    [Fact]
    public void IsValidNotify_rejects_a_valid_signature_reused_for_other_values()
    {
        const string successSig = "CBC1009F02DD5027F4027078E029AA8E";

        Assert.False(Valid(md5sig: successSig, statusCode: "-2"));      // a failure dressed up as a success
        Assert.False(Valid(md5sig: successSig, amount: "37.50"));
        Assert.False(Valid(md5sig: successSig, orderId: "PAY-2026-000124"));
        Assert.False(Valid(md5sig: successSig, currency: "USD"));
        Assert.False(Valid(md5sig: successSig, merchantId: "1211150"));
    }

    [Fact]
    public void IsValidNotify_uses_the_amount_text_as_received()
    {
        // The signature covers "3750.00"; "3750" or "3,750.00" is a different message, not a formatting slip.
        const string successSig = "CBC1009F02DD5027F4027078E029AA8E";

        Assert.False(Valid(md5sig: successSig, amount: "3750"));
        Assert.False(Valid(md5sig: successSig, amount: "3,750.00"));
    }

    [Fact]
    public void IsValidNotify_rejects_a_signature_made_with_another_secret()
    {
        var forged = PayHereSignature.NotifySignature(MerchantId, OrderId, "3750.00", "LKR", "2", "guessed-secret");

        Assert.False(Valid(md5sig: forged));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void IsValidNotify_rejects_missing_fields(string? missing)
    {
        const string successSig = "CBC1009F02DD5027F4027078E029AA8E";

        Assert.False(Valid(md5sig: missing));
        Assert.False(Valid(md5sig: successSig, merchantId: missing));
        Assert.False(Valid(md5sig: successSig, orderId: missing));
        Assert.False(Valid(md5sig: successSig, amount: missing));
        Assert.False(Valid(md5sig: successSig, currency: missing));
        Assert.False(Valid(md5sig: successSig, statusCode: missing));
    }

    [Fact]
    public void The_hashed_secret_constant_is_what_the_formulas_use()
    {
        // Guards the test data itself: UPPER(MD5(secret)) appended to the checkout fields gives the expected hash.
        var direct = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(
            System.Text.Encoding.UTF8.GetBytes(MerchantId + OrderId + "3750.00" + "LKR" + HashedSecret)));

        Assert.Equal("7FE19B3051A143042847B1E8D9BC5C97", direct);
    }

    private static bool Valid(
        string? md5sig,
        string? merchantId = MerchantId,
        string? orderId = OrderId,
        string? amount = "3750.00",
        string? currency = "LKR",
        string? statusCode = "2") =>
        PayHereSignature.IsValidNotify(merchantId, orderId, amount, currency, statusCode, md5sig, Secret);
}
