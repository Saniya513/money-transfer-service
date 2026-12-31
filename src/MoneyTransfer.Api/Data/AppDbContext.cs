using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>The name of the unique index that blocks double charges. Services catch violations of it by name.</summary>
    public const string IdempotencyIndex = "ux_transactions_created_by_idempotency_key";
    public const string AccountIdempotencyIndex = "ux_accounts_owner_idempotency_key";

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Money is stored as numeric(18,2): exact, with cents. Never float or double.
        builder.Properties<decimal>().HavePrecision(18, 2);
        // Enums are stored as readable text ("OnHold"), not numbers, so the database is easy to inspect.
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.Email).HasMaxLength(254);
            e.Property(u => u.FullName).HasMaxLength(100);
        });

        b.Entity<Account>(e =>
        {
            e.HasIndex(a => a.AccountNumber).IsUnique();
            e.Property(a => a.AccountNumber).HasMaxLength(10).IsFixedLength();
            e.Property(a => a.Currency).HasMaxLength(3).IsFixedLength();
            e.HasIndex(a => a.OwnerId);
            e.Property(a => a.IdempotencyKey).HasMaxLength(100);
            e.Property(a => a.ReviewNote).HasMaxLength(300);
            e.HasIndex(a => new { a.OwnerId, a.IdempotencyKey }).IsUnique()
                .HasFilter("idempotency_key IS NOT NULL").HasDatabaseName(AccountIdempotencyIndex);
            e.HasOne(a => a.Owner).WithMany(u => u.Accounts).HasForeignKey(a => a.OwnerId).OnDelete(DeleteBehavior.Restrict);
            // The last line of defence: even if the code had a bug, the database refuses a negative balance.
            e.ToTable(t => t.HasCheckConstraint("ck_accounts_balance_not_negative", "balance >= 0"));
        });

        var flagComparer = new ValueComparer<List<FlagReason>>(
            (x, y) => x!.SequenceEqual(y!),
            v => v.Aggregate(0, (h, r) => HashCode.Combine(h, r.GetHashCode())),
            v => v.ToList());

        b.Entity<Transaction>(e =>
        {
            e.HasIndex(t => new { t.CreatedById, t.IdempotencyKey }).IsUnique().HasDatabaseName(IdempotencyIndex);
            e.HasIndex(t => new { t.FromAccountId, t.CreatedAt });
            e.HasIndex(t => t.Status);
            e.Property(t => t.IdempotencyKey).HasMaxLength(100);
            e.Property(t => t.RequestHash).HasMaxLength(64);
            e.Property(t => t.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(t => t.Description).HasMaxLength(140);
            e.Property(t => t.StatusReason).HasMaxLength(300);
            e.Property(t => t.CheckedBy).HasMaxLength(40);
            e.Property(t => t.FlagReasons)
                .HasColumnType("jsonb")
                .HasConversion(
                    v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
                    v => JsonSerializer.Deserialize<List<FlagReason>>(v, JsonSerializerOptions.Web) ?? new List<FlagReason>())
                .Metadata.SetValueComparer(flagComparer);
            e.HasOne(t => t.FromAccount).WithMany().HasForeignKey(t => t.FromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.ToAccount).WithMany().HasForeignKey(t => t.ToAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(t => t.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_transactions_amount_positive", "amount > 0"));
        });

        b.Entity<LedgerEntry>(e =>
        {
            e.HasIndex(l => new { l.AccountId, l.Id });
            e.Property(l => l.Description).HasMaxLength(200);
            e.HasOne<Account>().WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Transaction).WithMany().HasForeignKey(l => l.TransactionId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(a => a.CreatedAt);
            e.HasIndex(a => new { a.ActorId, a.CreatedAt });
            e.Property(a => a.Action).HasMaxLength(50);
            e.Property(a => a.EntityType).HasMaxLength(50);
            e.Property(a => a.EntityId).HasMaxLength(100);
            e.Property(a => a.ActorEmail).HasMaxLength(254);
            e.Property(a => a.IpAddress).HasMaxLength(45);
            e.Property(a => a.Details).HasColumnType("jsonb");
        });
    }
}
