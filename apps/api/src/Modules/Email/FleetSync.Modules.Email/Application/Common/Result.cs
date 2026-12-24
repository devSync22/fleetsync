using System.Diagnostics.CodeAnalysis;

namespace FleetSync.Modules.Email.Application.Common;

/// <summary>Outcome of an operation returning no value: success, or an <see cref="EmailError"/>.</summary>
internal readonly struct Result
{
    private Result(EmailError? error) => Error = error;

    public EmailError? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static Result Success() => new(null);

    public static implicit operator Result(EmailError error) => new(error);
}

/// <summary>Outcome of an operation returning <typeparamref name="T"/> on success, or an <see cref="EmailError"/>.</summary>
internal readonly struct Result<T>
{
    private Result(T? value, EmailError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public EmailError? Error { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static Result<T> Success(T value) => new(value, null);

    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(EmailError error) => new(default, error);
}
