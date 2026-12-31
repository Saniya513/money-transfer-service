using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Contracts;

public record RegisterRequest(string Email, string Password, string FullName);
public record LoginRequest(string Email, string Password);
public record AuthResponse(string Token, DateTimeOffset ExpiresAt, UserResponse User);
public record UserResponse(Guid Id, string Email, string FullName, UserRole Role);

public record OpenAccountRequest(AccountType Type);
public record AccountResponse(Guid Id, string AccountNumber, AccountType Type, string Currency, decimal Balance, AccountStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt, string? ReviewNote, DateTimeOffset? ReviewedAt);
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

/// <summary>One money movement on this account's ledger.</summary>
public record LedgerLine(decimal Amount, decimal BalanceAfter, string Description, DateTimeOffset CreatedAt);

/// <summary>
/// One deposit or transfer, as the owner of one account sees it. Only this account's side: the other
/// account appears as a number, with nothing else about its owner. Fraud reasons use the customer
/// wording and are shown to the sender only.
/// </summary>
public record AccountTransactionDetails(
    Guid TransactionId,
    TransactionKind Kind,
    TransactionStatus Status,
    bool Incoming,
    decimal Amount,
    string Currency,
    string? FromAccountNumber,
    string ToAccountNumber,
    string? Description,
    string? StatusReason,
    IReadOnlyList<FlagReason> Reasons,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReviewedAt,
    IReadOnlyList<LedgerLine> Entries);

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

/// <summary>A transfer in the admin review queue, with the names of both customers.</summary>
public record AdminTransferResponse(
    Guid Id, TransactionStatus Status, decimal Amount, string Currency,
    string FromAccountNumber, string ToAccountNumber, string SenderName, string ReceiverName,
    string? Description, IReadOnlyList<FlagReason> FlagReasons, string? StatusReason, string? CheckedBy,
    DateTimeOffset CreatedAt, DateTimeOffset? ReviewedAt);

/// <summary>One side of a transfer, as the review team sees it.</summary>
public record ReviewParty(
    Guid AccountId, string AccountNumber, AccountType Type, AccountStatus Status, decimal Balance,
    DateTimeOffset AccountOpenedAt, string OwnerName, string OwnerEmail, DateTimeOffset CustomerSince);

/// <summary>Everything an admin needs to decide on one held transfer.</summary>
public record AdminTransferDetails(
    AdminTransferResponse Transfer,
    ReviewParty Sender,
    ReviewParty Receiver,
    string? ReviewedByEmail,
    int SenderTransfersLast24h,
    decimal SenderSentLast24h,
    IReadOnlyList<AdminTransferResponse> EarlierBetweenThem);
public record AdminAccountResponse(Guid Id, string AccountNumber, AccountType Type, decimal Balance, AccountStatus Status, string OwnerEmail, string OwnerName, DateTimeOffset CreatedAt);
public record AuditLogResponse(long Id, Guid? ActorId, string? ActorEmail, string Action, string EntityType, string? EntityId, string? Details, string? IpAddress, DateTimeOffset CreatedAt);
