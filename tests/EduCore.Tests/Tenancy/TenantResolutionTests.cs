using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Api.Controllers;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Tenancy;

[Collection(ApiCollection.Name)]
public sealed class TenantResolutionTests(ApiFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();

    private async Task<HttpResponseMessage> GetAsync(string url, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return await _client.SendAsync(request);
    }

    private async Task<CentreInfoResponse> GetCentreAsync(string url, params (string Name, string Value)[] headers)
    {
        using var response = await GetAsync(url, headers);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var centre = await response.Content.ReadFromJsonAsync<CentreInfoResponse>();
        Assert.NotNull(centre);
        return centre;
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    // Scenario 8: multiple domains registered to the same centre resolve to the same tenant.
    [Theory]
    [InlineData("https://alnoor.test/api/centre")]
    [InlineData("https://alnoor-eg.test/api/centre")]
    [InlineData("https://www.alnoor.test/api/centre")]
    [InlineData("https://ALNOOR.TEST/api/centre")]
    [InlineData("https://alnoor.test:8443/api/centre")]
    public async Task All_domains_of_a_centre_resolve_to_that_centre(string url)
    {
        var centre = await GetCentreAsync(url);

        Assert.Equal("alnoor", centre.Slug);
        Assert.Equal("alnoor.test", centre.PrimaryHostName);
    }

    // Scenario 9: domains registered to different centres resolve to different tenants.
    [Fact]
    public async Task Domains_of_different_centres_resolve_to_different_centres()
    {
        var alnoor = await GetCentreAsync("https://alnoor.test/api/centre");
        var mostakbal = await GetCentreAsync("https://mostakbal.test/api/centre");

        Assert.Equal("alnoor", alnoor.Slug);
        Assert.Equal("mostakbal", mostakbal.Slug);
    }

    // Scenario 6: unknown domains cannot access tenant data.
    [Theory]
    [InlineData("https://unknown.test/api/centre")]
    [InlineData("https://localhost/api/centre")]
    [InlineData("https://alnoor.test.evil.example/api/centre")]
    [InlineData("https://evil-alnoor.test/api/centre")]
    public async Task Unknown_domain_gets_404_on_api(string url)
    {
        using var response = await GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("unknown_domain", await ProblemCodeAsync(response));
        Assert.DoesNotContain("Centre", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://unknown.test/")]
    [InlineData("https://unknown.test/students")]
    [InlineData("https://unknown.test/index.html")]
    public async Task Unknown_domain_does_not_get_the_application_shell(string url)
    {
        using var response = await GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("<app-root", body, StringComparison.Ordinal);
    }

    // Scenario 7: deactivated centres cannot use their tenant functionality.
    [Fact]
    public async Task Suspended_centre_gets_403_on_api()
    {
        using var response = await GetAsync("https://suspended.test/api/centre");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("centre_suspended", await ProblemCodeAsync(response));
    }

    // The tenant comes only from the Host header, never from client-supplied values.
    [Fact]
    public async Task Forwarded_host_header_cannot_select_a_tenant()
    {
        using var unknown = await GetAsync("https://unknown.test/api/centre", ("X-Forwarded-Host", "alnoor.test"));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var centre = await GetCentreAsync("https://alnoor.test/api/centre", ("X-Forwarded-Host", "mostakbal.test"));
        Assert.Equal("alnoor", centre.Slug);
    }

    [Fact]
    public async Task Client_supplied_centre_id_is_ignored()
    {
        var otherId = fixture.Centres.Mostakbal.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var centre = await GetCentreAsync(
            $"https://alnoor.test/api/centre?centreId={otherId}",
            ("X-Centre-Id", otherId));

        Assert.Equal("alnoor", centre.Slug);
    }

    [Fact]
    public async Task Health_check_works_on_any_host_without_tenant_data()
    {
        using var response = await GetAsync("https://unknown.test/api/health");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("alnoor", body, StringComparison.OrdinalIgnoreCase);
    }
}
