namespace CommuteApp.Models;

public sealed record CommutePlace(
    string Id,
    string ShortName,
    string City,
    string Address,
    double Lat,
    double Lon);

public sealed record GeoPoint(double Lat, double Lon, double? AccuracyMeters = null);

public enum CommuteDirection
{
    ToSzekesfehervar, // Schönherz -> Alpha-Vet
    ToBudapest        // Alpha-Vet -> Schönherz
}

public enum RouteSortMode
{
    Catchable,
    Fastest,
    LeastWalk,
    TrainOnly
}

public sealed record TransitLeg(
    string Mode, // WALK, SUBWAY, TRAM, BUS, COACH, RAIL
    DateTimeOffset StartTime,
    DateTimeOffset EndTime,
    int DurationSeconds,
    double DistanceMeters,
    bool IsRealTime,
    int DepartureDelaySeconds,
    int ArrivalDelaySeconds,
    string FromName,
    double FromLat,
    double FromLon,
    string? FromPlatform,
    string ToName,
    double ToLat,
    double ToLon,
    string? ToPlatform,
    string DisplayLine,
    string? Headsign,
    string? TrainNumber,
    string? AgencyName,
    string BadgeBgColor,
    string BadgeTextColor)
{
    public bool IsWalk => Mode.Equals("WALK", StringComparison.OrdinalIgnoreCase);
    public bool IsRail => Mode.Equals("RAIL", StringComparison.OrdinalIgnoreCase);
    public bool IsCoach => Mode.Equals("COACH", StringComparison.OrdinalIgnoreCase);
    public int DepartureDelayMinutes => (int)Math.Round(DepartureDelaySeconds / 60.0);
    public int ArrivalDelayMinutes => (int)Math.Round(ArrivalDelaySeconds / 60.0);
}

public sealed record RouteItinerary(
    string Id,
    DateTimeOffset StartTime,
    DateTimeOffset EndTime,
    int DurationSeconds,
    double WalkDistanceMeters,
    IReadOnlyList<TransitLeg> Legs)
{
    public int DurationMinutes => (int)Math.Round(DurationSeconds / 60.0);
    public int TransferCount => Math.Max(0, Legs.Count(l => !l.IsWalk) - 1);
    public bool HasLiveData => Legs.Any(l => l.IsRealTime);
    public bool UsesTrain => Legs.Any(l => l.IsRail);
    public bool UsesCoach => Legs.Any(l => l.IsCoach);
    public TransitLeg? FirstTransitLeg => Legs.FirstOrDefault(l => !l.IsWalk);
    public TransitLeg? MainIntercityLeg => Legs.FirstOrDefault(l => l.IsRail || l.IsCoach);
    public TransitLeg? InitialWalkLeg => Legs.Count > 0 && Legs[0].IsWalk ? Legs[0] : null;
}

public enum PaceUrgency
{
    Chill,      // < 3.8 km/h or plenty of buffer
    Walk,       // 3.8 - 5.5 km/h
    Brisk,      // 5.5 - 7.5 km/h
    Run,        // 7.5 - 10.5 km/h
    Sprint,     // 10.5 - 15.0 km/h
    Missed,     // > 15.0 km/h or already departed
    Planned     // Non-live future search
}

public sealed record PaceAssessment(
    PaceUrgency Urgency,
    string Headline,
    string Subtext,
    double RequiredSpeedKmh,
    double? PaceMinPerKm,
    double DistanceToFirstStopMeters,
    TimeSpan TimeUntilFirstDeparture,
    TimeSpan BufferAtNormalWalk,
    bool UsedLiveGps,
    string? TightTransferWarning,
    string? DelayBonusNote);
