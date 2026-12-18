using System.ComponentModel.DataAnnotations;

namespace OreBrain.Data;

/// <summary>Who may see an item. Ordered: a viewer at level N sees everything at or below N (Public, Partner/Data room, Owner).</summary>
public enum Audience { Public = 0, DataRoom = 1, Internal = 2 }



/// <summary>Who opened what — shown to the owners on the Admin page.</summary>
public class AccessLog
{
    public long Id { get; set; }
    public DateTime UtcTime { get; set; } = DateTime.UtcNow;
    [MaxLength(256)] public string? UserName { get; set; }
    [MaxLength(400)] public string Path { get; set; } = "";
    [MaxLength(64)] public string? Ip { get; set; }
}

/// <summary>Contact-form submissions.</summary>
public class Enquiry
{
    public int Id { get; set; }
    public DateTime UtcTime { get; set; } = DateTime.UtcNow;
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(160)] public string? Company { get; set; }
    [Required, EmailAddress, MaxLength(256)] public string Email { get; set; } = "";
    [MaxLength(40)] public string? Phone { get; set; }
    public bool WantsSiteVisit { get; set; }
    [Required, MaxLength(4000)] public string Message { get; set; } = "";
    public bool Handled { get; set; }
}


/// <summary>Extra per-partner details kept alongside the Identity user.</summary>
public class PartnerAccess
{
    [Key, MaxLength(450)] public string UserId { get; set; } = "";
    [MaxLength(160)] public string Company { get; set; } = "";
    /// <summary>Access stops after this date (e.g. when a confidentiality agreement lapses).</summary>
    public DateTime? ExpiresUtc { get; set; }
    public DateTime? NdaSignedUtc { get; set; }
    [MaxLength(1000)] public string? Notes { get; set; }
}
