namespace Ledger.Services;

public class LedgerException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
    public virtual int Status => 400;
}

public sealed class NotFoundException(string message) : LedgerException("NOT_FOUND", message)
{
    public override int Status => 404;
}

public sealed class ValidationException(string message) : LedgerException("INVALID_INPUT", message);

public sealed class ConflictException(string code, string message) : LedgerException(code, message)
{
    public override int Status => 409;
}

/// <summary>Brief 1.5: paying more than due is 422, not 409.</summary>
public sealed class OverpaymentException(string message) : LedgerException("OVERPAYMENT", message)
{
    public override int Status => 422;
}
