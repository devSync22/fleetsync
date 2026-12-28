using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Domain;
using FluentValidation;
using Microsoft.AspNetCore.Http;

namespace FleetSync.Modules.Trips.Application.ProofsOfDelivery;

// Proof of delivery (trips-driver-module-plan.md §4, KAN-315/317/318). Enums go out as kebab-case ("all-received").

/// <summary>
/// POST /{tripNumber}/proof-of-delivery, multipart. Properties, not a positional record: the form mapper treats every
/// constructor parameter as required. <see cref="Signature"/> is the app's PodSignature as JSON text (DI-35).
/// </summary>
internal sealed class ProofOfDeliveryForm
{
    public string? RecipientName { get; init; }

    public string? CargoCondition { get; init; }

    public string? Notes { get; init; }

    public string? Signature { get; init; }

    public static readonly IReadOnlyDictionary<string, DeliveredCargoCondition> Conditions =
        new Dictionary<string, DeliveredCargoCondition>(StringComparer.Ordinal)
        {
            ["all-received"] = DeliveredCargoCondition.AllReceived,
            ["some-missing"] = DeliveredCargoCondition.SomeMissing,
            ["damaged"] = DeliveredCargoCondition.Damaged,
        };
}

internal sealed class ProofOfDeliveryFormValidator : AbstractValidator<ProofOfDeliveryForm>
{
    public ProofOfDeliveryFormValidator()
    {
        RuleFor(f => f.RecipientName).Must(v => v?.Trim().Length is >= 2 and <= 80)
            .WithMessage("Enter the name of the person who received the cargo (2–80 characters).");
        RuleFor(f => f.CargoCondition).Must(v => v is not null && ProofOfDeliveryForm.Conditions.ContainsKey(v))
            .WithMessage("Choose all-received, some-missing or damaged.");
        RuleFor(f => f.Notes).MaximumLength(500);
        RuleFor(f => f.Signature).Must(v => SignatureJson.TryParse(v, out _, out _))
            .WithMessage((form, v) => SignatureJson.TryParse(v, out var _, out var error) ? string.Empty : error);
    }
}

/// <summary>The signature's JSON text, checked as plan §4 says: stroke paths only, so nothing can carry script.</summary>
internal static partial class SignatureJson
{
    private const int MaxPaths = 200;
    private const int MaxPathLength = 4000;
    private const int MaxPad = 2000;

    /// <summary>Null or blank is "no signature" (it is optional) and parses to null.</summary>
    public static bool TryParse(string? json, out DeliverySignature? signature, out string error)
    {
        signature = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        SignatureDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<SignatureDto>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            error = "The signature isn't valid JSON.";
            return false;
        }

        if (dto?.Paths is not { Count: > 0 and <= MaxPaths } paths)
        {
            error = $"The signature needs 1–{MaxPaths} strokes.";
            return false;
        }

        if (paths.Any(p => string.IsNullOrEmpty(p) || p.Length > MaxPathLength || !PathPattern().IsMatch(p)))
        {
            error = "A signature stroke has characters a drawn path can't contain.";
            return false;
        }

        if (dto.PadWidth is < 1 or > MaxPad || dto.PadHeight is < 1 or > MaxPad || dto.SignedAt is null)
        {
            error = $"The signature needs padWidth and padHeight (1–{MaxPad}) and signedAt.";
            return false;
        }

        signature = new DeliverySignature
        {
            Paths = paths, PadWidth = dto.PadWidth, PadHeight = dto.PadHeight, SignedAt = dto.SignedAt.Value.ToUniversalTime(),
        };
        return true;
    }

    [GeneratedRegex("^[MmLlHhVvCcSsQqTtZz0-9.,\\- ]+$")]
    private static partial Regex PathPattern();

    private sealed record SignatureDto(List<string>? Paths, int PadWidth, int PadHeight, DateTimeOffset? SignedAt);
}

