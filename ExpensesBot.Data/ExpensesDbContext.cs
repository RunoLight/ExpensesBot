using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

public sealed class ExpensesDbContext(
    DbContextOptions<ExpensesDbContext> options)
    : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<RecurringTransaction> RecurringTransactions => Set<RecurringTransaction>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<Reserve> Reserves => Set<Reserve>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<TransactionTag> TransactionTags => Set<TransactionTag>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();
    public DbSet<Wallet> Wallets => Set<Wallet>();
    public DbSet<WalletMember> WalletMembers => Set<WalletMember>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<Feedback> Feedback => Set<Feedback>();
    public DbSet<UserActivity> UserActivities => Set<UserActivity>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetValuation> AssetValuations => Set<AssetValuation>();
    public DbSet<SecurityQuote> SecurityQuotes => Set<SecurityQuote>();
    public DbSet<WalletSettlement> WalletSettlements => Set<WalletSettlement>();
    public DbSet<Liability> Liabilities => Set<Liability>();
    public DbSet<NetWorthSnapshot> NetWorthSnapshots => Set<NetWorthSnapshot>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<DeviceLogin> DeviceLogins => Set<DeviceLogin>();
    public DbSet<ProcessedCallback> ProcessedCallbacks => Set<ProcessedCallback>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RaiseVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RaiseVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// UPDATE … SET "Version" = 8 WHERE "Id" = 1 AND "Version" = 7: no row matches when someone else
    /// wrote first, and EF Core throws <see cref="DbUpdateConcurrencyException"/>.
    /// </summary>
    private void RaiseVersions()
    {
        foreach (var entry in ChangeTracker.Entries<IVersioned>())
        {
            if (entry.State != EntityState.Modified)
                continue;

            var version = entry.Property(x => x.Version);
            version.CurrentValue = version.OriginalValue + 1;
        }
    }

    /// <summary>
    /// Lower-cases text in SQL for any script (SQLite's own lower() only folds ASCII);
    /// see <see cref="TextFoldingInterceptor"/>. On PostgreSQL it is the built-in lower(),
    /// which already knows every script. Only usable inside LINQ queries.
    /// </summary>
    public static string? Fold(string? value) =>
        throw new NotSupportedException($"{nameof(Fold)} can only be used in database queries.");

    /// <summary>
    /// SQLite or PostgreSQL, whichever <see cref="DatabaseSetup"/> was told to open.
    /// </summary>
    public const string PostgresProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";

    /// <summary>
    /// Every DateTime here is UTC, but SQLite keeps no kind: read back, they would be Unspecified and
    /// serialize without the "Z" ("…T17:42:08" instead of "…T17:42:08Z"). Marking them UTC on read
    /// makes what was just written and what is read later look the same. PostgreSQL's
    /// "timestamp with time zone" accepts nothing but UTC, so the mark is needed on the way in too.
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    private sealed class UtcDateTimeConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.AddInterceptors(TextFoldingInterceptor.Instance);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var fold = modelBuilder.HasDbFunction(typeof(ExpensesDbContext).GetMethod(nameof(Fold))!);
        if (Database.ProviderName == PostgresProvider)
            fold.HasTranslation(args => new Microsoft.EntityFrameworkCore.Query.SqlExpressions.SqlFunctionExpression(
                "lower", args, nullable: true, argumentsPropagateNullability: [true], typeof(string), null));
        else
            fold.HasName(TextFoldingInterceptor.FunctionName);

        foreach (var type in modelBuilder.Model.GetEntityTypes().Where(t => typeof(IVersioned).IsAssignableFrom(t.ClrType)).ToList())
            modelBuilder.Entity(type.ClrType).Property(nameof(IVersioned.Version)).IsConcurrencyToken();

        modelBuilder.Entity<ProcessedCallback>(callback =>
        {
            callback.Property(x => x.Id).HasMaxLength(ProcessedCallback.MaxIdLength);
            callback.HasIndex(x => x.CreatedAtUtc);
        });

        // A wallet's categories go with the wallet; its transactions are moved to
        // their authors' own categories first (WalletBooks.MoveToPersonalAsync).
        modelBuilder.Entity<Category>()
            .HasOne(x => x.Wallet)
            .WithMany()
            .HasForeignKey(x => x.WalletId)
            .OnDelete(DeleteBehavior.Cascade);

        // A wallet's budgets and goals go with it. Its recurring rules are handed
        // back to their creators first (WalletBooks.MoveToPersonalAsync).
        modelBuilder.Entity<Budget>().HasOne(x => x.Wallet).WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Goal>().HasOne(x => x.Wallet).WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Reserve>(reserve =>
        {
            reserve.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            reserve.HasOne(x => x.Wallet).WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Cascade);
            reserve.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
            reserve.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
            reserve.Property(x => x.Name).HasMaxLength(Reserve.MaxNameLength);
            reserve.Property(x => x.Currency).HasMaxLength(3);
            reserve.HasIndex(x => x.NextDueDate);
        });
        modelBuilder.Entity<RecurringTransaction>().HasOne(x => x.Wallet).WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<RecurringTransaction>().HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<RecurringTransaction>().HasIndex(x => new { x.IsActive, x.NextRunDate });

        // Capital: a wallet's assets and debts go with it, like its accounts.
        modelBuilder.Entity<Asset>(asset =>
        {
            asset.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            asset.HasOne(x => x.Wallet).WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Cascade);
            asset.HasMany(x => x.Valuations).WithOne(x => x.Asset).HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Cascade);
            asset.Property(x => x.Name).HasMaxLength(Asset.MaxNameLength);
            asset.Property(x => x.Ticker).HasMaxLength(Asset.MaxTickerLength);
            asset.HasIndex(x => x.Ticker);
            asset.Property(x => x.Currency).HasMaxLength(3);
        });

        modelBuilder.Entity<WalletSettlement>(settlement =>
        {
            // Settlements go with their wallet; the members' ids stay plain numbers (a member who left
            // simply drops out of the count).
            settlement.HasOne(x => x.Wallet).WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Cascade);
            settlement.HasIndex(x => new { x.WalletId, x.OccurredAtUtc });
            settlement.Property(x => x.Currency).HasMaxLength(3);
        });

        modelBuilder.Entity<SecurityQuote>(quote =>
        {
            quote.HasIndex(x => x.Ticker).IsUnique();
            quote.Property(x => x.Ticker).HasMaxLength(Asset.MaxTickerLength);
            quote.Property(x => x.Name).HasMaxLength(Asset.MaxNameLength);
            quote.Property(x => x.Market).HasMaxLength(20);
            quote.Property(x => x.Board).HasMaxLength(20);
            quote.Property(x => x.Currency).HasMaxLength(3);
        });

        modelBuilder.Entity<AssetValuation>(valuation =>
        {
            valuation.HasIndex(x => new { x.AssetId, x.Date }).IsUnique();
            valuation.Property(x => x.Note).HasMaxLength(AssetValuation.MaxNoteLength);
        });

        modelBuilder.Entity<Liability>(liability =>
        {
            liability.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            liability.HasOne(x => x.Wallet).WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Cascade);
            liability.Property(x => x.Name).HasMaxLength(Liability.MaxNameLength);
            liability.Property(x => x.Currency).HasMaxLength(3);
            liability.Property(x => x.AnnualRate).HasConversion<double>();
        });

        // Deleting a debt stops its payments: the service deletes the rule first, this only unlinks a stray one.
        modelBuilder.Entity<RecurringTransaction>().HasOne(x => x.Liability).WithMany().HasForeignKey(x => x.LiabilityId).OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Account>().Property(x => x.CardSuffix).HasMaxLength(4);

        // An entry outlives the rule that recorded it.
        modelBuilder.Entity<Transaction>()
            .HasOne<RecurringTransaction>().WithMany().HasForeignKey(x => x.RecurringTransactionId).OnDelete(DeleteBehavior.SetNull);

        // One entry per payment of a rule. NULLs are distinct, so ordinary entries aren't constrained.
        modelBuilder.Entity<Transaction>()
            .HasIndex(x => new { x.RecurringTransactionId, x.DueDate })
            .IsUnique();

        modelBuilder.Entity<ApiToken>(token =>
        {
            token.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            token.Property(x => x.Name).HasMaxLength(ApiToken.MaxNameLength);
            token.Property(x => x.TokenHash).HasMaxLength(64);
            token.Property(x => x.Hint).HasMaxLength(16);
            token.HasIndex(x => x.TokenHash).IsUnique();
        });

        modelBuilder.Entity<DeviceLogin>(login =>
        {
            login.Property(x => x.PollSecretHash).HasMaxLength(64);
            login.Property(x => x.LinkCode).HasMaxLength(24);
            login.Property(x => x.CheckCode).HasMaxLength(4);
            login.Property(x => x.DeviceName).HasMaxLength(DeviceLogin.MaxDeviceNameLength);
            login.HasIndex(x => x.PollSecretHash).IsUnique();
            login.HasIndex(x => x.LinkCode).IsUnique();
            login.HasIndex(x => x.ExpiresAtUtc);
        });

        modelBuilder.Entity<NetWorthSnapshot>(snapshot =>
        {
            snapshot.Property(x => x.BookKey).HasMaxLength(24);
            snapshot.HasIndex(x => new { x.BookKey, x.Month }).IsUnique();
            snapshot.Ignore(x => x.NetWorthMinor);
        });

        modelBuilder.Entity<Wallet>().Property(x => x.MembersEditAll).HasDefaultValue(true);

        modelBuilder.Entity<UserActivity>(activity =>
        {
            activity.HasKey(x => new { x.UserId, x.Date, x.Channel });
            activity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            activity.HasIndex(x => x.Date);
        });

        modelBuilder.Entity<Account>(account =>
        {
            account.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            account.HasOne(x => x.Wallet).WithMany().HasForeignKey(x => x.WalletId).OnDelete(DeleteBehavior.Cascade);
            account.Property(x => x.Name).HasMaxLength(Account.MaxNameLength);
            account.Property(x => x.Currency).HasMaxLength(3);
        });

        // Deleting an account keeps its entries (they just lose the account) and its transfers' other side.
        modelBuilder.Entity<Transaction>()
            .HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Transfer>(transfer =>
        {
            transfer.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            transfer.HasOne(x => x.FromAccount).WithMany().HasForeignKey(x => x.FromAccountId).OnDelete(DeleteBehavior.SetNull);
            transfer.HasOne(x => x.ToAccount).WithMany().HasForeignKey(x => x.ToAccountId).OnDelete(DeleteBehavior.SetNull);
            transfer.Property(x => x.Note).HasMaxLength(Transfer.MaxNoteLength);
        });

        modelBuilder.Entity<Feedback>(feedback =>
        {
            feedback.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            feedback.Property(x => x.Kind).HasMaxLength(16);
            feedback.Property(x => x.Source).HasMaxLength(8);
            feedback.Property(x => x.AppVersion).HasMaxLength(64);
            feedback.Property(x => x.Text).HasMaxLength(Entities.Feedback.MaxTextLength);
            feedback.HasIndex(x => x.ForwardedAtUtc);
            feedback.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
        });

        // One rate per pair and day; Worker refreshes upsert into it.
        modelBuilder.Entity<ExchangeRate>()
            .HasIndex(x => new { x.Date, x.FromCurrency, x.ToCurrency })
            .IsUnique();

        modelBuilder.Entity<Goal>()
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Goal>()
            .HasOne(x => x.Category)
            .WithMany()
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Goal>()
            .Property(x => x.Currency)
            .HasMaxLength(3);

        modelBuilder.Entity<Goal>()
            .Property(x => x.Name)
            .HasMaxLength(100);

        modelBuilder.Entity<User>()
            .HasIndex(x => x.TelegramUserId)
            .IsUnique();

        modelBuilder.Entity<User>()
            .Property(x => x.DisplayCurrency)
            .HasMaxLength(3);

        modelBuilder.Entity<User>()
            .Property(x => x.EntryCurrency)
            .HasMaxLength(3);

        // Deleting the account leaves new entries without one.
        modelBuilder.Entity<User>()
            .HasOne(x => x.DefaultAccount)
            .WithMany()
            .HasForeignKey(x => x.DefaultAccountId)
            .OnDelete(DeleteBehavior.SetNull);

        // Deleting the wallet makes new entries personal again.
        modelBuilder.Entity<User>()
            .HasOne(x => x.DefaultWallet)
            .WithMany()
            .HasForeignKey(x => x.DefaultWalletId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<User>()
            .Property(x => x.Language)
            .HasMaxLength(2);

        modelBuilder.Entity<Category>()
            .Property(x => x.Name)
            .HasMaxLength(80);

        modelBuilder.Entity<Transaction>()
            .Property(x => x.Currency)
            .HasMaxLength(3);

        modelBuilder.Entity<Transaction>()
            .Property(x => x.Note)
            .HasMaxLength(500);

        modelBuilder.Entity<User>()
            .HasMany(x => x.Categories)
            .WithOne(x => x.User)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<User>()
            .HasMany(x => x.Transactions)
            .WithOne(x => x.User)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Category>()
            .HasMany<Transaction>()
            .WithOne(x => x.Category)
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<RecurringTransaction>()
            .HasOne(x => x.User)
            .WithMany(x => x.RecurringTransactions)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<RecurringTransaction>()
            .HasOne(x => x.Category)
            .WithMany()
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<RecurringTransaction>()
            .Property(x => x.Currency)
            .HasMaxLength(3);

        modelBuilder.Entity<RecurringTransaction>()
            .Property(x => x.Note)
            .HasMaxLength(500);

        modelBuilder.Entity<Budget>()
            .HasOne(x => x.User)
            .WithMany(x => x.Budgets)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Budget>()
            .HasOne(x => x.Category)
            .WithMany()
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Budget>()
            .Property(x => x.Currency)
            .HasMaxLength(3);

        modelBuilder.Entity<Transaction>()
            .HasIndex(x => new { x.UserId, x.OccurredAtUtc });

        modelBuilder.Entity<Transaction>()
            .Property(x => x.IdempotencyKey)
            .HasMaxLength(Transaction.MaxIdempotencyKeyLength);

        // NULLs are distinct, so only keyed transactions are constrained.
        modelBuilder.Entity<Transaction>()
            .HasIndex(x => new { x.UserId, x.IdempotencyKey })
            .IsUnique();

        modelBuilder.Entity<Tag>()
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Tag>()
            .Property(x => x.Name)
            .HasMaxLength(50);

        modelBuilder.Entity<Tag>()
            .Property(x => x.Color)
            .HasMaxLength(7);

        modelBuilder.Entity<TransactionTag>()
            .HasKey(x => new { x.TransactionId, x.TagId });

        modelBuilder.Entity<NotificationLog>()
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<NotificationLog>()
            .Property(x => x.Key)
            .HasMaxLength(64);

        // One row per (user, kind, subject): a second insert for the same
        // notification fails, which also protects against two Worker instances.
        modelBuilder.Entity<NotificationLog>()
            .HasIndex(x => new { x.UserId, x.Kind, x.Key })
            .IsUnique();

        modelBuilder.Entity<Wallet>()
            .Property(x => x.Name)
            .HasMaxLength(80);

        modelBuilder.Entity<Wallet>()
            .Property(x => x.InviteCode)
            .HasMaxLength(16);

        modelBuilder.Entity<Wallet>()
            .HasIndex(x => x.InviteCode)
            .IsUnique();

        modelBuilder.Entity<WalletMember>()
            .HasKey(x => new { x.WalletId, x.UserId });

        modelBuilder.Entity<WalletMember>()
            .HasOne(x => x.Wallet)
            .WithMany(x => x.Members)
            .HasForeignKey(x => x.WalletId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<WalletMember>()
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<OutboxMessage>()
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<OutboxMessage>()
            .Property(x => x.Kind)
            .HasMaxLength(OutboxMessage.MaxKindLength);

        modelBuilder.Entity<OutboxMessage>()
            .Property(x => x.Text)
            .HasMaxLength(OutboxMessage.MaxTextLength);

        modelBuilder.Entity<OutboxMessage>()
            .Property(x => x.LastError)
            .HasMaxLength(OutboxMessage.MaxErrorLength);

        modelBuilder.Entity<OutboxMessage>().Property(x => x.ButtonText).HasMaxLength(OutboxMessage.MaxButtonTextLength);
        modelBuilder.Entity<OutboxMessage>().Property(x => x.ButtonScreen).HasMaxLength(16);

        // The dispatcher's query: pending messages that are due, oldest first.
        modelBuilder.Entity<OutboxMessage>()
            .HasIndex(x => new { x.Status, x.NextAttemptAtUtc });

        // Deleting a wallet keeps the members' transactions as personal ones.
        modelBuilder.Entity<Transaction>()
            .HasOne(x => x.Wallet)
            .WithMany()
            .HasForeignKey(x => x.WalletId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}