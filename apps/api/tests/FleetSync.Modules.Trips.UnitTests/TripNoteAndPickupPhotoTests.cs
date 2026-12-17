using FleetSync.Modules.Trips.Domain;
using static FleetSync.Modules.Trips.UnitTests.TestData;

namespace FleetSync.Modules.Trips.UnitTests;

/// <summary>Trip notes and pickup photos (plan §4, DI-43): the domain's own guards.</summary>
public sealed class TripNoteAndPickupPhotoTests
{
    private static readonly EvidenceFile Photo = new("2026/12/a.jpg", "pallets.jpg", "image/jpeg", 1200);

    [Fact]
    public void Note_OnATripInProgress_IsTrimmedAndStamped()
    {
        var trip = Started();

        var note = TripNote.Add(trip, Driver, "  Gate closed  ", Now);

        Assert.Equal((trip.Id, "Gate closed", Driver, Now), (note.TripId, note.Text, note.CreatedByUserId, note.CreatedAt));
    }

    [Fact]
    public void Note_BeforeTheTripStarts_IsAnInvalidStep() =>
        Assert.Equal(TripErrorCodes.InvalidStep,
            Assert.Throws<TripRuleException>(() => TripNote.Add(Assigned(), Driver, "Running late", Now)).Code);

    [Fact]
    public void Note_ByAnotherDriver_IsRefused() =>
        Assert.Throws<InvalidOperationException>(() => TripNote.Add(Started(), Guid.CreateVersion7(), "Hi", Now));

    [Fact]
    public void Note_Blank_IsRefused() =>
        Assert.Throws<ArgumentException>(() => TripNote.Add(Started(), Driver, "   ", Now));

    [Fact]
    public void Note_Over500Characters_IsRefused() =>
        Assert.Throws<ArgumentException>(() => TripNote.Add(Started(), Driver, new string('a', TripNote.MaxLength + 1), Now));

    [Fact]
    public void PickupPhotos_AreNumberedInUploadOrder()
    {
        var trip = Started();

        var photos = TripPickupPhoto.ForPickup(trip, [Photo, Photo with { StorageKey = "2026/12/b.png" }], Now);

        Assert.Equal([(1, "2026/12/a.jpg"), (2, "2026/12/b.png")], photos.Select(p => (p.Position, p.StorageKey)));
        Assert.All(photos, p => Assert.Equal(trip.Id, p.TripId));
    }

    [Fact]
    public void PickupPhotos_MoreThanThree_AreRefused() =>
        Assert.Throws<ArgumentException>(() => TripPickupPhoto.ForPickup(Started(), [Photo, Photo, Photo, Photo], Now));
}
