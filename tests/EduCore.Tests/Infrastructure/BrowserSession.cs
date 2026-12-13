using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EduCore.Tests.Infrastructure;

/// <summary>
/// A minimal browser for one origin: keeps cookies by name and echoes the XSRF-TOKEN cookie
/// in the X-XSRF-TOKEN header on unsafe requests, as the Angular client does.
/// Cookies are handled by hand so a test can copy them to another host on purpose.
/// </summary>
public sealed class BrowserSession : IDisposable
{
    private readonly HttpClient _client;

    public BrowserSession(WebApplicationFactory<Program> factory, string host)
    {
        ArgumentNullException.ThrowIfNull(factory);
        Host = host;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
    }

    public string Host { get; set; }

    public Dictionary<string, string> Cookies { get; } = new(StringComparer.Ordinal);

    /// <summary>When false, unsafe requests are sent without the X-XSRF-TOKEN header.</summary>
    public bool SendXsrfHeader { get; set; } = true;

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null) => SendAsync(HttpMethod.Post, path, body);

    /// <summary>Fetches the session endpoint, which issues the antiforgery cookies.</summary>
    public async Task StartAsync()
    {
        using var response = await GetAsync("/api/auth/session");
        response.EnsureSuccessStatusCode();
    }

    public async Task<HttpResponseMessage> LoginAsync(string login, string password)
    {
        if (!Cookies.ContainsKey("XSRF-TOKEN"))
        {
            await StartAsync();
        }

        return await PostAsync("/api/auth/login", new { login, password });
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, new Uri($"https://{Host}{path}"));
        if (body is HttpContent content)
        {
            request.Content = content;
        }
        else if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (Cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        if (SendXsrfHeader && method != HttpMethod.Get && Cookies.TryGetValue("XSRF-TOKEN", out var xsrf))
        {
            request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
        }

        var response = await _client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var header in setCookies)
            {
                var pair = header.Split(';', 2)[0];
                var separator = pair.IndexOf('=', StringComparison.Ordinal);
                var name = pair[..separator];
                var value = pair[(separator + 1)..];
                var expired = header.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase);
                if (expired || value.Length == 0)
                {
                    Cookies.Remove(name);
                }
                else
                {
                    Cookies[name] = value;
                }
            }
        }

        return response;
    }

    public void Dispose() => _client.Dispose();
}
