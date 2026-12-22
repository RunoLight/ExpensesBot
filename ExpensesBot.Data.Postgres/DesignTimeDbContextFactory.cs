using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ExpensesBot.Data.Postgres;

/// <summary>For <c>dotnet ef</c> only: writing a migration compares models and never connects.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ExpensesDbContext>
{
    public ExpensesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ExpensesDbContext>();
        options.UseExpensesDatabase(DatabaseProvider.Postgres, "Host=localhost;Database=expensesbot");
        return new ExpensesDbContext(options.Options);
    }
}
