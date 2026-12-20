using System.Text.Json;

namespace FleetSync.Modules.Orders.Application.Common;

/// <summary>Enum values as the API writes them ("PendingReview" → "pending-review"), for contracts and events.</summary>
internal static class ApiValues
{
    public static string Kebab<T>(T value)
        where T : struct, Enum =>
        JsonNamingPolicy.KebabCaseLower.ConvertName(value.ToString());
}
