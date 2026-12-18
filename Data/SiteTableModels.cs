using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Data;

/// <summary>
/// Schema-only EF entities for the site tables the services read and write with plain SQL (copied from kirklandgold.com
/// 2026-12-18; only the "? Ask" requests and saved views were kept). The services keep their own SQL and row types; these
/// classes put the tables in the EF migrations. New columns go through a migration.
/// </summary>
public static class SiteTableModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<UserRequestRecord>(e =>
        {
            e.ToTable("UserRequests");
            // UserId is "public:<email>" for public senders, so it is NOT a foreign key to AspNetUsers
            e.Property(x => x.UserId).HasMaxLength(450);
            e.Property(x => x.UserName).HasMaxLength(256);
            e.Property(x => x.UserEmail).HasMaxLength(256);
            e.Property(x => x.Role).HasMaxLength(20);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(4000);
            e.Property(x => x.PageUrl).HasMaxLength(2000);
            e.Property(x => x.PageTitle).HasMaxLength(300);
            e.Property(x => x.ViewName).HasMaxLength(10);
            e.Property(x => x.MapUrl).HasMaxLength(4000);
            e.Property(x => x.Selected).HasMaxLength(400);
            e.Property(x => x.Status).HasMaxLength(20);
            // ReplyToUser: nvarchar(max) – a formatted reply (ReplyFormat, owner 2026-10-25) runs past 2000; the code caps it at 10000
            e.Property(x => x.Pictures).HasMaxLength(1000);
            e.Property(x => x.ReplyLink).HasMaxLength(500);
            e.Property(x => x.FaqOn).HasDefaultValue(false);
            e.Property(x => x.FaqQuestion).HasMaxLength(300);
            e.Property(x => x.FaqAnswer).HasMaxLength(2000);
            // the sender's secret reply link (ticket system, owner 2026-10-27): a SHA-256 to check it, the token encrypted to resend it
            e.Property(x => x.SenderTokenHash).HasMaxLength(64);
            e.Property(x => x.SenderLinkKey).HasMaxLength(1000);
            // a public sender's phone (owner 2026-10-30: name, phone and email required when not signed in)
            e.Property(x => x.UserPhone).HasMaxLength(40);
        });
        b.Entity<UserRequestMessageRecord>(e =>
        {
            // a request's conversation (owner 2026-10-27: "like a ticketing software"): the request itself is the first message
            e.ToTable("UserRequestMessages");
            e.Property(x => x.Author).HasMaxLength(256);
            e.Property(x => x.Pictures).HasMaxLength(1000);
            e.HasOne<UserRequestRecord>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_UserRequestMessages_Request");
        });
        b.Entity<UserRequestNoteRecord>(e =>
        {
            e.ToTable("UserRequestNotes");
            e.Property(x => x.Author).HasMaxLength(256);
            e.Property(x => x.Text).HasMaxLength(4000);
            e.Property(x => x.StatusFrom).HasMaxLength(20);
            e.Property(x => x.StatusTo).HasMaxLength(20);
            e.HasOne<UserRequestRecord>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_UserRequestNotes_Request");
        });
        b.Entity<SavedViewRecord>(e =>
        {
            e.ToTable("SavedViews");
            // OwnerId is the identity name in local mode ("Owner (this computer)"), so it is NOT a foreign key to AspNetUsers
            e.Property(x => x.OwnerId).HasMaxLength(450);
            e.Property(x => x.OwnerName).HasMaxLength(256);
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Query).HasMaxLength(2000);
            e.HasIndex(x => x.OwnerId);
        });
        // /map notes and pins (owner 2026-10-28, Knowledge Base\map-notes-pins-plan-2026-10-28.md): an EF table from the start (no Ensure code)
        b.Entity<PartnerAccess>().HasOne<IdentityUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_Partners_User");
    }
}

public class UserRequestRecord
{
    public int Id { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? UpdatedUtc { get; set; }
    public string UserId { get; set; } = "";
    public string? UserName { get; set; }
    public string? UserEmail { get; set; }
    public string Role { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string? PageUrl { get; set; }
    public string? PageTitle { get; set; }
    public string? ViewName { get; set; }
    public string? MapUrl { get; set; }
    public string? MapState { get; set; }
    public string? Selected { get; set; }
    public string Status { get; set; } = "";
    public string? ReplyToUser { get; set; }
    public bool EmailSent { get; set; }
    public string? Pictures { get; set; }
    public string? ReplyLink { get; set; }
    public bool FaqOn { get; set; }
    public string? FaqQuestion { get; set; }
    public string? FaqAnswer { get; set; }
    public string? SenderTokenHash { get; set; }
    public string? SenderLinkKey { get; set; }
    public string? UserPhone { get; set; }
}

public class UserRequestMessageRecord
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public DateTime Utc { get; set; }
    public bool FromOwner { get; set; }
    public string? Author { get; set; }
    public string Body { get; set; } = "";
    public string? Pictures { get; set; }
    public bool Emailed { get; set; }
}

public class UserRequestNoteRecord
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public DateTime Utc { get; set; }
    public string? Author { get; set; }
    public string? Text { get; set; }
    public string? StatusFrom { get; set; }
    public string? StatusTo { get; set; }
}

public class SavedViewRecord
{
    public int Id { get; set; }
    public string OwnerId { get; set; } = "";
    public string? OwnerName { get; set; }
    public string Name { get; set; } = "";
    public string Query { get; set; } = "";
    public bool IsGlobal { get; set; }
    public DateTime CreatedUtc { get; set; }
}
