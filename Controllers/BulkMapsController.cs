using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace ABMB.ProxyApi.Controllers;

public class LatLngPoint
{
    public double Lat { get; set; }
    public double Lng { get; set; }
}

public class BulkGeocodeResult
{
    public int Index { get; set; }
    public bool Success { get; set; }
    public JsonElement? Data { get; set; }
    public string? Error { get; set; }
}

[ApiController]
[Route("api/bulk-maps")]
public class BulkMapsController : ControllerBase
{
    private const int MaxBatchSize = 100;
    private const int MaxConcurrency = 8;

    private readonly IConfiguration _config;
    private readonly HttpClient _http;

    public BulkMapsController(IConfiguration config, IHttpClientFactory httpClientFactory)
    {
        _config = config;
        _http = httpClientFactory.CreateClient("ProxyClient");
    }

    [HttpPost("reverse-geocode")]
    public async Task<IActionResult> ReverseGeocode([FromBody] List<LatLngPoint> points)
    {
        var apiKey = _config["GoogleMaps:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            return StatusCode(500, new { error = "Google Maps API key is missing" });

        if (points == null || points.Count == 0)
            return BadRequest(new { error = "At least one point is required" });

        if (points.Count > MaxBatchSize)
            return BadRequest(new { error = $"Batch size exceeds the limit of {MaxBatchSize}" });

        var results = await RunBatch(points, (p) =>
            GoogleMapsApiClient.ReverseGeocodeAsync(_http, apiKey, p.Lat, p.Lng));

        return Ok(BuildResponse(results));
    }

    [HttpPost("geocode")]
    public async Task<IActionResult> Geocode([FromBody] List<string> addresses)
    {
        var apiKey = _config["GoogleMaps:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            return StatusCode(500, new { error = "Google Maps API key is missing" });

        if (addresses == null || addresses.Count == 0)
            return BadRequest(new { error = "At least one address is required" });

        if (addresses.Count > MaxBatchSize)
            return BadRequest(new { error = $"Batch size exceeds the limit of {MaxBatchSize}" });

        var results = await RunBatch(addresses, (a) =>
            GoogleMapsApiClient.GeocodeAsync(_http, apiKey, a));

        return Ok(BuildResponse(results));
    }

    private static async Task<List<BulkGeocodeResult>> RunBatch<T>(
        List<T> items, Func<T, Task<GoogleMapsResult>> call)
    {
        using var throttle = new SemaphoreSlim(MaxConcurrency);

        var tasks = items.Select(async (item, index) =>
        {
            await throttle.WaitAsync();
            try
            {
                var result = await call(item);
                return result.Success
                    ? new BulkGeocodeResult { Index = index, Success = true, Data = JsonDocument.Parse(result.Body).RootElement.Clone() }
                    : new BulkGeocodeResult { Index = index, Success = false, Error = result.Body };
            }
            catch (Exception ex)
            {
                return new BulkGeocodeResult { Index = index, Success = false, Error = ex.Message };
            }
            finally
            {
                throttle.Release();
            }
        });

        return (await Task.WhenAll(tasks)).OrderBy(r => r.Index).ToList();
    }

    private static object BuildResponse(List<BulkGeocodeResult> results) => new
    {
        total = results.Count,
        succeeded = results.Count(r => r.Success),
        failed = results.Count(r => !r.Success),
        results
    };
}
