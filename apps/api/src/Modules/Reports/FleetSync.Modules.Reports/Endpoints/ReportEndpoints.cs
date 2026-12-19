using System.Security.Claims;
using System.Text.Json;
using FleetSync.Modules.Reports.Application;
using FleetSync.Modules.Reports.Application.Common;
using FleetSync.Modules.Reports.Application.Exports;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.Modules.Reports.Endpoints;

/// <summary>Operational reports and their exports (reports-plan.md §3). Coordinators only.</summary>
internal static class ReportEndpoints
{
    public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/options", GetOptionsAsync)
            .WithName("GetReportOptions")
            .WithSummary("The home bases and customers the report filters offer");

        group.MapGet("/exports", ListExportsAsync)
            .WithName("ListReportExports")
            .WithSummary("Recent exports, newest first (limit: default 5, max 50)")
            .WithValidation<ExportListQuery>();

        group.MapPost("/exports", CreateExportAsync)
            .WithName("CreateReportExport")
            .WithSummary("Generate a report and keep it as a PDF or Excel file")
            .WithValidation<CreateExportRequest>();

        group.MapGet("/exports/{id:guid}/file", DownloadAsync)
            .WithName("DownloadReportExport")
            .WithSummary("The exported file, as it was exported");

        group.MapGet("/{type}", GenerateAsync)
            .WithName("GenerateReport")
            .WithSummary("A report for a period: trip-summary, vehicle-utilisation, driver-activity or orders-payments")
            .WithValidation<ReportQuery>();

        return group;
    }

    private static async Task<Ok<ReportOptionsResponse>> GetOptionsAsync(ReportService reports, CancellationToken cancellationToken) =>
        TypedResults.Ok(await reports.GetOptionsAsync(cancellationToken));

    private static async Task<Results<Ok<ReportResponse>, ProblemHttpResult>> GenerateAsync(
        string type, [AsParameters] ReportQuery query, ClaimsPrincipal user, ReportService reports,
        CancellationToken cancellationToken)
    {
        var result = await reports.GenerateAsync(type, query, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Ok<IReadOnlyList<ReportExportResponse>>> ListExportsAsync(
        [AsParameters] ExportListQuery query, ReportExportService exports, CancellationToken cancellationToken) =>
        TypedResults.Ok(await exports.ListAsync(query.Limit, cancellationToken));

    private static async Task<Created<ReportExportResponse>> CreateExportAsync(
        CreateExportRequest request, ClaimsPrincipal user, ReportExportService exports, CancellationToken cancellationToken)
    {
        var export = await exports.CreateAsync(request, user.GetUserId(), cancellationToken);
        return TypedResults.Created($"{ReportsModule.RoutePrefix}/exports/{export.Id}/file", export);
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> DownloadAsync(
        Guid id, ReportExportService exports, CancellationToken cancellationToken)
    {
        var result = await exports.GetFileAsync(id, cancellationToken);
        return result.IsSuccess
            ? TypedResults.File(result.Value.Content, result.Value.ContentType, result.Value.FileName)
            : result.Error.ToProblem();
    }
}

/// <summary>Same response conventions as the other modules, so the web handles them the same way.</summary>
internal static class EndpointHelpers
{
    /// <summary>A <see cref="ReportError"/> as an RFC 9457 problem with "errorCode".</summary>
    public static ProblemHttpResult ToProblem(this ReportError error) =>
        TypedResults.Problem(
            detail: error.Detail,
            statusCode: error.StatusCode,
            title: error.Title,
            extensions: new Dictionary<string, object?> { ["errorCode"] = error.Code });

    /// <summary>The signed-in user's id: the access token's "sub" claim.</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue("sub")
                   ?? throw new InvalidOperationException("The access token has no subject claim."));

    /// <summary>Runs the FluentValidation validator for <typeparamref name="T"/> before the handler.</summary>
    public static RouteHandlerBuilder WithValidation<T>(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<ValidationFilter<T>>().ProducesValidationProblem();

    internal static ValidationProblem ToValidationProblem(FluentValidation.Results.ValidationResult result)
    {
        var errors = result.Errors
            .GroupBy(e => string.Join('.', e.PropertyName.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

        return TypedResults.ValidationProblem(
            errors,
            title: "Some fields need attention",
            extensions: new Dictionary<string, object?> { ["errorCode"] = "validation_failed" });
    }
}

/// <summary>Endpoint filter: returns 400 with field errors when the argument is invalid.</summary>
internal sealed class ValidationFilter<T> : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var argument = context.Arguments.OfType<T>().FirstOrDefault();
        if (argument is null)
        {
            return await next(context);
        }

        var validator = context.HttpContext.RequestServices.GetRequiredService<IValidator<T>>();
        var result = await validator.ValidateAsync(argument, context.HttpContext.RequestAborted);
        return result.IsValid ? await next(context) : EndpointHelpers.ToValidationProblem(result);
    }
}
