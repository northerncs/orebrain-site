using System.Globalization;
using System.Text.RegularExpressions;

namespace OreBrain.Services;

/// <summary>UTM (NAD83, treated as WGS84: under 2 m apart in Ontario) to and from latitude / longitude, and the "near a spot" box the report and
/// claim searches share (2026-12-22, Graham asked for UTM per report). Ontario is zones 15-18.</summary>
public static class Utm
{
    const double A = 6378137.0, F = 1 / 298.257222101, K0 = 0.9996;
    static readonly double E2 = F * (2 - F), Ep2 = E2 / (1 - E2);

    public static int ZoneOf(double lon) => Math.Clamp((int)Math.Floor((lon + 180) / 6) + 1, 1, 60);

    /// <summary>Latitude / longitude → easting, northing in its own zone.</summary>
    public static (int E, int N, int Zone) From(double lat, double lon)
    {
        var z = ZoneOf(lon);
        var (e, n) = Terrain.Utm(lat, lon, z);
        return ((int)Math.Round(e), (int)Math.Round(n), z);
    }

    /// <summary>Easting, northing, zone (northern hemisphere) → latitude, longitude.</summary>
    public static (double Lat, double Lon) To(double e, double n, int zone)
    {
        var x = e - 500000.0; var m = n / K0;
        var e1 = (1 - Math.Sqrt(1 - E2)) / (1 + Math.Sqrt(1 - E2));
        var mu = m / (A * (1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 * E2 * E2 / 256));
        var p = mu + (3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32) * Math.Sin(2 * mu) + (21 * e1 * e1 / 16 - 55 * Math.Pow(e1, 4) / 32) * Math.Sin(4 * mu)
              + (151 * Math.Pow(e1, 3) / 96) * Math.Sin(6 * mu) + (1097 * Math.Pow(e1, 4) / 512) * Math.Sin(8 * mu);
        var sp = Math.Sin(p); var cp = Math.Cos(p); var tp = Math.Tan(p);
        var n1 = A / Math.Sqrt(1 - E2 * sp * sp); var t1 = tp * tp; var c1 = Ep2 * cp * cp;
        var r1 = A * (1 - E2) / Math.Pow(1 - E2 * sp * sp, 1.5); var d = x / (n1 * K0);
        var lat = p - (n1 * tp / r1) * (d * d / 2 - (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * Ep2) * Math.Pow(d, 4) / 24
                  + (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * Ep2 - 3 * c1 * c1) * Math.Pow(d, 6) / 720);
        var lon = (d - (1 + 2 * t1 + c1) * Math.Pow(d, 3) / 6 + (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * Ep2 + 24 * t1 * t1) * Math.Pow(d, 5) / 120) / cp;
        return (lat * 180 / Math.PI, (zone - 1) * 6 - 180 + 3 + lon * 180 / Math.PI);
    }

    /// <summary>A typed spot: "563921 5326784 17" (easting northing zone, any order of separators; "17T" or "z17" fine) or "48.1, -80.25"
    /// (lat, long; a long without its minus sign is taken as west). Null when it isn't one, or is outside Ontario.</summary>
    public static (double Lat, double Lon, string Said)? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var nums = Regex.Matches(s, @"-?\d+(?:\.\d+)?").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        (double, double, string)? hit = null;
        if (nums.Count == 3)
        {
            var zone = nums.FirstOrDefault(v => v is >= 14 and <= 18 && v == Math.Floor(v));
            var big = nums.Where(v => v > 1000).ToList();
            if (zone > 0 && big.Count == 2)
            {
                var (e, nn) = big[0] < big[1] ? (big[0], big[1]) : (big[1], big[0]);   // northing is the larger (5 million+ in Ontario)
                var (la, lo) = To(e, nn, (int)zone);
                hit = (la, lo, $"UTM {e:0} E, {nn:0} N, zone {zone:0}");
            }
        }
        else if (nums.Count == 2 && Math.Abs(nums[0]) <= 90 && Math.Abs(nums[1]) <= 180)
        {
            var lon = nums[1] > 0 ? -nums[1] : nums[1];
            hit = (nums[0], lon, $"{nums[0]:0.#####}, {lon:0.#####}");
        }
        return hit is { } h && h.Item1 is > 41 and < 57.5 && h.Item2 is > -96 and < -73 ? h : null;
    }

    /// <summary>The lat/long box km round a spot.</summary>
    public static (double S, double N, double W, double E) Box(double lat, double lon, double km)
    {
        var dLat = km / 110.57; var dLon = km / (111.32 * Math.Cos(lat * Math.PI / 180));
        return (lat - dLat, lat + dLat, lon - dLon, lon + dLon);
    }
}
