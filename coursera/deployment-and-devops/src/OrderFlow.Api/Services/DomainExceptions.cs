namespace OrderFlow.Api.Services;

/// <summary>Base class for expected business failures that map to a 4xx ProblemDetails response.</summary>
public abstract class DomainException : Exception
{
    protected DomainException(string message, string code) : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

public sealed class NotFoundException : DomainException
{
    public NotFoundException(string entity, object id)
        : base($"{entity} {id} was not found.", "not_found")
    {
    }
}

public sealed class ForbiddenException : DomainException
{
    public ForbiddenException(string message) : base(message, "forbidden")
    {
    }
}

public sealed class UnauthorizedException : DomainException
{
    public UnauthorizedException(string message) : base(message, "unauthorized")
    {
    }
}

public sealed class ConflictException : DomainException
{
    public ConflictException(string message, string code = "conflict") : base(message, code)
    {
    }
}

public sealed class BusinessRuleException : DomainException
{
    public BusinessRuleException(string message) : base(message, "business_rule")
    {
    }
}
