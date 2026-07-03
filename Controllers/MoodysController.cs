using Microsoft.AspNetCore.Mvc;

namespace ABMB.ProxyApi.Controllers;

[ApiController]
[Route("api/moodys")]
public class MoodysController : ControllerBase
{
    private readonly IConfiguration _config;
    private readonly HttpClient _http;

    public MoodysController(IConfiguration config, IHttpClientFactory httpClientFactory)
    {
        _config = config;
        _http = httpClientFactory.CreateClient("ProxyClient");
    }

    [HttpPost("flood-risk")]
    public async Task<IActionResult> FloodRisk([FromBody] FacilityRequest facility)
    {
        var apiKey = _config["Moodys:ApiKey"];
        var baseUrl = _config["Moodys:BaseUrl"];

        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(baseUrl))
            return StatusCode(500, new { error = "Moody config missing" });

        try
        {
            var result = await MoodysApiClient.GetFloodRiskAsync(_http, baseUrl, apiKey, facility);

            return Ok(new
            {
                scoreJobId = result.ScoreJobId,
                impactJobId = result.ImpactJobId,
                status = result.Status,
                floodsScore = result.FloodsScore,
                floodsRiskLevel = result.FloodsRiskLevel,
                floodsAdrStdDev = result.FloodsAdrStdDev
            });
        }
        catch (Exception ex)
        {
            return StatusCode(502, new { error = ex.Message });
        }
    }
}

public class FacilityRequest
{
    public string Name { get; set; } = "berkeley office";
    public string Activity { get; set; } = "office";
    public string Street1 { get; set; } = "";
    public string City { get; set; } = "";
    public string State { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Country { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}