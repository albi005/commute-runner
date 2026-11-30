using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommuteApp.Models;

namespace CommuteApp.Services;

public sealed partial class EmmaTransitClient(HttpClient httpClient, ILogger<EmmaTransitClient> logger)
{
    private const string GraphQlUrl = "https://mavplusz.hu/otp2-backend/otp/routers/default/index/graphql";

    private static readonly TimeZoneInfo BudapestTz = ResolveBudapestTimeZone();

    public static DateTimeOffset NowBudapest() =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, BudapestTz);

    public async Task<IReadOnlyList<RouteItinerary>> PlanAsync(
        double fromLat,
        double fromLon,
        double toLat,
        double toLon,
        DateTime? localDateTime = null,
        bool arriveBy = false,
        int numItineraries = 8,
        CancellationToken ct = default)
    {
        var dateArg = "";
        var timeArg = "";
        var arriveByArg = arriveBy ? "arriveBy: true" : "arriveBy: false";

        if (localDateTime.HasValue)
        {
            dateArg = $"date: \"{localDateTime.Value:yyyy-MM-dd}\"";
            timeArg = $"time: \"{localDateTime.Value:HH:mm:ss}\"";
        }

        var query = $$"""
        {
          plan(
            from: { lat: {{fromLat.ToString(CultureInfo.InvariantCulture)}}, lon: {{fromLon.ToString(CultureInfo.InvariantCulture)}} }
            to: { lat: {{toLat.ToString(CultureInfo.InvariantCulture)}}, lon: {{toLon.ToString(CultureInfo.InvariantCulture)}} }
            {{dateArg}}
            {{timeArg}}
            {{arriveByArg}}
            numItineraries: {{numItineraries}}
            walkReluctance: 2.3
            transportModes: [{ mode: WALK }, { mode: TRANSIT }]
          ) {
            itineraries {
              startTime
              endTime
              duration
              walkDistance
              legs {
                mode
                startTime
                endTime
                duration
                distance
                realTime
                departureDelay
                arrivalDelay
                from {
                  name
                  lat
                  lon
                  stop { platformCode }
                }
                to {
                  name
                  lat
                  lon
                  stop { platformCode }
                }
                route {
                  shortName
                  longName
                  color
                  textColor
                  agency { name }
                }
                trip {
                  tripShortName
                  tripHeadsign
                }
              }
            }
          }
        }
        """;

        using var request = new HttpRequestMessage(HttpMethod.Post, GraphQlUrl)
        {
            Content = JsonContent.Create(new { query })
        };
        request.Headers.Add("Origin", "https://mavplusz.hu");
        request.Headers.Add("Referer", "https://mavplusz.hu/otp-ui/");

        using var response = await httpClient.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0)
        {
            logger.LogWarning("EMMA GraphQL returned errors: {Errors}", errors.GetRawText());
        }

        if (!doc.RootElement.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("plan", out var plan) ||
            !plan.TryGetProperty("itineraries", out var itinerariesEl))
        {
            return [];
        }

        var rawList = new List<RouteItinerary>();
        var idx = 0;

        foreach (var itEl in itinerariesEl.EnumerateArray())
        {
            var start = FromEpochMs(itEl.GetProperty("startTime").GetInt64());
            var end = FromEpochMs(itEl.GetProperty("endTime").GetInt64());
            var duration = itEl.GetProperty("duration").GetInt32();
            var walkDistance = itEl.GetProperty("walkDistance").GetDouble();

            var legs = new List<TransitLeg>();
            foreach (var legEl in itEl.GetProperty("legs").EnumerateArray())
            {
                legs.Add(ParseLeg(legEl));
            }

            if (legs.Count == 0) continue;

            var id = $"{start.ToUnixTimeSeconds()}-{end.ToUnixTimeSeconds()}-{idx++}";
            rawList.Add(new RouteItinerary(id, start, end, duration, walkDistance, legs));
        }

        return Deduplicate(rawList);
    }

    private static TransitLeg ParseLeg(JsonElement legEl)
    {
        var mode = legEl.GetProperty("mode").GetString() ?? "WALK";
        var start = FromEpochMs(legEl.GetProperty("startTime").GetInt64());
        var end = FromEpochMs(legEl.GetProperty("endTime").GetInt64());
        var duration = (int)Math.Round(legEl.GetProperty("duration").GetDouble());
        var distance = legEl.GetProperty("distance").GetDouble();
        var realTime = legEl.TryGetProperty("realTime", out var rtEl) && rtEl.ValueKind == JsonValueKind.True;
        var depDelay = legEl.TryGetProperty("departureDelay", out var ddEl) && ddEl.ValueKind == JsonValueKind.Number ? ddEl.GetInt32() : 0;
        var arrDelay = legEl.TryGetProperty("arrivalDelay", out var adEl) && adEl.ValueKind == JsonValueKind.Number ? adEl.GetInt32() : 0;

        var fromEl = legEl.GetProperty("from");
        var toEl = legEl.GetProperty("to");

        var fromName = CleanStopName(fromEl.GetProperty("name").GetString() ?? "");
        var fromLat = fromEl.GetProperty("lat").GetDouble();
        var fromLon = fromEl.GetProperty("lon").GetDouble();
        var fromPlatform = GetNestedString(fromEl, "stop", "platformCode");

        var toName = CleanStopName(toEl.GetProperty("name").GetString() ?? "");
        var toLat = toEl.GetProperty("lat").GetDouble();
        var toLon = toEl.GetProperty("lon").GetDouble();
        var toPlatform = GetNestedString(toEl, "stop", "platformCode");

        string? shortName = null;
        string? longName = null;
        string? color = null;
        string? textColor = null;
        string? agency = null;

        if (legEl.TryGetProperty("route", out var routeEl) && routeEl.ValueKind == JsonValueKind.Object)
        {
            shortName = GetString(routeEl, "shortName");
            longName = GetString(routeEl, "longName");
            color = GetString(routeEl, "color");
            textColor = GetString(routeEl, "textColor");
            agency = GetNestedString(routeEl, "agency", "name");
        }

        string? tripShort = null;
        string? headsign = null;
        if (legEl.TryGetProperty("trip", out var tripEl) && tripEl.ValueKind == JsonValueKind.Object)
        {
            tripShort = GetString(tripEl, "tripShortName");
            headsign = GetString(tripEl, "tripHeadsign");
        }

        var (displayLine, trainNumber) = FormatLineLabel(mode, shortName, longName, tripShort);
        var (bg, fg) = ResolveBadgeColors(mode, color, textColor, displayLine);

        return new TransitLeg(
            Mode: mode,
            StartTime: start,
            EndTime: end,
            DurationSeconds: duration,
            DistanceMeters: distance,
            IsRealTime: realTime,
            DepartureDelaySeconds: depDelay,
            ArrivalDelaySeconds: arrDelay,
            FromName: fromName,
            FromLat: fromLat,
            FromLon: fromLon,
            FromPlatform: fromPlatform,
            ToName: toName,
            ToLat: toLat,
            ToLon: toLon,
            ToPlatform: toPlatform,
            DisplayLine: displayLine,
            Headsign: headsign,
            TrainNumber: trainNumber,
            AgencyName: agency,
            BadgeBgColor: bg,
            BadgeTextColor: fg);
    }

    private static (string DisplayLine, string? TrainNumber) FormatLineLabel(
        string mode,
        string? shortName,
        string? longName,
        string? tripShort)
    {
        if (mode.Equals("WALK", StringComparison.OrdinalIgnoreCase))
            return ("Walk", null);

        string? trainNumber = null;
        if (!string.IsNullOrWhiteSpace(tripShort))
        {
            var m = TrainNumberRegex().Match(tripShort);
            if (m.Success) trainNumber = m.Value;
        }

        var cleanShort = StripHtml(shortName);
        if (!string.IsNullOrWhiteSpace(cleanShort))
            return (cleanShort, trainNumber);

        // MÁV rail often puts an MNR2007 icon span in shortName; longName or tripShort has the real label
        if (!string.IsNullOrWhiteSpace(longName))
        {
            var trimmed = longName.Trim();
            // e.g. "Z30", "G43", "S30", "IC BAKONY"
            if (trimmed.Length <= 14 && !trimmed.Contains('/'))
                return (trimmed, trainNumber);

            // e.g. "S 9792/9793/9794/9795/9796/9797" -> "S 9796" or "Fast 9796"
            if (trainNumber is not null)
            {
                if (trimmed.StartsWith("IC ", StringComparison.OrdinalIgnoreCase))
                    return ($"IC {trainNumber}", trainNumber);
                if (tripShort?.Contains("fast", StringComparison.OrdinalIgnoreCase) == true)
                    return ($"Fast {trainNumber}", trainNumber);
                if (tripShort?.Contains("InterCity", StringComparison.OrdinalIgnoreCase) == true)
                    return ($"IC {trainNumber}", trainNumber);
                return ($"Train {trainNumber}", trainNumber);
            }

            // Coupled train longName like "Gy Bahnkultur Erlebniszug/BAKONY"
            var slashIdx = trimmed.LastIndexOf('/');
            if (slashIdx >= 0 && slashIdx < trimmed.Length - 1)
                return (trimmed[(slashIdx + 1)..].Trim(), trainNumber);

            return (trimmed.Length > 16 ? trimmed[..16] : trimmed, trainNumber);
        }

        if (trainNumber is not null)
            return ($"Train {trainNumber}", trainNumber);

        return (mode, null);
    }

    private static (string Bg, string Fg) ResolveBadgeColors(string mode, string? rawBg, string? rawFg, string displayLine)
    {
        var bg = NormalizeHex(rawBg);
        var fg = NormalizeHex(rawFg);

        // MÁV uses FEFEFE (white) with green/blue text for some fast trains; invert or give crisp badge on dark UI
        if (bg is null or "#FFFFFF" or "#FEFEFE" or "#C0C0C0")
        {
            if (mode.Equals("RAIL", StringComparison.OrdinalIgnoreCase))
            {
                if (displayLine.StartsWith("IC", StringComparison.OrdinalIgnoreCase))
                    return ("#1D4ED8", "#FFFFFF");
                if (displayLine.StartsWith("Z", StringComparison.OrdinalIgnoreCase) || displayLine.StartsWith("G", StringComparison.OrdinalIgnoreCase))
                    return ("#FACC15", "#111827");
                return (fg is not null && fg != "#000000" ? fg : "#15803D", "#FFFFFF");
            }
            if (mode.Equals("COACH", StringComparison.OrdinalIgnoreCase))
                return ("#EA580C", "#FFFFFF");
            if (mode.Equals("BUS", StringComparison.OrdinalIgnoreCase))
                return ("#0284C7", "#FFFFFF");
            if (mode.Equals("TRAM", StringComparison.OrdinalIgnoreCase))
                return ("#FACC15", "#111827");
            if (mode.Equals("SUBWAY", StringComparison.OrdinalIgnoreCase))
                return ("#4CA22F", "#FFFFFF");
            return ("#334155", "#F8FAFC");
        }

        return (bg, fg ?? "#FFFFFF");
    }

    private static IReadOnlyList<RouteItinerary> Deduplicate(List<RouteItinerary> items)
    {
        var seen = new Dictionary<string, RouteItinerary>();
        foreach (var it in items)
        {
            var sig = string.Join("|", it.Legs
                .Where(l => !l.IsWalk)
                .Select(l => $"{l.Mode}:{l.StartTime.ToUnixTimeSeconds()}:{l.EndTime.ToUnixTimeSeconds()}:{l.FromName}:{l.ToName}"));

            if (!seen.TryGetValue(sig, out var existing))
            {
                seen[sig] = it;
            }
            else
            {
                // Prefer shorter/cleaner display names (e.g. "IC BAKONY" over "Gy Bahnkultur...")
                var existingLen = existing.Legs.Where(l => !l.IsWalk).Sum(l => l.DisplayLine.Length);
                var newLen = it.Legs.Where(l => !l.IsWalk).Sum(l => l.DisplayLine.Length);
                if (newLen < existingLen)
                    seen[sig] = it;
            }
        }

        return seen.Values.ToList();
    }

    private static string? NormalizeHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var clean = hex.Trim().TrimStart('#');
        return clean.Length == 6 ? $"#{clean.ToUpperInvariant()}" : null;
    }

    private static string CleanStopName(string name)
    {
        if (name == "Origin") return "Start";
        if (name == "Destination") return "Destination";
        return name.Replace("Budapest, ", "");
    }

    private static string StripHtml(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        if (!input.Contains('<')) return input.Trim();
        var stripped = HtmlTagRegex().Replace(input, "");
        stripped = HtmlEntityRegex().Replace(stripped, "");
        return stripped.Trim();
    }

    private static string? GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? GetNestedString(JsonElement el, string prop1, string prop2) =>
        el.TryGetProperty(prop1, out var v1) && v1.ValueKind == JsonValueKind.Object ? GetString(v1, prop2) : null;

    private static DateTimeOffset FromEpochMs(long ms) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ms), BudapestTz);

    private static TimeZoneInfo ResolveBudapestTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Budapest"); }
        catch
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("Central European Standard Time"); }
            catch { return TimeZoneInfo.Local; }
        }
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex("&#?[a-zA-Z0-9]+;")]
    private static partial Regex HtmlEntityRegex();

    [GeneratedRegex(@"\b\d{3,5}\b")]
    private static partial Regex TrainNumberRegex();
}
