using CommuteApp.Models;

namespace CommuteApp.Services;

public static class PaceCalculator
{
    private const double NormalWalkSpeedMps = 5.0 / 3.6; // 5.0 km/h
    private const double BoardingBufferSeconds = 20.0;
    private const double UrbanDetourFactor = 1.22;

    public static PaceAssessment Evaluate(
        RouteItinerary itinerary,
        DateTimeOffset now,
        bool isLiveMode,
        GeoPoint? liveGps = null)
    {
        var firstTransit = itinerary.FirstTransitLeg;
        if (firstTransit is null)
        {
            return new PaceAssessment(
                PaceUrgency.Walk,
                "WALK ONLY",
                $"{Math.Round(itinerary.WalkDistanceMeters)}m total walk",
                5.0,
                12.0,
                itinerary.WalkDistanceMeters,
                TimeSpan.Zero,
                TimeSpan.Zero,
                false,
                null,
                null);
        }

        double distanceMeters;
        bool usedGps = false;

        if (isLiveMode && liveGps is not null)
        {
            distanceMeters = HaversineMeters(liveGps.Lat, liveGps.Lon, firstTransit.FromLat, firstTransit.FromLon) * UrbanDetourFactor;
            usedGps = true;
        }
        else if (itinerary.InitialWalkLeg is { } walkLeg)
        {
            distanceMeters = walkLeg.DistanceMeters;
        }
        else
        {
            distanceMeters = 50;
        }

        distanceMeters = Math.Max(15, distanceMeters);

        var timeUntilDep = firstTransit.StartTime - now;
        var normalWalkTime = TimeSpan.FromSeconds(distanceMeters / NormalWalkSpeedMps + BoardingBufferSeconds);
        var buffer = timeUntilDep - normalWalkTime;
        var tightTransfer = FindTightTransfer(itinerary);
        var delayBonus = FindDelayBonus(itinerary);

        if (!isLiveMode)
        {
            return new PaceAssessment(
                PaceUrgency.Planned,
                $"Leave {itinerary.StartTime:HH:mm}",
                $"{Math.Round(distanceMeters)}m walk to {firstTransit.FromName} ({firstTransit.DisplayLine} at {firstTransit.StartTime:HH:mm})",
                5.0,
                12.0,
                distanceMeters,
                timeUntilDep,
                buffer,
                false,
                tightTransfer,
                delayBonus);
        }

        if (timeUntilDep.TotalSeconds <= 10)
        {
            return new PaceAssessment(
                PaceUrgency.Missed,
                "DEPARTED",
                $"{firstTransit.DisplayLine} already left {firstTransit.FromName}",
                99,
                null,
                distanceMeters,
                timeUntilDep,
                buffer,
                usedGps,
                tightTransfer,
                delayBonus);
        }

        var effectiveSeconds = Math.Max(5.0, timeUntilDep.TotalSeconds - BoardingBufferSeconds);
        var requiredMps = distanceMeters / effectiveSeconds;
        var requiredKmh = requiredMps * 3.6;
        double? paceMinPerKm = requiredKmh > 0.5 ? 60.0 / requiredKmh : null;

        var distText = FormatMeters(distanceMeters);
        var paceText = FormatPace(paceMinPerKm);
        var countdownText = FormatCountdown(timeUntilDep);

        if (requiredKmh > 15.0)
        {
            return new PaceAssessment(
                PaceUrgency.Missed,
                "TOO LATE",
                $"Needs {requiredKmh:F1} km/h for {distText} — catch the next one",
                requiredKmh,
                paceMinPerKm,
                distanceMeters,
                timeUntilDep,
                buffer,
                usedGps,
                tightTransfer,
                delayBonus);
        }

        if (requiredKmh > 10.5)
        {
            return new PaceAssessment(
                PaceUrgency.Sprint,
                $"SPRINT · {requiredKmh:F1} km/h",
                $"{paceText} · {distText} to {firstTransit.FromName} in {countdownText}",
                requiredKmh,
                paceMinPerKm,
                distanceMeters,
                timeUntilDep,
                buffer,
                usedGps,
                tightTransfer,
                delayBonus);
        }

        if (requiredKmh > 7.5)
        {
            return new PaceAssessment(
                PaceUrgency.Run,
                $"JOG / RUN · {requiredKmh:F1} km/h",
                $"{paceText} · {distText} to {firstTransit.FromName} in {countdownText}",
                requiredKmh,
                paceMinPerKm,
                distanceMeters,
                timeUntilDep,
                buffer,
                usedGps,
                tightTransfer,
                delayBonus);
        }

        if (requiredKmh > 5.5)
        {
            return new PaceAssessment(
                PaceUrgency.Brisk,
                $"FAST WALK · {requiredKmh:F1} km/h",
                $"{distText} to {firstTransit.FromName} in {countdownText}",
                requiredKmh,
                paceMinPerKm,
                distanceMeters,
                timeUntilDep,
                buffer,
                usedGps,
                tightTransfer,
                delayBonus);
        }

        if (requiredKmh > 3.8)
        {
            return new PaceAssessment(
                PaceUrgency.Walk,
                $"WALK NOW · {requiredKmh:F1} km/h",
                $"{distText} to {firstTransit.FromName} · leaves in {countdownText}",
                requiredKmh,
                paceMinPerKm,
                distanceMeters,
                timeUntilDep,
                buffer,
                usedGps,
                tightTransfer,
                delayBonus);
        }

        var leaveInText = buffer.TotalMinutes >= 1
            ? $"Leave in {(int)buffer.TotalMinutes}m {buffer.Seconds:D2}s"
            : "Leave soon";

        return new PaceAssessment(
            PaceUrgency.Chill,
            $"CHILL · {leaveInText}",
            $"{distText} easy walk · {firstTransit.DisplayLine} departs in {countdownText}",
            requiredKmh,
            paceMinPerKm,
            distanceMeters,
            timeUntilDep,
            buffer,
            usedGps,
            tightTransfer,
            delayBonus);
    }

