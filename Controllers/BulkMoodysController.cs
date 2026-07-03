using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace ABMB.ProxyApi.Controllers;

public class BulkFacilityResult
{
    public int Index { get; set; }
    public bool Success { get; set; }
    public FacilityFloodResult? Data { get; set; }
    public string? Error { get; set; }
}

[ApiController]
[Route("api/bulk-moodys")]
public class BulkMoodysController : ControllerBase
{
    private const int MaxBatchSize = 50;
    private const int MaxConcurrency = 8;

    private readonly IConfiguration _config;
    private readonly HttpClient _http;

    public BulkMoodysController(IConfiguration config, IHttpClientFactory httpClientFactory)
    {
        _config = config;
        _http = httpClientFactory.CreateClient("ProxyClient");
    }

    [HttpPost("flood-risk")]
    public async Task<IActionResult> FloodRisk([FromBody] List<FacilityRequest> facilities)
    {
        var apiKey = _config["Moodys:ApiKey"];
        var baseUrl = _config["Moodys:BaseUrl"];

        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(baseUrl))
            return StatusCode(500, new { error = "Moody config missing" });

        if (facilities == null || facilities.Count == 0)
            return BadRequest(new { error = "At least one facility is required" });

        if (facilities.Count > MaxBatchSize)
            return BadRequest(new { error = $"Batch size exceeds the limit of {MaxBatchSize}" });

        using var throttle = new SemaphoreSlim(MaxConcurrency);

        var tasks = facilities.Select(async (facility, index) =>
        {
            await throttle.WaitAsync();
            try
            {
                var data = await MoodysApiClient.GetFloodRiskAsync(_http, baseUrl, apiKey, facility);
                return new BulkFacilityResult { Index = index, Success = true, Data = data };
            }
            catch (Exception ex)
            {
                return new BulkFacilityResult { Index = index, Success = false, Error = ex.Message };
            }
            finally
            {
                throttle.Release();
            }
        });

        var results = (await Task.WhenAll(tasks)).OrderBy(r => r.Index).ToList();

        return Ok(new
        {
            total = results.Count,
            succeeded = results.Count(r => r.Success),
            failed = results.Count(r => !r.Success),
            results
        });
    }
}
