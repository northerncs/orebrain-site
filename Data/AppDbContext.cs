using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Data;

/// <summary>The site database (SQL Server, EF migrations). Copied from kirklandgold.com 2026-12-18 and cut down to sign-in,
/// access log, contact enquiries, per-login partner details, "? Ask" requests and saved views. Highlight sets: Data/Highlights.cs. Source-document
/// and map tables come later (ore-brain-plan.md §6).</summary>
public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<AccessLog> AccessLogs => Set<AccessLog>();
    public DbSet<Enquiry> Enquiries => Set<Enquiry>();
    public DbSet<PartnerAccess> Partners => Set<PartnerAccess>();
    public DbSet<HighlightSet> HighlightSets => Set<HighlightSet>();
    public DbSet<HighlightProperty> HighlightProperties => Set<HighlightProperty>();
    public DbSet<HighlightClaim> HighlightClaims => Set<HighlightClaim>();
    public DbSet<HighlightDoc> HighlightDocs => Set<HighlightDoc>();
    public DbSet<HighlightView> HighlightViews => Set<HighlightView>();
    public DbSet<HighlightSetAccess> HighlightSetAccess => Set<HighlightSetAccess>();
    public DbSet<MlasTenure> MlasTenures => Set<MlasTenure>();
    public DbSet<GeoSource> GeoSources => Set<GeoSource>();
    public DbSet<OgsBedrock> OgsBedrocks => Set<OgsBedrock>();
    public DbSet<OgsFault> OgsFaults => Set<OgsFault>();
    public DbSet<MdiOccurrence> MdiOccurrences => Set<MdiOccurrence>();
    public DbSet<DrillHole> DrillHoles => Set<DrillHole>();
    public DbSet<AssessmentFile> AssessmentFiles => Set<AssessmentFile>();
    public DbSet<AssessmentRecord> AssessmentRecords => Set<AssessmentRecord>();
    public DbSet<MlasClaim> MlasClaims => Set<MlasClaim>();
    public DbSet<ProspectRun> ProspectRuns => Set<ProspectRun>();
    public DbSet<ProspectCell> ProspectCells => Set<ProspectCell>();
    public DbSet<DealRun> DealRuns => Set<DealRun>();
    public DbSet<DealTarget> DealTargets => Set<DealTarget>();
    public DbSet<SourceDoc> SourceDocs => Set<SourceDoc>();
    public DbSet<SourcePage> SourcePages => Set<SourcePage>();
    public DbSet<Fact> Facts => Set<Fact>();
    public DbSet<PropertyGroup> PropertyGroups => Set<PropertyGroup>();   // property packs (Data/PropertyPacks.cs)
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<OreProperty> Properties => Set<OreProperty>();
    public DbSet<PropertyBlock> PropertyBlocks => Set<PropertyBlock>();
    public DbSet<SetDataset> SetDatasets => Set<SetDataset>();   // a set's own data: grid lines, surveys... (Data/SetData.cs)
    public DbSet<SetFeature> SetFeatures => Set<SetFeature>();
    public DbSet<OntarioSurvey> OntarioSurveys => Set<OntarioSurvey>();   // surveys found in filed reports (Data/OntarioSurveys.cs)

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<AccessLog>().HasIndex(a => a.UtcTime);
        SiteTableModel.Configure(b);   // plain-SQL site tables, schema only (Data/SiteTableModels.cs)
        HighlightModel.Configure(b);   // highlight sets (Data/Highlights.cs)
        PublicLayerModel.Configure(b);
        DealModel.Configure(b);        // the deal filter (Data/Deals.cs)
        PropertyPackModel.Configure(b); // Group > Company > Property > Block (Data/PropertyPacks.cs)
        SetDataModel.Configure(b);     // a set's own uploads (Data/SetData.cs)
        b.Entity<SourceDoc>().HasIndex(x => x.TechId).IsUnique();
        b.Entity<SourcePage>().HasIndex(x => new { x.SourceDocId, x.PageNo }).IsUnique();
        b.Entity<Fact>().HasIndex(x => new { x.SourceDocId, x.Run, x.Model, x.Kind }); // public Ontario geology layers (Data/PublicLayers.cs)
    }
}