    public static string FormatCountdown(TimeSpan span)
    {
        if (span.TotalSeconds <= 0) return "0:00";
        if (span.TotalHours >= 1)
            return $"{(int)span.TotalHours}h {span.Minutes:D2}m";
        return $"{(int)span.TotalMinutes}:{span.Seconds:D2}";
    }

    public static string FormatMeters(double meters) =>
        meters >= 1000 ? $"{meters / 1000.0:F1} km" : $"{Math.Round(meters)} m";

    public static string FormatPace(double? minPerKm)
    {
        if (minPerKm is null || minPerKm > 30) return "";
        var mins = (int)minPerKm.Value;
        var secs = (int)Math.Round((minPerKm.Value - mins) * 60);
        if (secs == 60) { mins++; secs = 0; }
        return $"{mins}:{secs:D2}/km";
    }

    private static string? FindTightTransfer(RouteItinerary itinerary)
    {
        for (int i = 0; i < itinerary.Legs.Count - 1; i++)
        {
            var cur = itinerary.Legs[i];
            if (cur.IsWalk) continue;

            // Find next non-walk leg
            double transferWalkMeters = 0;
            TransitLeg? nextTransit = null;
            for (int j = i + 1; j < itinerary.Legs.Count; j++)
            {
                if (itinerary.Legs[j].IsWalk)
                    transferWalkMeters += itinerary.Legs[j].DistanceMeters;
                else
                {
                    nextTransit = itinerary.Legs[j];
                    break;
                }
            }

            if (nextTransit is null) continue;

            var gapSeconds = (nextTransit.StartTime - cur.EndTime).TotalSeconds;
            var walkNeededSeconds = transferWalkMeters / NormalWalkSpeedMps;
            var slackSeconds = gapSeconds - walkNeededSeconds;

            if (slackSeconds < 180)
            {
                var gapMin = Math.Max(0, (int)Math.Round(gapSeconds / 60.0));
                return $"Tight transfer at {nextTransit.FromName} ({gapMin}m for {FormatMeters(transferWalkMeters)})";
            }
        }
        return null;
    }

    private static string? FindDelayBonus(RouteItinerary itinerary)
    {
        var delayed = itinerary.Legs
            .Where(l => !l.IsWalk && l.IsRealTime && l.DepartureDelayMinutes >= 2)
            .OrderByDescending(l => l.DepartureDelayMinutes)
            .FirstOrDefault();

        if (delayed is not null)
        {
            return $"+{delayed.DepartureDelayMinutes}m live delay on {delayed.DisplayLine} (extra time!)";
        }
        return null;
    }

    private static double HaversineMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371000.0;
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static double ToRad(double deg) => deg * Math.PI / 180.0;
}
