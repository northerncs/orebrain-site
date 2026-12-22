using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The province names many showings after a person ("Angus Johnson", "M. Fishkin", "J. Anderson Farm Occurrence").
/// Project rule: never show a private person's name. Showing names that read as a person are cleared when MDI is loaded
/// (PublicGeo) and once at start-up for rows already in the table, so every page (/map, 3D, Ask, find a place, cards) is clean.
/// A single surname ("Berger", "Kerr-Addison") or a company ("H.G. Young Mines Ltd.") is kept: that is how most mines are named.
/// The record id still links to the province's own page.
/// </summary>
public static class PersonNames
{
    // given names common in Ontario's mining records (first word of a name; the second word must look like a surname)
    static readonly HashSet<string> Given = new(StringComparer.OrdinalIgnoreCase)
    {
        "aaron","adam","adrien","albert","alec","alex","alexander","alfred","allan","allen","alphonse","alvin","amos","andre","andrew","andy","angus","archie","armand","arnold","arthur","aubrey",
        "barney","barry","ben","benjamin","bernard","bert","bill","billy","bob","bobby","brian","bruno","bud","carl","cecil","charles","charlie","chester","chris","christopher","clarence","claude",
        "clifford","clyde","colin","conrad","dan","daniel","danny","dave","david","dennis","denis","dick","don","donald","doug","douglas","duncan","earl","ed","eddie","edgar","edmund","edward","edwin",
        "elmer","emil","eric","ernest","ernie","eugene","everett","felix","floyd","francis","frank","fred","frederick","gary","gaston","gene","geoffrey","george","gerald","gerard","gilbert","gordon",
        "graham","gus","guy","hans","harold","harry","harvey","hector","henri","henry","herb","herbert","herman","howard","hugh","ian","isaac","ivan","jack","jacob","jacques","jake","jean","jeff",
        "jerry","jim","jimmy","joe","joel","johan","john","johnny","jon","joseph","juho","karl","keith","ken","kenneth","kurt","lance","larry","laurent","lawrence","len","leo","leon","leonard","leslie",
        "lester","lew","lewis","lloyd","louis","lucien","luke","malcolm","marcel","mark","martin","matt","matthew","maurice","max","melvin","michael","mike","morris","murray","neil","nels",
        "nick","norman","oliver","omer","oscar","otto","paavo","pat","patrick","paul","percy","pete","peter","phil","philip","pierre","ralph","ray","raymond","reg","reginald","rene","richard","rick",
        "rob","robert","roger","roland","ron","ronald","roy","russell","sam","samuel","sid","sidney","simon","stan","stanley","steve","steven","stuart","sydney","ted","terry","thomas",
        "tom","tommy","tony","urho","victor","vic","vincent","wallace","walter","wayne","wilfred","willard","william","willie","arvid","eino","onni","toivo","waino","vaino",
        "agnes","alice","ann","anna","anne","annie","barbara","betty","carol","catherine","clara","doris","dorothy","edith","edna","elizabeth","ellen","elsie","emma","ethel","eva","florence",
        "hazel","helen","irene","jane","janet","jean","joan","kate","laura","lillian","lily","lois","louise","lucy","mabel","margaret","marie","martha","mary","maud","mildred","nancy",
        "nellie","ruth","sarah","susan","viola","violet",
    };
    // a second word like these makes it a place or a mine, not a person ("Bruce Mines", "James Bay", "Victoria Lake")
    static readonly Regex Place = new(@"^(lake|lakes|river|bay|creek|island|islands|mine|mines|mountain|mount|hill|hills|point|falls|road|lot|zone|township|twp|bluff|harbour|narrows|rapids|pond|showing|claim|claims|prospect|occurrence|property|deposit|vein|veins|shaft|pit|quarry|area|no\.?|north|south|east|west|bog|quarry|quarries|station|mining|trench|trenches|gold|iron|copper|silver|nickel|feldspar|kimberlite|dike|open|range|corners|tp|mills|escarpment|location|hook|talc|limestone|transformer|resources|syndicate|sample|dh|ddh|centre|red|gravel|option|group|echo|diamond|float|forks|farm|holding|quartz|cu-.*|[0-9].*)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Initials = new(@"^(mr|mrs|ms|dr)?\.?\s*([A-Z]\.\s?){1,3}\s*(Mc|Mac|O'|De|La|Le|Van|Von)?[A-Z][a-z]", RegexOptions.Compiled);
    static readonly Regex Titled = new(@"^(mr|mrs|ms|dr)\.?\s+[A-Z]", RegexOptions.Compiled);

    /// <summary>True when a showing name reads as a person's name.</summary>
    public static bool Looks(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.Trim();
        if (PublicGeo.IsCompany(n) && Regex.IsMatch(n, @"\b(ltd|limited|inc|corp|co|company)\b\.?", RegexOptions.IgnoreCase)) return false;   // "H.G. Young Mines Ltd."
        if (Initials.IsMatch(n) || Titled.IsMatch(n)) return true;
        var w = n.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (w.Length >= 2 && Given.Contains(w[0].TrimEnd(',')) && Regex.IsMatch(w[1], @"^(Mc|Mac|O'|De|La|Le|Van|Von)?[A-Z][a-zA-Z'\-]+$") && !Place.IsMatch(w[1]) && !Given.Contains(w[1])) return true;
        return false;
    }

    /// <summary>The name to keep: null when it reads as a person.</summary>
    public static string? Keep(string? name) => Looks(name) ? null : name;

    /// <summary>Other names with the people taken out (comma-separated, as MDI gives them).</summary>
    public static string? KeepAll(string? all)
    {
        if (string.IsNullOrWhiteSpace(all)) return all;
        var parts = all.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!parts.Any(Looks)) return all;
        var kept = parts.Where(x => !Looks(x)).ToList();
        return kept.Count == 0 ? null : string.Join(", ", kept);
    }

    /// <summary>Clears person names already in MdiOccurrences (rows loaded before this rule). Cheap; safe to run at every start.</summary>
    public static async Task ScrubAsync(IServiceProvider sp, ILogger log)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.MdiOccurrences.Where(m => m.Name != null || m.AllNames != null).Select(m => new { m.MdiId, m.Name, m.AllNames }).ToListAsync();
        var fix = rows.Select(r => (r.MdiId, r.Name, r.AllNames, N: Keep(r.Name), A: KeepAll(r.AllNames))).Where(r => r.N != r.Name || r.A != r.AllNames).ToList();
        foreach (var r in fix)
            await db.MdiOccurrences.Where(m => m.MdiId == r.MdiId).ExecuteUpdateAsync(s => s.SetProperty(m => m.Name, r.N).SetProperty(m => m.AllNames, r.A));
        if (fix.Count > 0) log.LogInformation("Cleared people's names from {N} MDI showings", fix.Count);
    }
}
