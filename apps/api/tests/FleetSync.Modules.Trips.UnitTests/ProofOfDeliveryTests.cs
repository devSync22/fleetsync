using FleetSync.Modules.Trips.Application.ProofsOfDelivery;
using FleetSync.Modules.Trips.Domain;
using static FleetSync.Modules.Trips.UnitTests.TestData;

namespace FleetSync.Modules.Trips.UnitTests;

/// <summary>Proof of delivery rules (KAN-315/317): the domain step, the signature JSON and the photo content check.</summary>
public sealed class ProofOfDeliveryTests
{
    private static readonly EvidenceFile Photo = new("2026/12/a.jpg", "store.jpg", "image/jpeg", 1200);

    [Fact]
    public void Submit_DeliversTheTrip_AndKeepsThePhotoReferences()
    {
        var trip = PickedUp();

        var pod = ProofOfDelivery.Submit(trip, Driver, "  Pradeep Kumara ", DeliveredCargoCondition.AllReceived, " ", null, [Photo], Now);

        Assert.Equal(TripStage.Delivered, trip.Stage);
        Assert.Equal(Now, trip.DeliveredAt);
        Assert.Equal(trip.Id, pod.TripId);
        Assert.Equal("Pradeep Kumara", pod.RecipientName);
        Assert.Null(pod.Notes);
        Assert.Equal("2026/12/a.jpg", Assert.Single(pod.Photos).StorageKey);
        Assert.Equal(TripEventType.Delivered, trip.Events[^1].Type);
    }

    [Fact]
    public void Submit_NumbersThePhotosInUploadOrder()
    {
        var second = Photo with { StorageKey = "2026/12/b.png" };
        var third = Photo with { StorageKey = "2026/12/c.webp" };

        var pod = ProofOfDelivery.Submit(PickedUp(), Driver, "Pradeep", DeliveredCargoCondition.AllReceived, null, null, [Photo, second, third], Now);

        Assert.Equal([(1, "2026/12/a.jpg"), (2, "2026/12/b.png"), (3, "2026/12/c.webp")],
            pod.Photos.Select(p => (p.Position, p.StorageKey)));
    }

    [Fact]
    public void Submit_BeforePickup_IsAnInvalidStep()
    {
        var trip = Started();

        var error = Assert.Throws<TripRuleException>(() =>
            ProofOfDelivery.Submit(trip, Driver, "Pradeep", DeliveredCargoCondition.AllReceived, null, null, [], Now));

        Assert.Equal(TripErrorCodes.InvalidStep, error.Code);
        Assert.Null(trip.DeliveredAt);
    }

    [Fact]
    public void Submit_WithMoreThanThreePhotos_IsRefused() =>
        Assert.Throws<ArgumentException>(() => ProofOfDelivery.Submit(
            PickedUp(), Driver, "Pradeep", DeliveredCargoCondition.Damaged, null, null, [Photo, Photo, Photo, Photo], Now));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("""{"paths":["M10 20 L30 40","m1,2 l-3.5,4 z"],"padWidth":320,"padHeight":160,"signedAt":"2026-12-12T05:12:00+05:30"}""")]
    public void Signature_ValidOrAbsent_Parses(string? json)
    {
        Assert.True(SignatureJson.TryParse(json, out var signature, out _));

        if (!string.IsNullOrEmpty(json))
        {
            Assert.Equal(2, signature!.Paths.Count);
            Assert.Equal(TimeSpan.Zero, signature.SignedAt.Offset);
        }
    }

    [Theory]
    [InlineData("{oops")]
    [InlineData("""{"paths":[],"padWidth":320,"padHeight":160,"signedAt":"2026-12-12T05:12:00Z"}""")]
    [InlineData("""{"paths":["M10 20 <script>"],"padWidth":320,"padHeight":160,"signedAt":"2026-12-12T05:12:00Z"}""")]
    [InlineData("""{"paths":["M10 20"],"padWidth":0,"padHeight":160,"signedAt":"2026-12-12T05:12:00Z"}""")]
    [InlineData("""{"paths":["M10 20"],"padWidth":320,"padHeight":160}""")]
    public void Signature_Invalid_IsRefusedWithAMessage(string json)
    {
        Assert.False(SignatureJson.TryParse(json, out var signature, out var error));
        Assert.Null(signature);
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 }, "image/png")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 0, 0, 0, 0x57, 0x45, 0x42, 0x50 }, "image/webp")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 0, 0, 0, 0x57, 0x41, 0x56, 0x45 }, null)] // RIFF WAVE audio
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67 }, null)] // "<svg"
    [InlineData(new byte[] { }, null)]
    public async Task Photos_AreRecognisedByTheirBytes(byte[] bytes, string? contentType)
    {
        using var stream = new MemoryStream(bytes);

        var detected = await EvidencePhotos.DetectAsync(stream, CancellationToken.None);

        Assert.Equal(contentType, detected?.ContentType);
    }

    [Theory]
    [InlineData("../../etc/passwd.jpg", ".jpg", "passwd.jpg")]
    [InlineData("IMG_2041.HEIC", ".png", "IMG_2041.png")]
    [InlineData("<>:.jpg", ".jpg", "photo.jpg")]
    public void FileNames_AreCleaned_AndGetTheDetectedExtension(string name, string extension, string expected) =>
        Assert.Equal(expected, EvidencePhotos.CleanFileName(name, extension));
}
