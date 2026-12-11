using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HardwareBenchmark.Infrastructure.Persistence;

/// <summary>Used by "dotnet ef migrations add" only.</summary>
internal sealed class DesignTimeHistoryDbContextFactory : IDesignTimeDbContextFactory<HistoryDbContext>
{
    public HistoryDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<HistoryDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
