using Microsoft.AspNetCore.Mvc;

namespace ABMB.ProxyApi.Controllers;

[ApiController]
[Route("api/maps")]
public class MapsController : ControllerBase
{
    private readonly IConfiguration _config;
    private readonly HttpClient _http;

    public MapsController(IConfiguration config, IHttpClientFactory httpClientFactory)
    {
        _config = config;
        _http = httpClientFactory.CreateClient("ProxyClient");
    }

    [HttpGet("reverse-geocode")]
    public async Task<IActionResult> ReverseGeocode([FromQuery] double lat, [FromQuery] double lng)
    {
        var apiKey = _config["GoogleMaps:ApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey))
            return StatusCode(500, new { error = "Google Maps API key is missing" });

        var result = await GoogleMapsApiClient.ReverseGeocodeAsync(_http, apiKey, lat, lng);

        if (!result.Success)
            return StatusCode(result.StatusCode, result.Body);

        return Content(result.Body, "application/json");
    }

    [HttpGet("geocode")]
    public async Task<IActionResult> Geocode([FromQuery] string address)
    {
        var apiKey = _config["GoogleMaps:ApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey))
            return StatusCode(500, new { error = "Google Maps API key is missing" });

        var result = await GoogleMapsApiClient.GeocodeAsync(_http, apiKey, address);

        if (!result.Success)
            return StatusCode(result.StatusCode, result.Body);

        return Content(result.Body, "application/json");
    }
}