namespace FleetSync.Modules.Fleet.Domain;

/// <summary>
/// A Fleet domain rule was broken (e.g. an odometer reading lower than the latest). Services check the rule first
/// and return an error; this exception is the domain's last line of defence.
/// </summary>
internal sealed class FleetRuleException(string code, string message) : InvalidOperationException(message)
{
    /// <summary>One of <see cref="Contracts.FleetErrorCodes"/>.</summary>
    public string Code { get; } = code;
}
