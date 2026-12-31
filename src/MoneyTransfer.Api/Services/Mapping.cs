using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Services;

public static class Mapping
{
    public static AccountResponse ToResponse(this Account a) =>
        new(a.Id, a.AccountNumber, a.Type, a.Currency, a.Balance, a.Status, a.CreatedAt, a.ClosedAt, a.ReviewNote, a.ReviewedAt);

    public static UserResponse ToResponse(this User u) => new(u.Id, u.Email, u.FullName, u.Role);

    /// <summary>Needs FromAccount and ToAccount loaded (or passed in).</summary>
    public static TransactionResponse ToResponse(this Transaction t, Account? from = null, Account? to = null) =>
        new(t.Id, t.Kind, t.Status, t.Amount, t.Currency,
            (from ?? t.FromAccount)?.AccountNumber,
            (to ?? t.ToAccount)?.AccountNumber ?? "",
            t.Description, t.FlagReasons, t.StatusReason, t.CreatedAt, t.ReviewedAt);
}
