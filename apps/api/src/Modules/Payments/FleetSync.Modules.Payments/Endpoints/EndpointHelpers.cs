using System.Security.Claims;
using System.Text.Json;
using FleetSync.Modules.Payments.Application.Common;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.Modules.Payments.Endpoints;

internal static class EndpointHelpers
{
    /// <summary>An RFC 9457 problem response with a stable "errorCode" (e.g. "payments.already_paid").</summary>
    public static ProblemHttpResult ToProblem(this PaymentError error)
    {
        var extensions = new Dictionary<string, object?> { ["errorCode"] = error.Code };
        foreach (var (key, value) in error.Extensions ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        return TypedResults.Problem(
            detail: error.Detail,
            statusCode: error.StatusCode,
            title: error.Title,
            extensions: extensions);
    }

    /// <summary>The signed-in user's id: the access token's "sub" claim.</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue("sub")
                   ?? throw new InvalidOperationException("The access token has no subject claim."));

    /// <summary>Runs the FluentValidation validator for <typeparamref name="T"/> before the handler.</summary>
    public static RouteHandlerBuilder WithValidation<T>(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<ValidationFilter<T>>().ProducesValidationProblem();
}

/// <summary>Endpoint filter: returns 400 with field errors when the argument is invalid (same shape as Orders).</summary>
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
        if (result.IsValid)
        {
            return await next(context);
        }

        var errors = result.Errors
            .GroupBy(e => string.Join('.', e.PropertyName.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

        return TypedResults.ValidationProblem(
            errors,
            title: "Some fields need attention",
            extensions: new Dictionary<string, object?> { ["errorCode"] = "validation_failed" });
    }
}
