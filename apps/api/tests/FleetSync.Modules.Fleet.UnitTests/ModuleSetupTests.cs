using System.Text.Json;
using System.Text.Json.Serialization;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using FleetSync.Modules.Fleet.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace FleetSync.Modules.Fleet.UnitTests;

public sealed class ModuleSetupTests
{
    private static FleetDbContext NewContext()
    {
        // Builds the model only; nothing connects to this database.
        var options = new DbContextOptionsBuilder<FleetDbContext>();
        FleetDbContextOptions.Configure(options, "Host=localhost;Database=unused");
        return new FleetDbContext(options.Options);
    }

    [Fact]
    public void Tables_LiveInTheFleetSchema()
    {
        using var context = NewContext();

        Assert.Equal("fleet", context.Model.GetDefaultSchema());
    }

    [Theory]
    [InlineData("auth")]
    [InlineData("storage")]
    [InlineData("realtime")]
    [InlineData("extensions")]
    [InlineData("public")]
    public void Schema_IsNotReservedBySupabaseOrShared(string reserved) =>
        Assert.NotEqual(FleetDbContext.Schema, reserved);

    [Fact]
    public void Keys_AreNeverGeneratedByTheDatabase()
    {
        using var context = NewContext();

        // A reading added to a loaded vehicle must be INSERTed, not UPDATEd (same rule as Orders).
        foreach (var entity in context.Model.GetEntityTypes())
        {
            var key = Assert.Single(entity.FindPrimaryKey()!.Properties);
            Assert.Equal(ValueGenerated.Never, key.ValueGenerated);
        }
    }

    [Fact]
    public void Enums_AreStoredAsText()
    {
        using var context = NewContext();
        var vehicle = context.Model.FindEntityType(typeof(Domain.Vehicle))!;

        Assert.Equal(typeof(string), vehicle.FindProperty(nameof(Domain.Vehicle.Status))!.GetProviderClrType());
        Assert.Equal(typeof(string), vehicle.FindProperty(nameof(Domain.Vehicle.VehicleType))!.GetProviderClrType());
    }

    [Theory]
    [InlineData(VehicleType.Light5t, "\"light-5\"")]
    [InlineData(VehicleType.Heavy9t, "\"heavy-9\"")]
    [InlineData(VehicleType.Heavy14t, "\"heavy-14\"")]
    public void VehicleType_JsonMatchesTheQuotationValues(VehicleType type, string json)
    {
        // The host's enum converter (kebab-case) with the pinned names.
        var options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
        };

        Assert.Equal(json, JsonSerializer.Serialize(type, options));
    }

    [Fact]
    public void Seeds_HaveUniquePlates_AndFitTheirType()
    {
        var vehicles = DevVehiclesSeeder.Build(DateTimeOffset.UtcNow).ToList();

        Assert.Equal(DevVehicleSeeds.Vehicles.Count, vehicles.Count);
        Assert.Equal(vehicles.Count, vehicles.Select(v => v.Plate).Distinct().Count());
        Assert.All(vehicles, v =>
        {
            var expected = v.CapacityTonnes switch
            {
                <= 5 => VehicleType.Light5t,
                <= 9 => VehicleType.Heavy9t,
                _ => VehicleType.Heavy14t,
            };
            Assert.Equal(expected, v.VehicleType);
            Assert.Single(v.Readings);
        });
    }
}
