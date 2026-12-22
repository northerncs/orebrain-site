using System.Text.Json;
using NetTopologySuite.Geometries;

namespace OreBrain.Services;

/// <summary>Hand-checked headline results on the property card (2026-12-22): published figures (lab assay intervals, historic estimates) each read off its
/// report page. Kept in Data/Seed/known-results.json by place (lat/lon of the collar or deposit), never by property name, so any set's property picks up
/// what lies inside its outline ("on this ground", km 0) or within <see cref="NearKm"/> of it ("next door", which the card says is not this ground).</summary>
public static class KnownResults
{
    public const double NearKm = 3;
    internal sealed record Line(string Report, int Page, double Lat, double Lon, string Place, string Kind, string What, string? Note = null);

    /// <summary>Lines inside the ground (km 0) or within NearKm of it, nearest first, with the distance in km (to 0.1).</summary>
    internal static async Task<List<object>> ForAsync(Geometry ground, IWebHostEnvironment env, CancellationToken ct = default)
    {
        var file = Path.Combine(env.ContentRootPath, "Data", "Seed", "known-results.json");
        if (!File.Exists(file)) return [];
        var lines = JsonSerializer.Deserialize<Line[]>(await File.ReadAllTextAsync(file, ct), PropertyFacts.Web) ?? [];
        if (lines.Length == 0) return [];
        // Flat km grid around the ground's centre (lon x cos(lat)): plenty for a few km
        var k = Math.Cos(ground.Centroid.Y * Math.PI / 180);
        var g = ground.Copy(); g.Apply(new ToKm(k)); g.GeometryChanged();
        var f = g.Factory;
        return lines.Select(l => (l, km: g.Distance(f.CreatePoint(new Coordinate(l.Lon * k * 111.32, l.Lat * 110.57)))))
            .Where(x => x.km <= NearKm).OrderBy(x => x.km).ThenBy(x => x.l.Kind == "assay" ? 0 : 1)
            .Select(x => (object)new { report = x.l.Report, page = x.l.Page, place = x.l.Place, kind = x.l.Kind, what = x.l.What, note = x.l.Note, km = Math.Round(x.km, 1) })
            .ToList();
    }

    sealed class ToKm(double k) : ICoordinateSequenceFilter
    {
        public bool Done => false;
        public bool GeometryChanged => true;
        public void Filter(CoordinateSequence s, int i) { s.SetX(i, s.GetX(i) * k * 111.32); s.SetY(i, s.GetY(i) * 110.57); }
    }
}
