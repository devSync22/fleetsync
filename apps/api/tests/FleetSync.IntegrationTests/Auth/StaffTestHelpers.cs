using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Applications;
using FleetSync.Modules.Auth.Domain.Roles;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Auth;

/// <summary>Creates driver and mechanic accounts straight in the identity tables (no application flow).</summary>
internal static class StaffTestHelpers
{
    /// <summary>A driver account; the licence expires in two years unless given.</summary>
    public static Task<Guid> CreateDriverAsync(
        AuthApiFactory factory,
        LicenceClass licenceClass = LicenceClass.Heavy,
        DateOnly? licenceExpiry = null,
        bool noExpiry = false,
        bool active = true,
        string? name = null,
        string? phone = "0771234567") =>
        CreateAsync(factory, AuthRoles.Driver, name, phone, active, userId => new Driver(
            userId,
            $"T-{Guid.NewGuid():N}"[..20],
            licenceClass,
            noExpiry ? null : licenceExpiry ?? DateOnly.FromDateTime(DateTime.UtcNow.AddYears(2))));

    public static Task<Guid> CreateMechanicAsync(
        AuthApiFactory factory, bool active = true, string? name = null, string? phone = "0777654321") =>
        CreateAsync(factory, AuthRoles.Mechanic, name, phone, active, userId => new Mechanic(userId));

    public static Task<Guid> CreateCoordinatorAsync(AuthApiFactory factory, string? name = null) =>
        CreateAsync(factory, AuthRoles.Coordinator, name, null, true, userId => new OperationalCoordinator(userId));

    private static async Task<Guid> CreateAsync(
        AuthApiFactory factory, string role, string? name, string? phone, bool active, Func<Guid, object> subtype)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleAssignment>();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        var email = AuthTestHelpers.UniqueEmail(role);
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = name ?? $"Test {role} {Guid.NewGuid().ToString("N")[..6]}",
            PhoneNumber = phone,
            IsActive = active,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Assert.True((await users.CreateAsync(user, AuthTestHelpers.Password)).Succeeded);
        Assert.True((await roles.AssignAsync(user, role, subtype(user.Id))).Succeeded);
        await db.SaveChangesAsync();
        return user.Id;
    }
}
