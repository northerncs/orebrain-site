using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Data;

public static class Seeder
{
    /// <summary>The four levels (owner 2026-10-23): Super user (Super + Admin) – also deploys, syncs data up and down, launches
    /// mailings, makes the sale package and gives Owner access; Owner (Admin) – the Owner view, every admin page but those, and
    /// downloads; Investor (DataRoom) – the Partner view; Public. Who is which: Admin › Users (owner 2026-10-24); Access:Super /
    /// Access:Owners in appsettings.json only give a new login its first level.</summary>
    public const string SuperRole = "Super";
    public const string AdminRole = "Admin";
    public const string DataRoomRole = "DataRoom";

    public static async Task RunAsync(IServiceProvider sp, IWebHostEnvironment env, IConfiguration cfg)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // SQL Server only (orebrain_dev here): EF Core migrations (Migrations/)
        await db.Database.MigrateAsync();
        await OreBrain.Services.SavedViews.EnsureTableAsync(db);     // no-op on SQL Server (the migration made it)
        await OreBrain.Services.UserRequests.EnsureTableAsync(db);   // no-op on SQL Server (the migration made it)

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var r in new[] { SuperRole, AdminRole, DataRoomRole })
            if (!await roles.RoleExistsAsync(r)) await roles.CreateAsync(new IdentityRole(r));

        // Ore Brain (Graham 2026-12-18): the first login is Seed:AdminEmail with a generated password (SeedAdminAsync); when that
        // email is also in Access:Super it starts as Super user. Runs only while that login doesn't exist yet.
        await SeedAdminAsync(scope.ServiceProvider, env, cfg);
        await SeedAccessAsync(scope.ServiceProvider, env, cfg);
        await ResetSuperFromFileAsync(scope.ServiceProvider, db, env);
        await HighlightSeed.RunAsync(db, env);   // the two demo sets, only into an empty HighlightSets table
    }

    /// <summary>The Super users and Owners named in Access:Super / Access:Owners get a login if they have none: a missing
    /// login is made without a password (on the server its one-time "choose your password" link goes to
    /// App_Data/first-admin-password-links.txt – never deployed, read it once and delete it; on this PC DevOwner covers it); a Super
    /// user starts as Super + Admin + DataRoom, an Owner as Admin + DataRoom; after that Admin › Users decides (owner 2026-10-24:
    /// "Page wins"), and only if no Super user is left who can get in do the listed Super users get Super back. The old shared Seed:AdminEmail login
    /// (Seed:AdminEmail) loses its Owner access and is locked once a Super user has set a password – not before,
    /// so the site is never left without a way in.</summary>
    static async Task SeedAccessAsync(IServiceProvider sp, IWebHostEnvironment env, IConfiguration cfg)
    {
        var users = sp.GetRequiredService<UserManager<IdentityUser>>();
        string[] List(string key) => cfg.GetSection(key).Get<string[]>()?.Select(e => e.Trim()).Where(e => e.Contains('@')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        var super = List("Access:Super");
        var owners = List("Access:Owners").Except(super, StringComparer.OrdinalIgnoreCase).ToArray();
        if (super.Length == 0) return;   // not configured: the old single-Admin set-up stays as it is
        var links = new List<string>();
        foreach (var (email, isSuper) in super.Select(e => (e, true)).Concat(owners.Select(e => (e, false))))
        {
            var u = await users.FindByEmailAsync(email);
            if (u is null)
            {
                u = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
                var res = await users.CreateAsync(u);
                if (!res.Succeeded) throw new InvalidOperationException($"{email}: " + string.Join("; ", res.Errors.Select(e => e.Description)));
                // the list gives a new login its first level only; after that Admin › Users decides (owner 2026-10-24: "Page wins")
                foreach (var r in isSuper ? new[] { SuperRole, AdminRole, DataRoomRole } : [AdminRole, DataRoomRole])
                    await users.AddToRoleAsync(u, r);
            }
            // a fresh link at every start while the login has no password, not only when it was made (owner 2026-10-24: "i have never
            // give a password" – the first link had expired after a day)
            if (env.IsProduction() && !await users.HasPasswordAsync(u))
            {
                var code = await users.GeneratePasswordResetTokenAsync(u);
                links.Add($"{email} ({(isSuper ? "Super user" : "Owner")}): {(cfg["Site:BaseUrl"] ?? "").TrimEnd('/')}/Account/SetPassword?uid={Uri.EscapeDataString(u.Id)}&code={Uri.EscapeDataString(code)}");
            }
        }
        // safety net: with no Super user left who can get in, the listed Super users get Super back (and are unlocked)
        if (!(await users.GetUsersInRoleAsync(SuperRole)).Any(u => !(u.LockoutEnd > DateTimeOffset.UtcNow)))
            foreach (var email in super)
            {
                if (await users.FindByEmailAsync(email) is not { } u) continue;
                foreach (var r in new[] { SuperRole, AdminRole, DataRoomRole })
                    if (!await users.IsInRoleAsync(u, r)) await users.AddToRoleAsync(u, r);
                if (u.LockoutEnd > DateTimeOffset.UtcNow) await users.SetLockoutEndDateAsync(u, null);
            }
        if (links.Count > 0)
            await File.AppendAllTextAsync(Path.Combine(env.ContentRootPath, "App_Data", "first-admin-password-links.txt"),
                $"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC – one-time links (they expire in a day; read, use, then delete this file):\n{string.Join("\n", links)}\n");

        // the shared mailbox login stops being an Owner once a Super user can sign in
        var mailbox = cfg["Seed:AdminEmail"] ?? "info@webdesignnorth.ca";
        if (super.Contains(mailbox, StringComparer.OrdinalIgnoreCase) || owners.Contains(mailbox, StringComparer.OrdinalIgnoreCase)) return;
        bool superCanSignIn = false;
        foreach (var e in super) if (await users.FindByEmailAsync(e) is { } s && await users.HasPasswordAsync(s)) superCanSignIn = true;
        if (!superCanSignIn || await users.FindByEmailAsync(mailbox) is not { } old) return;
        foreach (var r in new[] { SuperRole, AdminRole, DataRoomRole })
            if (await users.IsInRoleAsync(old, r)) await users.RemoveFromRoleAsync(old, r);
        if (old.LockoutEnd is null || old.LockoutEnd < DateTimeOffset.MaxValue.AddYears(-1))
        {
            await users.SetLockoutEnabledAsync(old, true);
            await users.SetLockoutEndDateAsync(old, DateTimeOffset.MaxValue);
        }
    }

    /// <summary>The way back in when the Super user can't sign in (owner 2026-10-27): Tools\Reset-SuperUser.bat, run on the server
    /// from the site folder, writes App_Data/reset-super.request (JSON: email, password, twoStepOff) and restarts the site. Here it is
    /// read and deleted at once; a request older than 15 minutes is ignored. The login gets the new password, its sign-in name back
    /// to its email, Super + Admin + DataRoom, no lock, optionally two-step off, and a new security stamp (old sessions end). The
    /// outcome goes to App_Data/reset-super.result.txt and Activity – never the password. Only someone with the server's own files
    /// can do this; App_Data is never served or deployed over.</summary>
    static async Task ResetSuperFromFileAsync(IServiceProvider sp, AppDbContext db, IWebHostEnvironment env)
    {
        var dir = Path.Combine(env.ContentRootPath, "App_Data");
        var file = Path.Combine(dir, "reset-super.request");
        if (!File.Exists(file)) return;
        string result;
        try
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(file);
            var json = await File.ReadAllTextAsync(file);
            File.Delete(file);
            if (age > TimeSpan.FromMinutes(15)) throw new InvalidOperationException($"the request was {age.TotalMinutes:0} minutes old (limit 15) - run the batch file again");
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var email = doc.RootElement.GetProperty("email").GetString()?.Trim() ?? "";
            var password = doc.RootElement.GetProperty("password").GetString() ?? "";
            var twoStepOff = doc.RootElement.TryGetProperty("twoStepOff", out var t) && t.GetBoolean();
            if (!email.Contains('@')) throw new InvalidOperationException("no email address given");

            var users = sp.GetRequiredService<UserManager<IdentityUser>>();
            var u = await users.FindByEmailAsync(email) ?? await users.FindByNameAsync(email);
            var made = u is null;
            if (u is null)
            {
                u = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
                Check(await users.CreateAsync(u));
            }
            Check(await users.ResetPasswordAsync(u, await users.GeneratePasswordResetTokenAsync(u), password));
            if (!string.Equals(u.UserName, email, StringComparison.OrdinalIgnoreCase)) Check(await users.SetUserNameAsync(u, email));
            foreach (var r in new[] { SuperRole, AdminRole, DataRoomRole })
                if (!await users.IsInRoleAsync(u, r)) Check(await users.AddToRoleAsync(u, r));
            await users.SetLockoutEndDateAsync(u, null);
            await users.ResetAccessFailedCountAsync(u);
            if (twoStepOff) await users.SetTwoFactorEnabledAsync(u, false);
            await users.UpdateSecurityStampAsync(u);
            result = $"OK - {email} {(made ? "was made" : "is")} Super admin with the new password; sign-in name = the email; unlocked" +
                     (twoStepOff ? "; two-step off" : "") + ". Other sessions of this login are signed out.";
            db.AccessLogs.Add(new AccessLog { UserName = email, Path = $"(super reset from server file) {email}" + (twoStepOff ? ", two-step off" : "") });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            if (File.Exists(file)) File.Delete(file);
            result = "FAILED - " + ex.Message;
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "reset-super.result.txt"), $"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC: {result}\n");

        static void Check(IdentityResult r)
        {
            if (!r.Succeeded) throw new InvalidOperationException(string.Join("; ", r.Errors.Select(e => e.Description)));
        }
    }

    /// <summary>First owner account. Password comes from config (Seed:AdminPassword); if absent a random one is
    /// generated and written to App_Data/first-admin-password.txt — sign in, change it, delete the file.</summary>
    static async Task SeedAdminAsync(IServiceProvider sp, IWebHostEnvironment env, IConfiguration cfg)
    {
        var users = sp.GetRequiredService<UserManager<IdentityUser>>();
        var email = cfg["Seed:AdminEmail"] ?? "info@webdesignnorth.ca";
        if (await users.FindByEmailAsync(email) is not null) return;

        var password = cfg["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(password))
        {
            password = "Ob-" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace('/', 'x').Replace('+', 'y') + "9!";
            var file = Path.Combine(env.ContentRootPath, "App_Data", "first-admin-password.txt");
            await File.WriteAllTextAsync(file, $"User: {email}\nPassword: {password}\nChange it after first sign-in, then delete this file.\n");
        }
        var user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
        var res = await users.CreateAsync(user, password);
        if (!res.Succeeded) throw new InvalidOperationException(string.Join("; ", res.Errors.Select(e => e.Description)));
        var isSuper = cfg.GetSection("Access:Super").Get<string[]>()?.Any(e => string.Equals(e.Trim(), email, StringComparison.OrdinalIgnoreCase)) == true;
        await users.AddToRolesAsync(user, isSuper ? [SuperRole, AdminRole, DataRoomRole] : [AdminRole, DataRoomRole]);
    }
}

/// <summary>Minimal RFC-4180 CSV reader (quoted fields, embedded commas/quotes).</summary>
public static class Csv
{
    public static List<Dictionary<string, string>> Read(string path)
    {
        var lines = ParseRows(File.ReadAllText(path)).ToList();
        var head = lines[0];
        return lines.Skip(1).Where(r => r.Count > 1)
            .Select(r => head.Select((h, i) => (h, v: i < r.Count ? r[i] : "")).ToDictionary(x => x.h, x => x.v)).ToList();
    }

    static IEnumerable<List<string>> ParseRows(string text)
    {
        var row = new List<string>(); var cell = new System.Text.StringBuilder(); bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q) { if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else q = false; } else cell.Append(c); }
            else if (c == '"') q = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString().TrimEnd('\r')); cell.Clear(); yield return row; row = new(); }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); yield return row; }
    }
}
