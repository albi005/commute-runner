using CommuteApp.Models;

namespace CommuteApp.Services;

public static class CommuteLocations
{
    public static readonly CommutePlace Schonherz = new(
        Id: "schonherz",
        ShortName: "Schönherz",
        City: "Budapest XI",
        Address: "Irinyi József utca 42, Schönherz Kollégium, 1117",
        Lat: 47.4729283,
        Lon: 19.0531429);

    public static readonly CommutePlace AlphaVet = new(
        Id: "alphavet",
        ShortName: "Alpha-Vet",
        City: "Székesfehérvár",
        Address: "Homoksor 7, Alpha-Vet Állatkórház, 8000",
        Lat: 47.1725790,
        Lon: 18.4107793);

    public static (CommutePlace From, CommutePlace To) GetEndpoints(CommuteDirection direction) =>
        direction == CommuteDirection.ToSzekesfehervar
            ? (Schonherz, AlphaVet)
            : (AlphaVet, Schonherz);
}
