using FleetSync.Modules.Auth.Domain.Auditing;

namespace FleetSync.Modules.Auth.UnitTests;

/// <summary>The categories and results the audit screens filter by, worked out from the action.</summary>
public sealed class AuditCategoriesTests
{
    [Theory]
    [InlineData(AuditActions.Login, AuditCategories.SignIn)]
    [InlineData(AuditActions.PasswordChanged, AuditCategories.SignIn)]
    [InlineData(AuditActions.ApplicationApproved, AuditCategories.Applications)]
    [InlineData(AuditActions.AccountActivated, AuditCategories.Applications)]
    [InlineData(AuditActions.AccountDeactivated, AuditCategories.Accounts)]
    [InlineData(AuditActions.StaffAccountCreated, AuditCategories.Accounts)]
    [InlineData(AuditActions.RoleChanged, AuditCategories.Accounts)]
    [InlineData(AuditActions.ProfileChangeRejected, AuditCategories.ProfileChanges)]
    [InlineData("TRIP_CREATED", AuditCategories.Other)]
    public void Each_action_belongs_to_one_category(string action, string category) =>
        Assert.Equal(category, AuditCategories.Of(action));

    [Theory]
    [InlineData(AuditActions.LoginFailed, true)]
    [InlineData(AuditActions.LockedOut, true)]
    [InlineData(AuditActions.RefreshTokenReuse, true)]
    [InlineData(AuditActions.Login, false)]
    [InlineData(AuditActions.ApplicationRejected, false)]
    public void Only_security_failures_count_as_failed(string action, bool failed) =>
        Assert.Equal(failed, AuditCategories.IsFailure(action));

    [Fact]
    public void Every_known_action_has_a_category()
    {
        var actions = typeof(AuditActions).GetFields()
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!);

        Assert.All(actions, action => Assert.NotEqual(AuditCategories.Other, AuditCategories.Of(action)));
    }

    [Fact]
    public void Unknown_category_has_no_actions() => Assert.Empty(AuditCategories.ActionsIn("trips"));
}
