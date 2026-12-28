using FleetSync.Modules.Notifications.Application.Devices;
using FleetSync.Modules.Notifications.Application.Inbox;
using FleetSync.Modules.Notifications.Domain;

namespace FleetSync.Modules.Notifications.UnitTests;

public sealed class MarkNotificationsReadRequestTests
{
    [Fact]
    public void All_needs_no_ids() => Assert.Null(new MarkNotificationsReadRequest(null, All: true).Validate());

    [Fact]
    public void One_to_a_hundred_ids_are_valid()
    {
        Assert.Null(new MarkNotificationsReadRequest([Guid.NewGuid()]).Validate());
        Assert.Null(new MarkNotificationsReadRequest(Ids(100)).Validate());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void No_ids_or_too_many_is_a_validation_error(int count) =>
        Assert.Equal("validation_failed", new MarkNotificationsReadRequest(Ids(count)).Validate()?.Code);

    [Fact]
    public void Missing_ids_without_all_is_a_validation_error() =>
        Assert.Equal("validation_failed", new MarkNotificationsReadRequest(null).Validate()?.Code);

    private static List<Guid> Ids(int count) => Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
}

public sealed class RegisterDeviceRequestTests
{
    [Fact]
    public void Token_and_known_platform_are_valid() =>
        Assert.Null(new RegisterDeviceRequest("ExponentPushToken[abc]", DevicePlatform.Android).Validate());

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_token_is_a_validation_error(string token) =>
        Assert.Equal("pushToken", Assert.Single(new RegisterDeviceRequest(token, DevicePlatform.Ios).Validate()!.FieldErrors!).Key);

    [Fact]
    public void Too_long_token_is_a_validation_error() =>
        Assert.NotNull(new RegisterDeviceRequest(new string('x', RegisterDeviceRequest.MaxTokenLength + 1), DevicePlatform.Ios).Validate());

    [Fact]
    public void Undefined_platform_is_a_validation_error() =>
        Assert.Equal("platform", Assert.Single(new RegisterDeviceRequest("ExponentPushToken[abc]", (DevicePlatform)7).Validate()!.FieldErrors!).Key);
}
