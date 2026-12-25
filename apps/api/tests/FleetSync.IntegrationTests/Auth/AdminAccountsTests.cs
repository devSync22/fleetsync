using System.Net;
using System.Net.Http.Json;
using FleetSync.Application.Security;
using FleetSync.Modules.Auth.Domain.Applications;
using Microsoft.EntityFrameworkCore;
using static FleetSync.IntegrationTests.Auth.AuthTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Auth;

/// <summary>
/// The Fleet Administrator's account tools from KAN-233 against PostgreSQL: create a staff account, change a role,
/// send a reset link, the Drivers and Customer companies tabs, and the dashboard. Each test uses its own accounts.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class AdminAccountsTests(AuthApiFactory factory)
{
    // ---- Create user ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Admin_creates_a_driver_who_activates_with_the_emailed_link()
    {
        var email = UniqueEmail("created-driver");
        var admin = await CreateAdminClientAsync(factory);

        var created = await admin.PostAsJsonAsync("/api/auth/users", new
        {
            fullName = "Kasun Perera",
            nic = UniqueNic(),
            email,
            mobile = "0771234567",
            role = "driver",
            licenceNumber = $"B{Random.Shared.Next(1_000_000, 9_999_999)}",
            licenceClass = "heavy",
            licenceExpiry = "2030-06-30",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await ReadJsonAsync(created);
        Assert.Equal("driver", body.GetProperty("role").GetString());

        // The approved application stands for the account until it is activated.
        var application = await factory.QueryAsync(db => db.UserApplications.SingleAsync(a => a.Email == email));
        Assert.Equal(ApplicationStatus.Approved, application.Status);

        var token = factory.Emails.LatestToken(email, "ready");
        var person = factory.CreateMobileClient();
        Assert.Equal(HttpStatusCode.NoContent, (await person.PostAsJsonAsync("/api/auth/activation", new { token, password = Password })).StatusCode);

        var session = await ReadJsonAsync(await LoginAsync(person, email));
        Assert.Contains("driver", session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()));

        var audit = await ReadJsonAsync(await admin.GetAsync("/api/auth/audit-log?action=STAFF_ACCOUNT_CREATED&pageSize=100"));
        Assert.Contains(audit.GetProperty("items").EnumerateArray(), e => e.GetProperty("entityId").GetString() == application.Id.ToString());
    }

    [Fact]
    public async Task Create_refuses_an_email_that_already_has_an_account()
    {
        var email = UniqueEmail("taken");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        var admin = await CreateAdminClientAsync(factory);

        var response = await admin.PostAsJsonAsync("/api/auth/users", new
        {
            fullName = "Sachini Fernando", nic = UniqueNic(), email, mobile = "0771234567", role = "mechanic",
        });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "auth.email_taken");
    }

    [Fact]
    public async Task Only_the_fleet_administrator_creates_accounts()
    {
        using var coordinator = ClientFor(factory, FleetSyncRoles.Coordinator);
        using var owner = ClientFor(factory, FleetSyncRoles.Owner);
        var request = new { fullName = "Nimal Silva", nic = UniqueNic(), email = UniqueEmail("nope"), mobile = "0771234567", role = "mechanic" };

        Assert.Equal(HttpStatusCode.Forbidden, (await coordinator.PostAsJsonAsync("/api/auth/users", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/auth/users", request)).StatusCode);
    }

    // ---- Change role ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Admin_moves_a_mechanic_to_coordinator_and_the_subtype_row_follows()
    {
        var mechanicId = await StaffTestHelpers.CreateMechanicAsync(factory);
        var admin = await CreateAdminClientAsync(factory);

        var changed = await ReadJsonAsync(await admin.PutAsJsonAsync(
            $"/api/auth/users/{mechanicId}/role", new { role = "coordinator", reason = "Moved to the planning desk" }));
        Assert.Equal("coordinator", changed.GetProperty("role").GetString());

        Assert.False(await factory.QueryAsync(db => db.Mechanics.AnyAsync(m => m.UserId == mechanicId)));
        Assert.True(await factory.QueryAsync(db => db.OperationalCoordinators.AnyAsync(c => c.UserId == mechanicId)));

        var audit = await ReadJsonAsync(await admin.GetAsync($"/api/auth/audit-log?userId={mechanicId}&action=ROLE_CHANGED"));
        var entry = Assert.Single(audit.GetProperty("items").EnumerateArray());
        Assert.Equal("mechanic → coordinator: Moved to the planning desk", entry.GetProperty("details").GetString());
        Assert.Equal("accounts", entry.GetProperty("category").GetString());
    }

    [Fact]
    public async Task Moving_someone_to_driver_needs_their_licence()
    {
        var coordinatorId = await StaffTestHelpers.CreateCoordinatorAsync(factory);
        var admin = await CreateAdminClientAsync(factory);

        var missing = await admin.PutAsJsonAsync($"/api/auth/users/{coordinatorId}/role", new { role = "driver", reason = "Wants to drive" });
        await AssertProblemAsync(missing, HttpStatusCode.BadRequest, "validation_failed");

        var licence = $"B{Random.Shared.Next(1_000_000, 9_999_999)}";
        var changed = await admin.PutAsJsonAsync($"/api/auth/users/{coordinatorId}/role", new
        {
            role = "driver", reason = "Passed the heavy vehicle test", licenceNumber = licence, licenceClass = "heavy", licenceExpiry = "2031-01-31",
        });
        Assert.Equal("driver", (await ReadJsonAsync(changed)).GetProperty("role").GetString());

        var driver = await factory.QueryAsync(db => db.Drivers.SingleAsync(d => d.UserId == coordinatorId));
        Assert.Equal(licence, driver.LicenceNumber);
        Assert.Equal(new DateOnly(2031, 1, 31), driver.LicenceExpiry);
    }

    [Fact]
    public async Task Customers_admins_and_the_same_role_cannot_be_changed()
    {
        var email = UniqueEmail("customer-role");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        var admin = await CreateAdminClientAsync(factory);
        var customerId = await factory.QueryAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());
        var mechanicId = await StaffTestHelpers.CreateMechanicAsync(factory);
        var adminId = (await ReadJsonAsync(await admin.GetAsync("/api/auth/me"))).GetProperty("id").GetString();

        await AssertProblemAsync(
            await admin.PutAsJsonAsync($"/api/auth/users/{customerId}/role", new { role = "mechanic", reason = "x" }),
            HttpStatusCode.Conflict, "user.role_change_not_allowed");
        await AssertProblemAsync(
            await admin.PutAsJsonAsync($"/api/auth/users/{mechanicId}/role", new { role = "mechanic", reason = "x" }),
            HttpStatusCode.BadRequest, "user.role_unchanged");
        await AssertProblemAsync(
            await admin.PutAsJsonAsync($"/api/auth/users/{adminId}/role", new { role = "owner", reason = "x" }),
            HttpStatusCode.BadRequest, "user.cannot_change_own_role");
    }

    // ---- Password reset ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Admin_sends_a_reset_link_to_an_active_account_only()
    {
        var mechanicId = await StaffTestHelpers.CreateMechanicAsync(factory);
        var inactiveId = await StaffTestHelpers.CreateMechanicAsync(factory, active: false);
        var admin = await CreateAdminClientAsync(factory);

        var sent = await ReadJsonAsync(await admin.PostAsync($"/api/auth/users/{mechanicId}/password-reset", content: null));
        var email = sent.GetProperty("email").GetString()!;
        Assert.False(string.IsNullOrEmpty(factory.Emails.LatestToken(email, "password")));

        await AssertProblemAsync(
            await admin.PostAsync($"/api/auth/users/{inactiveId}/password-reset", content: null),
            HttpStatusCode.Conflict, "user.password_reset_not_possible");
    }

    // ---- Drivers tab ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Drivers_show_their_licence_status_and_the_ones_needing_attention()
    {
        var marker = Guid.NewGuid().ToString("N")[..8];
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var expiredId = await StaffTestHelpers.CreateDriverAsync(factory, licenceExpiry: today.AddDays(-3), name: $"Expired {marker}");
        var expiringId = await StaffTestHelpers.CreateDriverAsync(factory, licenceExpiry: today.AddDays(10), name: $"Expiring {marker}");
        var validId = await StaffTestHelpers.CreateDriverAsync(factory, name: $"Valid {marker}");
        var admin = await CreateAdminClientAsync(factory);

        var list = await ReadJsonAsync(await admin.GetAsync($"/api/auth/drivers?search={marker}"));
        var byId = list.GetProperty("items").EnumerateArray().ToDictionary(d => d.GetProperty("userId").GetGuid());
        Assert.Equal(3, byId.Count);
        Assert.Equal("expired", byId[expiredId].GetProperty("licenceStatus").GetString());
        Assert.Equal("expiring", byId[expiringId].GetProperty("licenceStatus").GetString());
        Assert.Equal("valid", byId[validId].GetProperty("licenceStatus").GetString());

        var expiredOnly = await ReadJsonAsync(await admin.GetAsync($"/api/auth/drivers?search={marker}&licenceStatus=expired"));
        Assert.Equal(expiredId, Assert.Single(expiredOnly.GetProperty("items").EnumerateArray()).GetProperty("userId").GetGuid());

        await AssertProblemAsync(await admin.GetAsync("/api/auth/drivers?licenceStatus=soon"), HttpStatusCode.BadRequest, "validation_failed");
    }

    // ---- Customer companies tab -------------------------------------------------------------------------------

    [Fact]
    public async Task Admin_deactivates_and_reactivates_a_whole_company()
    {
        // A company of its own (the shared test helper always registers the same business registration number).
        var email = UniqueEmail("company");
        var companyName = $"Ceylon Tea Movers {Guid.NewGuid().ToString("N")[..6]}";
        var browser = factory.CreateBrowserClient();
        (await browser.PostAsJsonAsync("/api/auth/register/customer", new
        {
            companyName,
            businessRegistrationNo = $"PV {Random.Shared.Next(10_000_000, 99_999_999)}",
            billingAddress = "No. 7, Main Street, Kandy",
            fullName = "Ruwan Jayasinghe",
            mobile = "077 765 4321",
            email,
            password = Password,
        })).EnsureSuccessStatusCode();
        var verifyToken = factory.Emails.LatestToken(email, "Verify");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync("/api/auth/verify-email", new { token = verifyToken })).StatusCode);
        var admin = await CreateAdminClientAsync(factory);
        (await admin.PostAsync($"/api/auth/applications/{await FindApplicationIdAsync(admin, email)}/approve", content: null)).EnsureSuccessStatusCode();

        var list = await ReadJsonAsync(await admin.GetAsync($"/api/auth/customer-companies?search={Uri.EscapeDataString(companyName)}"));
        var company = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal("active", company.GetProperty("status").GetString());
        Assert.Equal(email, company.GetProperty("primaryContact").GetProperty("email").GetString());
        var companyId = company.GetProperty("id").GetString();

        var off = await ReadJsonAsync(await admin.PutAsJsonAsync($"/api/auth/customer-companies/{companyId}/status", new { isActive = false }));
        Assert.Equal("inactive", off.GetProperty("status").GetString());
        await AssertProblemAsync(await LoginAsync(factory.CreateBrowserClient(), email), HttpStatusCode.Forbidden, "auth.account_disabled");

        var on = await ReadJsonAsync(await admin.PutAsJsonAsync($"/api/auth/customer-companies/{companyId}/status", new { isActive = true }));
        Assert.Equal("active", on.GetProperty("status").GetString());
        await ReadJsonAsync(await LoginAsync(factory.CreateBrowserClient(), email));

        await AssertProblemAsync(
            await admin.PutAsJsonAsync($"/api/auth/customer-companies/{Guid.NewGuid()}/status", new { isActive = false }),
            HttpStatusCode.NotFound, "company.not_found");
    }

    // ---- Dashboard --------------------------------------------------------------------------------------------

    [Fact]
    public async Task Dashboard_shows_counts_for_the_admin_only()
    {
        var admin = await CreateAdminClientAsync(factory);

        var dashboard = await ReadJsonAsync(await admin.GetAsync("/api/auth/admin-dashboard"));
        Assert.True(dashboard.GetProperty("activeUsers").GetInt32() >= 1);
        Assert.Contains(dashboard.GetProperty("usersByRole").EnumerateArray(), r => r.GetProperty("role").GetString() == "fleet-administrator");
        Assert.True(dashboard.GetProperty("recentAudit").GetArrayLength() <= 5);

        using var owner = ClientFor(factory, FleetSyncRoles.Owner);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/auth/admin-dashboard")).StatusCode);
    }
}
