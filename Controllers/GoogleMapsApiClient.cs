namespace ABMB.ProxyApi.Controllers;

public class GoogleMapsResult
{
    public bool Success { get; set; }
    public int StatusCode { get; set; }
    public string Body { get; set; } = "";
}

public static class GoogleMapsApiClient
{
    public static async Task<GoogleMapsResult> ReverseGeocodeAsync(HttpClient http, string apiKey, double lat, double lng)
    {
        var url = $"https://maps.googleapis.com/maps/api/geocode/json?latlng={lat},{lng}&key={apiKey}";
        return await Send(http, url);
    }

    public static async Task<GoogleMapsResult> GeocodeAsync(HttpClient http, string apiKey, string address)
    {
        var url = $"https://maps.googleapis.com/maps/api/geocode/json?address={Uri.EscapeDataString(address)}&key={apiKey}";
        return await Send(http, url);
    }

    private static async Task<GoogleMapsResult> Send(HttpClient http, string url)
    {
        var response = await http.GetAsync(url);
        var content = await response.Content.ReadAsStringAsync();

        return new GoogleMapsResult
        {
            Success = response.IsSuccessStatusCode,
            StatusCode = (int)response.StatusCode,
            Body = content
        };
    }
}
