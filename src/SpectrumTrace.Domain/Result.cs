using System.Diagnostics.CodeAnalysis;

namespace SpectrumTrace.Domain;

/// <summary>A failure the user can act on. <paramref name="Field"/> names the input at fault, if there is one.</summary>
public sealed record Error(string Message, string? Field = null);

/// <summary>The outcome of an operation that can fail for expected reasons. Bugs and I/O faults still throw.</summary>
public sealed class Result<T> {
    private Result(T? value, Error? error) {
        Value = value;
        Error = error;
    }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public Error? Error { get; }

    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(Error error) => new(default, error);
}
