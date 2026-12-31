using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Contracts;

public record RegisterRequest(string Email, string Password, string FullName);
public record LoginRequest(string Email, string Password);
public record AuthResponse(string Token, DateTimeOffset ExpiresAt, UserResponse User);
public record UserResponse(Guid Id, string Email, string FullName, UserRole Role);

public record OpenAccountRequest(AccountType Type);
public record AccountResponse(Guid Id, string AccountNumber, AccountType Type, string Currency, decimal Balance, AccountStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt);
public record OpenAccountResult(AccountResponse Account, bool Replayed);
public record DepositRequest(decimal Amount, string? Description);

public record HistoryItem(
    long Id,
    Guid TransactionId,
    TransactionKind Kind,
    TransactionStatus Status,
    decimal Amount,
    decimal BalanceAfter,
    string Description,
    DateTimeOffset CreatedAt);

public record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public record TransferRequest(Guid FromAccountId, string ToAccountNumber, decimal Amount, string? Description);

public record TransactionResponse(
    Guid Id,
    TransactionKind Kind,
    TransactionStatus Status,
    decimal Amount,
    string Currency,
    string? FromAccountNumber,
    string ToAccountNumber,
    string? Description,
    IReadOnlyList<FlagReason> FlagReasons,
    string? StatusReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReviewedAt);

/// <summary>A service result plus whether it was a replay of an earlier request with the same Idempotency-Key.</summary>
public record MoneyResult(TransactionResponse Transaction, bool Replayed);

public record RejectRequest(string Reason);
public record AdminAccountResponse(Guid Id, string AccountNumber, AccountType Type, decimal Balance, AccountStatus Status, string OwnerEmail, string OwnerName, DateTimeOffset CreatedAt);
public record AuditLogResponse(long Id, Guid? ActorId, string? ActorEmail, string Action, string EntityType, string? EntityId, string? Details, string? IpAddress, DateTimeOffset CreatedAt);
