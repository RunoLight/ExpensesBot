namespace ExpensesBot.Data.Entities;

/// <summary>
/// A row whose numbers are changed by "read, compute, write" from two processes. The version is an
/// EF Core concurrency token that <see cref="ExpensesDbContext"/> raises on every update, so of two
/// writers that read the same row the second one fails instead of silently undoing the first.
/// A plain number rather than SQL Server's rowversion or PostgreSQL's xmin: it works on any database.
/// </summary>
public interface IVersioned
{
    int Version { get; set; }
}
