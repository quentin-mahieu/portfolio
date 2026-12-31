namespace ClientApp.Services;

/// <summary>
/// Raised by <see cref="ProductApiClient"/> when the inventory API cannot be reached, answers with an
/// error status, times out, or returns malformed JSON. The message is written for the end user;
/// the technical detail is logged by the client.
/// </summary>
public sealed class ApiException : Exception
{
    public ApiException(string message)
        : base(message)
    {
    }

    public ApiException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
