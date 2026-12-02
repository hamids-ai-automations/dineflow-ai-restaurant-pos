using DineFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DineFlow.Infrastructure.Persistence;

/// <summary>
/// Used only by the EF Core tooling (<c>dotnet ef migrations add ...</c>).
/// The running application configures the context from appsettings.json instead.
/// </summary>
public sealed class DineFlowDbContextFactory : IDesignTimeDbContextFactory<DineFlowDbContext>
{
    public DineFlowDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DineFlowDbContext>()
            .UseSqlite("Data Source=dineflow.design.db")
            .Options;

        return new DineFlowDbContext(options);
    }
}
