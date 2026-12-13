using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Infrastructure.Security;
using FleetSync.Modules.Trips.Application.ProofsOfDelivery;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Infrastructure.Drafts;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>
/// KAN-315/317/318 proof of delivery: submit with photos and signature, every validation error, stage rules, ownership,
/// one per trip, completion needs it, who may read it, and no storage outside Development.
/// </summary>
public sealed partial class DriverTripStepApiTests
{
    private const string Signature =
        """{"paths":["M10 20 L30 40 Q50 60 70 40","M80 20 L90 30"],"padWidth":320,"padHeight":160,"signedAt":"2026-12-12T05:12:00Z"}""";

    private static readonly byte[] JpegBytes = Image([0xFF, 0xD8, 0xFF, 0xE0]);
    private static readonly byte[] PngBytes = Image([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    private static readonly byte[] WebpBytes = Image([.. "RIFF"u8, 0x24, 0, 0, 0, .. "WEBP"u8]);

    // ── Submit ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Pod_WithPhotosAndSignature_Is201_DeliversTheTrip_AndTellsTheCoordinator()
    {
        var (trip, driver, coordinator, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);

        var pod = await PostPodAsync(client, trip, PodForm(photos: [("store.jpg", JpegBytes), ("note.png", PngBytes), ("load.webp", WebpBytes)]),
            HttpStatusCode.Created);

        Assert.Equal("Pradeep Kumara", pod.GetProperty("recipientName").GetString());
        Assert.Equal("all-received", pod.GetProperty("cargoCondition").GetString());
        Assert.Equal("delivered", pod.GetProperty("tripStage").GetString());
        Assert.Equal(2, pod.GetProperty("signature").GetProperty("paths").GetArrayLength());
        Assert.Equal(["image/jpeg", "image/png", "image/webp"],
            pod.GetProperty("photos").EnumerateArray().Select(p => p.GetProperty("contentType").GetString()));
        Assert.Equal(driver, pod.GetProperty("submittedBy").GetProperty("userId").GetGuid());

        var details = await GetOkAsync(client, $"/api/trips/driver/{trip}");
        Assert.Equal("delivered", details.GetProperty("stage").GetString());
        Assert.Equal(JsonValueKind.String, details.GetProperty("deliveredAt").ValueKind);
        Assert.Equal(1, await NotificationCountAsync(coordinator, $"Delivered · {trip}"));
    }

    [Fact]
    public async Task Pod_PhotosAndSignatureAreOptional()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);

        var pod = await PostPodAsync(client, trip, PodForm(signature: null), HttpStatusCode.Created);

        Assert.Equal(0, pod.GetProperty("photos").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, pod.GetProperty("signature").ValueKind);
    }

    public static TheoryData<string> BadFields => new() { "recipient", "condition", "signature-script", "signature-json" };

