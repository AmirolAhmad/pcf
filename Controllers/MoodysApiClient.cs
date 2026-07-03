using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ABMB.ProxyApi.Controllers;

public class FacilityFloodResult
{
    public string ScoreJobId { get; set; } = "";
    public string ImpactJobId { get; set; } = "";
    public string Status { get; set; } = "FINISHED";
    public double FloodsScore { get; set; }
    public string FloodsRiskLevel { get; set; } = "";
    public double FloodsAdrStdDev { get; set; }
}

public static class MoodysApiClient
{
    public static async Task<FacilityFloodResult> GetFloodRiskAsync(
        HttpClient http, string baseUrl, string apiKey, FacilityRequest facility)
    {
        var scorePayload = BuildPayload("2023.3", facility);
        var impactPayload = BuildPayload("P.2023.2", facility);

        var scoreJobId = await CreateJob(http, $"{baseUrl}/v1/score-facilities/jobs", scorePayload, apiKey);
        var scoreResult = await WaitForJob(http, $"{baseUrl}/jobs/{scoreJobId}", apiKey);

        var impactJobId = await CreateJob(http, $"{baseUrl}/v1/score-facilities-impact/jobs", impactPayload, apiKey);
        var impactResult = await WaitForJob(http, $"{baseUrl}/jobs/{impactJobId}", apiKey);

        var scoreOutput = scoreResult.GetProperty("output")[0];
        var scoreFloods = scoreOutput.GetProperty("risk_categories").GetProperty("Floods");

        var impactOutput = impactResult.GetProperty("output")[0];
        var impactFloods = impactOutput.GetProperty("risk_categories").GetProperty("Floods");

        return new FacilityFloodResult
        {
            ScoreJobId = scoreJobId,
            ImpactJobId = impactJobId,
            Status = "FINISHED",
            FloodsScore = scoreFloods.GetProperty("score").GetDouble(),
            FloodsRiskLevel = scoreFloods.GetProperty("risk_level").GetString() ?? "",
            FloodsAdrStdDev = impactFloods.GetProperty("adr_std_dev").GetDouble()
        };
    }

    private static object BuildPayload(string model, FacilityRequest f)
    {
        return new
        {
            m = model,
            th = "2030",
            rcp = "RCP8.5",
            facilities = new[]
            {
                new
                {
                    id = "1",
                    name = f.Name,
                    activity = f.Activity,
                    street1 = f.Street1,
                    city = f.City,
                    state = f.State,
                    postal_code = f.PostalCode,
                    country = f.Country,
                    latitude = f.Latitude,
                    longitude = f.Longitude
                }
            }
        };
    }

    private static async Task<string> CreateJob(HttpClient http, string url, object payload, string apiKey)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Authorization = new AuthenticationHeaderValue(apiKey);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        var resp = await http.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
            throw new Exception($"Moody POST failed: {body}");

        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("job_id").ToString();
    }

    private static async Task<JsonElement> WaitForJob(HttpClient http, string url, string apiKey)
    {
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(2000);

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue(apiKey);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var resp = await http.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();

            if (!resp.IsSuccessStatusCode)
                throw new Exception($"Moody GET failed: {body}");

            using var json = JsonDocument.Parse(body);
            var root = json.RootElement.Clone();

            var status = root.GetProperty("status").GetString();

            if (status == "FINISHED")
                return root;

            if (status == "FAILED")
                throw new Exception($"Moody job failed: {body}");
        }

        throw new Exception("Moody job timeout");
    }
}
