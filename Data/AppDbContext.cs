using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Data;

/// <summary>The site database (SQL Server, EF migrations). Copied from kirklandgold.com 2026-12-18 and cut down to sign-in,
/// access log, contact enquiries, per-login partner details, "? Ask" requests and saved views. Highlight-set, source-document
/// and map tables come later (ore-brain-plan.md §6).</summary>
public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<AccessLog> AccessLogs => Set<AccessLog>();
    public DbSet<Enquiry> Enquiries => Set<Enquiry>();
    public DbSet<PartnerAccess> Partners => Set<PartnerAccess>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<AccessLog>().HasIndex(a => a.UtcTime);
        SiteTableModel.Configure(b);   // plain-SQL site tables, schema only (Data/SiteTableModels.cs)
    }
}