    [Theory]
    [MemberData(nameof(BadFields))]
    public async Task Pod_WithBadFields_Is400ValidationFailed(string bad)
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);

        var form = bad switch
        {
            "recipient" => PodForm(recipient: "P"),
            "condition" => PodForm(condition: "lost"),
            "signature-script" => PodForm(signature: """{"paths":["<script>alert(1)</script>"],"padWidth":1,"padHeight":1,"signedAt":"2026-12-12T05:12:00Z"}"""),
            _ => PodForm(signature: "{not json"),
        };

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/proof-of-delivery", form),
            HttpStatusCode.BadRequest, "validation_failed");
    }

    public static TheoryData<string> BadPhotos => new() { "four", "not-an-image", "too-large", "empty" };

    [Theory]
    [MemberData(nameof(BadPhotos))]
    public async Task Pod_WithBadPhotos_Is400InvalidPhoto_AndSavesNothing(string bad)
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);

        var photos = bad switch
        {
            "four" => Enumerable.Repeat(("a.jpg", JpegBytes), 4).ToArray(),
            // Named .jpg and sent as image/jpeg, but the bytes are text: the content decides.
            "not-an-image" => [("fake.jpg", "<html>hello</html>"u8.ToArray())],
            "too-large" => [("big.jpg", Image([0xFF, 0xD8, 0xFF, 0xE0], 5 * 1024 * 1024 + 1))],
            _ => [("empty.jpg", Array.Empty<byte>())],
        };

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/proof-of-delivery", PodForm(photos: photos)),
            HttpStatusCode.BadRequest, "trips.invalid_photo");
        Assert.Equal("picked-up", (await GetOkAsync(client, $"/api/trips/driver/{trip}")).GetProperty("stage").GetString());
    }

    // ── Stage, ownership, once per trip ───────────────────────────────────────────────────────

    [Fact]
    public async Task Pod_BeforePickup_Is409InvalidStep()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/proof-of-delivery", PodForm()),
            HttpStatusCode.Conflict, "trips.invalid_step", stage: "not-started");

        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/proof-of-delivery", PodForm()),
            HttpStatusCode.Conflict, "trips.invalid_step", stage: "started");
    }

    [Fact]
    public async Task Pod_OnACancelledTrip_Is409Cancelled()
    {
        var driver = await CreateDriverAsync(factory);
        var trip = await SaveTripAsync(driver, Today(), progress: t => t.Cancel(Guid.CreateVersion7(), "Postponed", DateTimeOffset.UtcNow));
        using var client = DriverClient(driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip.TripNumber}/proof-of-delivery", PodForm()),
            HttpStatusCode.Conflict, "trips.cancelled");
    }

    [Fact]
    public async Task Pod_OnAnotherDriversTrip_Is404()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        (await PickedUpAsync(trip, driver)).Dispose();
        using var other = DriverClient(await CreateDriverAsync(factory));

        await AssertProblemAsync(await PostAsync(other, $"/api/trips/{trip}/proof-of-delivery", PodForm()),
            HttpStatusCode.NotFound, "trips.not_found");
        await AssertProblemAsync(await other.GetAsync($"/api/trips/{trip}/proof-of-delivery"),
            HttpStatusCode.NotFound, "trips.not_found");
    }

    [Fact]
    public async Task Pod_SecondSubmission_Is409_AndTheFirstStays()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);
        await PostPodAsync(client, trip, PodForm(), HttpStatusCode.Created);

        await AssertProblemAsync(
            await PostAsync(client, $"/api/trips/{trip}/proof-of-delivery", PodForm(recipient: "Someone Else", photos: [("a.jpg", JpegBytes)])),
            HttpStatusCode.Conflict, "trips.proof_of_delivery_exists");

        var pod = await GetOkAsync(client, $"/api/trips/{trip}/proof-of-delivery");
        Assert.Equal("Pradeep Kumara", pod.GetProperty("recipientName").GetString());
        Assert.Equal(0, pod.GetProperty("photos").GetArrayLength());
    }

    // ── Completion needs it (KAN-318) ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Complete_WithoutPod_Is409PodRequired_AndWithItSucceeds()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/complete", new { endOdometerKm = 50_100 }),
            HttpStatusCode.Conflict, "trips.pod_required", stage: "picked-up");

        await PostPodAsync(client, trip, PodForm(), HttpStatusCode.Created);
        var completed = await PostOkAsync(client, $"/api/trips/{trip}/complete", new { endOdometerKm = 50_100 });

        Assert.Equal("completed", completed.GetProperty("status").GetString());
    }

    // ── Reading ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Coordinator_ReadsThePod_AndDownloadsAPhotoAsAnAttachment()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);
        var submitted = await PostPodAsync(client, trip, PodForm(photos: [("store.jpg", JpegBytes)]), HttpStatusCode.Created);
        var photoId = submitted.GetProperty("photos")[0].GetProperty("photoId").GetString();
        using var coordinator = ClientFor(factory, FleetSyncRoles.Coordinator);

        var pod = await GetOkAsync(coordinator, $"/api/trips/{trip}/proof-of-delivery");
        using var photo = await coordinator.GetAsync($"/api/trips/{trip}/proof-of-delivery/photos/{photoId}");

        Assert.Equal("Pradeep Kumara", pod.GetProperty("recipientName").GetString());
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", photo.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(JpegBytes, await photo.Content.ReadAsByteArrayAsync());

        // The driver downloads their own photo too; an unknown photo id is 404.
        using var mine = await client.GetAsync($"/api/trips/{trip}/proof-of-delivery/photos/{photoId}");
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        await AssertProblemAsync(await coordinator.GetAsync($"/api/trips/{trip}/proof-of-delivery/photos/{Guid.CreateVersion7()}"),
            HttpStatusCode.NotFound, "trips.proof_of_delivery_not_found");
    }

    [Fact]
    public async Task Photos_ComeBackInTheOrderTheDriverUploadedThem()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);
        string[] uploaded = ["load.webp", "store.jpg", "note.png"];
        var submitted = await PostPodAsync(client, trip,
            PodForm(photos: [(uploaded[0], WebpBytes), (uploaded[1], JpegBytes), (uploaded[2], PngBytes)]), HttpStatusCode.Created);
        using var coordinator = ClientFor(factory, FleetSyncRoles.Coordinator);

        var pod = await GetOkAsync(coordinator, $"/api/trips/{trip}/proof-of-delivery");

        static string[] Names(JsonElement p) =>
            [.. p.GetProperty("photos").EnumerateArray().Select(f => f.GetProperty("fileName").GetString()!)];
        Assert.Equal(uploaded, Names(submitted));
        Assert.Equal(uploaded, Names(pod));
    }

    [Fact]
    public async Task Get_BeforeSubmission_Is404PodNotFound()
    {
        var (trip, _, _, _, _) = await ScheduledTripAsync();
        using var coordinator = ClientFor(factory, FleetSyncRoles.Coordinator);

        await AssertProblemAsync(await coordinator.GetAsync($"/api/trips/{trip}/proof-of-delivery"),
            HttpStatusCode.NotFound, "trips.proof_of_delivery_not_found");
    }

    [Theory]
    [InlineData(FleetSyncRoles.Mechanic)]
    [InlineData(FleetSyncRoles.Customer)]
    [InlineData(FleetSyncRoles.Owner)]
    [InlineData(FleetSyncRoles.FleetAdministrator)]
    public async Task OtherRoles_CantReadThePod(string role)
    {
        using var client = ClientFor(factory, role);

        using var pod = await client.GetAsync("/api/trips/TRP-1/proof-of-delivery");
        using var photo = await client.GetAsync($"/api/trips/TRP-1/proof-of-delivery/photos/{Guid.CreateVersion7()}");

        Assert.Equal(HttpStatusCode.Forbidden, pod.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, photo.StatusCode);
    }

    [Theory]
    [InlineData(FleetSyncRoles.Coordinator)]
    [InlineData(FleetSyncRoles.Mechanic)]
    public async Task OnlyDrivers_SubmitAPod(string role)
    {
        using var client = ClientFor(factory, role);

        using var response = await PostAsync(client, "/api/trips/TRP-1/proof-of-delivery", PodForm());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task TheContract_TellsOtherModulesWhetherATripHasAPod()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = await PickedUpAsync(trip, driver);
        await using var scope = factory.Services.CreateAsyncScope();
        var tripId = (await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Trips.AsNoTracking()
            .SingleAsync(t => t.TripNumber == trip)).Id;
        var proofs = scope.ServiceProvider.GetRequiredService<ITripProofOfDelivery>();

        Assert.Null(await proofs.FindAsync(tripId));

        await PostPodAsync(client, trip, PodForm(condition: "some-missing", photos: [("a.jpg", JpegBytes)]), HttpStatusCode.Created);
        var summary = await proofs.FindAsync(tripId);

        Assert.NotNull(summary);
        Assert.Equal(trip, summary.TripNumber);
        Assert.Equal("some-missing", summary.CargoCondition);
        Assert.Equal(1, summary.PhotoCount);
        Assert.True(summary.HasSignature);
    }

    // ── Outside Development ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task WithoutRealStorage_SubmitAndPhotoDownload_Are503_AndNothingIsSaved()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        (await PickedUpAsync(trip, driver)).Dispose();

        // The store as registered outside Development: not available.
        await using var production = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITripEvidenceStore>();
            services.AddSingleton<ITripEvidenceStore>(new DraftTripEvidenceStore(Path.GetTempPath(), isAvailable: false));
        }));
        using var client = production.CreateClient();
        client.DefaultRequestHeaders.Authorization = DriverToken(driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/proof-of-delivery", PodForm(photos: [("a.jpg", JpegBytes)])),
            (HttpStatusCode)503, "trips.storage_unavailable");
        await AssertProblemAsync(await client.GetAsync($"/api/trips/{trip}/proof-of-delivery/photos/{Guid.CreateVersion7()}"),
            (HttpStatusCode)503, "trips.storage_unavailable");
        Assert.Equal("picked-up", (await GetOkAsync(client, $"/api/trips/driver/{trip}")).GetProperty("stage").GetString());
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Starts and picks up the trip; returns the driver's client.</summary>
    private async Task<HttpClient> PickedUpAsync(string trip, Guid driver)
    {
        var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });
        await PostOkAsync(client, $"/api/trips/{trip}/pickup", PickupForm());
        return client;
    }

    /// <summary>The proof of delivery step of the flow, with no photos.</summary>
    private static async Task DeliverAsync(HttpClient client, string trip) =>
        await PostPodAsync(client, trip, PodForm(), HttpStatusCode.Created);

    private static async Task<JsonElement> PostPodAsync(HttpClient client, string trip, MultipartFormDataContent form, HttpStatusCode expected)
    {
        using var response = await client.PostAsync($"/api/trips/{trip}/proof-of-delivery", form);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static MultipartFormDataContent PodForm(
        string recipient = "Pradeep Kumara", string condition = "all-received", string? signature = Signature,
        (string Name, byte[] Bytes)[]? photos = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(recipient), "recipientName" },
            { new StringContent(condition), "cargoCondition" },
            { new StringContent("Left at the side gate"), "notes" },
        };
        if (signature is not null)
        {
            form.Add(new StringContent(signature), "signature");
        }

        foreach (var (name, bytes) in photos ?? [])
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(file, "photos", name);
        }

        return form;
    }

    /// <summary>The magic bytes of a format, padded: the server checks the content, not the extension.</summary>
    private static byte[] Image(byte[] header, int size = 64)
    {
        var bytes = new byte[size];
        header.CopyTo(bytes, 0);
        return bytes;
    }

    private static async Task<JsonElement> GetOkAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private AuthenticationHeaderValue DriverToken(Guid userId)
    {
        var issuer = factory.Services.GetRequiredService<AccessTokenIssuer>();
        var user = new ApplicationUser { Id = userId, Email = "driver@example.com", FullName = "Test Driver" };
        return new AuthenticationHeaderValue("Bearer", issuer.Issue(user, [FleetSyncRoles.Driver]).Token);
    }
}
