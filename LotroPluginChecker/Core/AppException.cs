namespace LotroPluginChecker.Core;

/// <summary>
/// An expected error with a stable, translatable code. Unexpected exceptions are reported
/// separately so they are never silently presented as a normal application state.
/// </summary>
public sealed class AppException : Exception
{
    public AppException(string code, object? details = null, string? message = null, Exception? innerException = null)
        : base(message ?? code, innerException)
    {
        Code = code;
        Details = details;
    }

    public string Code { get; }

    public object? Details { get; }
}
