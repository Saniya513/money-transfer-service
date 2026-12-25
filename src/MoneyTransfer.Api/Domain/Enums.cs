namespace MoneyTransfer.Api.Domain;

public enum UserRole { Customer, Admin }

public enum AccountType { Chequing, Savings }

public enum AccountStatus { Active, Frozen }

public enum TransactionKind { Deposit, Transfer }

/// <summary>
/// The life of a money movement. See the state diagram in the README.
/// Rejected: refused before any money moved (a record is kept so the user can see why).
/// OnHold: money has left the sender but waits for an admin before reaching the receiver.
/// Completed: money reached the receiver.
/// Reversed: an admin rejected a held transfer and the sender was refunded.
/// </summary>
public enum TransactionStatus { Completed, Rejected, OnHold, Reversed }
