using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The mail (SMTP) password as a database setting (2026-12-24, Graham: "this should be a database setting for email pass"), typed in on
/// Admin › Mail (`Pages/Admin/Mail.cshtml`). Runtime table dbo.SiteSettings (Name, Value, UpdatedUtc, UpdatedBy). The value is encrypted with the
/// site's Data Protection keys (`..\Keys` on this PC, App_Data\keys on IIS), so a database backup alone doesn't give it away, and a copy of the
/// database on another machine can't read it: enter it once on each machine. Host / User / From / To stay in appsettings.json (not secret).
/// <see cref="EnquiryMail"/> uses this first, then Smtp:Password from configuration (environment variable on a server) if any.
/// </summary>
public static class MailSettings
{
    const string Key = "Smtp:Password", Purpose = "OreBrain.MailSettings.SmtpPassword.v1";
    static IServiceProvider? sp;
    static string? cached; static bool loaded; static readonly object gate = new();
    public static DateTime? SetUtc { get; private set; }
    public static string? SetBy { get; private set; }
    /// <summary>Set when the stored value is there but can't be decrypted (a database copied from another machine).</summary>
    public static bool Unreadable { get; private set; }

    public static void Init(IServiceProvider services) => sp = services;

    static IDataProtector Protector() => sp!.GetRequiredService<IDataProtectionProvider>().CreateProtector(Purpose);
    static string Conn() { using var s = sp!.CreateScope(); return s.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetConnectionString()!; }

    const string Ensure = "IF OBJECT_ID('dbo.SiteSettings') IS NULL CREATE TABLE dbo.SiteSettings (Name nvarchar(100) NOT NULL PRIMARY KEY, " +
                          "Value nvarchar(max) NULL, UpdatedUtc datetime2 NOT NULL, UpdatedBy nvarchar(256) NULL);";

    /// <summary>The password, or null when none is stored. Read from the database once, then kept in memory.</summary>
    public static string? Password
    {
        get
        {
            if (sp is null) return null;
            lock (gate)
            {
                if (loaded) return cached;
                try
                {
                    using var c = new SqlConnection(Conn()); c.Open();
                    using (var e = new SqlCommand(Ensure, c)) e.ExecuteNonQuery();
                    using var q = new SqlCommand("SELECT Value, UpdatedUtc, UpdatedBy FROM dbo.SiteSettings WHERE Name = @n", c);
                    q.Parameters.AddWithValue("@n", Key);
                    using var r = q.ExecuteReader();
                    cached = null; Unreadable = false; SetUtc = null; SetBy = null;
                    if (r.Read() && !r.IsDBNull(0))
                    {
                        SetUtc = r.GetDateTime(1); SetBy = r.IsDBNull(2) ? null : r.GetString(2);
                        try { cached = Protector().Unprotect(r.GetString(0)); }
                        catch { Unreadable = true; }
                    }
                    loaded = true;
                }
                catch (Exception ex)
                {
                    sp.GetService<ILoggerFactory>()?.CreateLogger("MailSettings").LogError(ex, "Could not read the mail password setting");
                    return null;   // try again next time
                }
                return cached;
            }
        }
    }

    /// <summary>Saves (or with an empty value, removes) the password. Never logged.</summary>
    public static async Task SetAsync(string? password, string? who)
    {
        await using var c = new SqlConnection(Conn()); await c.OpenAsync();
        await using (var e = new SqlCommand(Ensure, c)) await e.ExecuteNonQueryAsync();
        if (string.IsNullOrEmpty(password))
        {
            await using var d = new SqlCommand("DELETE FROM dbo.SiteSettings WHERE Name = @n", c);
            d.Parameters.AddWithValue("@n", Key); await d.ExecuteNonQueryAsync();
        }
        else
        {
            await using var u = new SqlCommand(
                "MERGE dbo.SiteSettings AS t USING (SELECT @n AS Name) AS s ON t.Name = s.Name " +
                "WHEN MATCHED THEN UPDATE SET Value = @v, UpdatedUtc = SYSUTCDATETIME(), UpdatedBy = @b " +
                "WHEN NOT MATCHED THEN INSERT (Name, Value, UpdatedUtc, UpdatedBy) VALUES (@n, @v, SYSUTCDATETIME(), @b);", c);
            u.Parameters.AddWithValue("@n", Key);
            u.Parameters.AddWithValue("@v", Protector().Protect(password));
            u.Parameters.AddWithValue("@b", (object?)who ?? DBNull.Value);
            await u.ExecuteNonQueryAsync();
        }
        lock (gate) { loaded = false; cached = null; }
        _ = Password;   // reload
    }
}
