using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FleetSync.Modules.Trips.Application.ProofsOfDelivery;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>
/// Trip notes (POST /{tripNumber}/notes) and the pickup's loading photos (DI-43) against PostgreSQL: saved, read back with
/// the trip, refused outside an in-progress trip or for another driver, and bad photos stop the pickup.
/// </summary>
public sealed partial class DriverTripStepApiTests
{
    // ── Notes ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Notes_WhileInProgress_AreSavedTrimmed_AndComeBackOldestFirstWithTheTrip()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });

        var first = await PostNoteAsync(client, trip, "  Gate closed, waiting for the guard  ", HttpStatusCode.Created);
        Assert.Equal("Gate closed, waiting for the guard", first.GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.String, first.GetProperty("createdAt").ValueKind);
        await PostNoteAsync(client, trip, "Loading started", HttpStatusCode.Created);

        var notes = (await GetOkAsync(client, $"/api/trips/driver/{trip}")).GetProperty("notes").EnumerateArray()
            .Select(n => n.GetProperty("text").GetString()).ToList();
        Assert.Equal(["Gate closed, waiting for the guard", "Loading started"], notes);
    }

    [Fact]
    public async Task Notes_BeforeTheTripStarts_Is409InvalidStep()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/notes", new { text = "Running late" }),
            HttpStatusCode.Conflict, "trips.invalid_step", stage: "not-started");
    }

    [Fact]
    public async Task Notes_OnACancelledTrip_Is409Cancelled()
    {
        var driver = await CreateDriverAsync(factory);
        var trip = await SaveTripAsync(driver, Today(), progress: t => t.Cancel(Guid.CreateVersion7(), "Postponed", DateTimeOffset.UtcNow));
        using var client = DriverClient(driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip.TripNumber}/notes", new { text = "Here" }),
            HttpStatusCode.Conflict, "trips.cancelled");
    }

    [Fact]
    public async Task Notes_OnAnotherDriversTrip_Is404()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using (var client = DriverClient(driver))
        {
            await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });
        }

        using var other = DriverClient(await CreateDriverAsync(factory));
        await AssertProblemAsync(await PostAsync(other, $"/api/trips/{trip}/notes", new { text = "Not mine" }),
            HttpStatusCode.NotFound, "trips.not_found");
    }

    public static TheoryData<string> BadNotes => new() { "", "   ", new string('a', 501) };

    [Theory]
    [MemberData(nameof(BadNotes))]
    public async Task Notes_BlankOrTooLong_Is400ValidationFailed(string text)
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/notes", new { text }),
            HttpStatusCode.BadRequest, "validation_failed");
    }

    // ── Pickup photos ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Pickup_WithPhotos_StoresThemInUploadOrder_WithTheStep()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });

        var pickedUp = await PostOkAsync(client, $"/api/trips/{trip}/pickup",
            PickupFormWithPhotos(("pallets.jpg", JpegBytes), ("seal.png", PngBytes)));
        Assert.Equal("picked-up", pickedUp.GetProperty("stage").GetString());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        var tripId = await db.Trips.Where(t => t.TripNumber == trip).Select(t => t.Id).SingleAsync();
        var photos = await db.TripPickupPhotos.AsNoTracking().Where(p => p.TripId == tripId).OrderBy(p => p.Position)
            .ToListAsync();
        Assert.Equal(["image/jpeg", "image/png"], photos.Select(p => p.ContentType));
        Assert.Equal(["pallets.jpg", "seal.png"], photos.Select(p => p.FileName));

        var evidence = scope.ServiceProvider.GetRequiredService<ITripEvidenceStore>();
        await using var stored = await evidence.OpenReadAsync(photos[0].StorageKey, CancellationToken.None);
        Assert.NotNull(stored);
    }

    [Fact]
    public async Task Pickup_WithANonImage_Is400InvalidPhoto_AndStaysStarted()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });

        await AssertProblemAsync(
            await PostAsync(client, $"/api/trips/{trip}/pickup", PickupFormWithPhotos(("fake.jpg", "<html>hi</html>"u8.ToArray()))),
            HttpStatusCode.BadRequest, "trips.invalid_photo");
        Assert.Equal("started", (await GetOkAsync(client, $"/api/trips/driver/{trip}")).GetProperty("stage").GetString());
    }

    [Fact]
    public async Task Pickup_WithFourPhotos_Is400InvalidPhoto()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });

        await AssertProblemAsync(
            await PostAsync(client, $"/api/trips/{trip}/pickup",
                PickupFormWithPhotos(Enumerable.Repeat(("a.jpg", JpegBytes), 4).ToArray())),
            HttpStatusCode.BadRequest, "trips.invalid_photo");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    private static async Task<JsonElement> PostNoteAsync(HttpClient client, string trip, string text, HttpStatusCode expected)
    {
        using var response = await PostAsync(client, $"/api/trips/{trip}/notes", new { text });
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    private static MultipartFormDataContent PickupFormWithPhotos(params (string Name, byte[] Bytes)[] photos)
    {
        var form = PickupForm();
        foreach (var (name, bytes) in photos)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(file, "photos", name);
        }

        return form;
    }
}