/// <summary>An uploaded photo, decoupled from ASP.NET Core's IFormFile (same idea as Auth's applications).</summary>
internal sealed record UploadedPhoto(string FileName, long Length, Func<Stream> OpenReadStream);

/// <summary>Delivery photo rules (plan §4): at most 3, each at most 5 MB, JPEG, PNG or WebP by content.</summary>
internal static class EvidencePhotos
{
    public const long MaxBytes = 5 * 1024 * 1024;

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The real type from the first bytes ("magic bytes"), never the file name or the client's Content-Type.</summary>
    public static async Task<(string ContentType, string Extension)?> DetectAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[12];
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        var bytes = header.AsSpan(0, read);

        if (bytes.StartsWith(Jpeg))
        {
            return ("image/jpeg", ".jpg");
        }

        if (bytes.StartsWith(Png))
        {
            return ("image/png", ".png");
        }

        // RIFF....WEBP
        return read == 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..].SequenceEqual("WEBP"u8)
            ? ("image/webp", ".webp")
            : null;
    }

    /// <summary>Path and odd characters stripped; only shown back to clients as the download name.</summary>
    public static string CleanFileName(string fileName, string extension)
    {
        var name = Path.GetFileNameWithoutExtension(fileName.Replace('\\', '/'));
        var cleaned = new string(name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ').ToArray()).Trim();
        return (cleaned.Length == 0 ? "photo" : cleaned[..Math.Min(cleaned.Length, 100)]) + extension;
    }
}

internal sealed record ProofOfDeliveryResponse(
    Guid Id,
    Guid TripId,
    string TripNumber,
    string RecipientName,
    DeliveredCargoCondition CargoCondition,
    string? Notes,
    SignatureResponse? Signature,
    IReadOnlyList<EvidencePhotoResponse> Photos,
    DateTimeOffset SubmittedAt,
    SubmittedByResponse SubmittedBy,
    TripStage TripStage);

internal sealed record SignatureResponse(IReadOnlyList<string> Paths, int PadWidth, int PadHeight, DateTimeOffset SignedAt);

/// <param name="PhotoId">Download it from GET /{tripNumber}/proof-of-delivery/photos/{photoId}.</param>
internal sealed record EvidencePhotoResponse(Guid PhotoId, string FileName, string ContentType, long SizeBytes);

internal sealed record SubmittedByResponse(Guid UserId, string? Name);

/// <summary>A delivery photo to stream back to an authorised reader.</summary>
internal sealed record EvidenceDownload(Stream Content, string ContentType, string FileName);

internal static class ProofOfDeliveryErrors
{
    public static TripError AlreadySubmitted(Trip trip) => new(
        TripErrorCodes.ProofOfDeliveryExists, StatusCodes.Status409Conflict, "Proof of delivery already sent",
        $"The proof of delivery for {trip.TripNumber} was already submitted; it can't be changed.");

    public static TripError NotFound(string tripNumber) => new(
        TripErrorCodes.ProofOfDeliveryNotFound, StatusCodes.Status404NotFound, "No proof of delivery",
        $"{tripNumber} has no proof of delivery yet.");

    public static TripError PhotoNotFound(string tripNumber) => new(
        TripErrorCodes.ProofOfDeliveryNotFound, StatusCodes.Status404NotFound, "Photo not found",
        $"That photo isn't part of the proof of delivery for {tripNumber}.");

    public static TripError InvalidPhoto(string detail) => new(
        TripErrorCodes.InvalidPhoto, StatusCodes.Status400BadRequest, "Photo not accepted", detail);

    public static readonly TripError StorageUnavailable = new(
        TripErrorCodes.StorageUnavailable, StatusCodes.Status503ServiceUnavailable, "Photo storage unavailable",
        "Delivery photos can't be stored on this server yet, so proof of delivery can't be sent or read here.");

    public static TripError TooManyPhotos(int count) => InvalidPhoto(
        $"Send at most {ProofOfDelivery.MaxPhotos} photos; {count.ToString(CultureInfo.InvariantCulture)} were sent.");
}
