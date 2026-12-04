using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using Azure.Core;
using Azure.Identity;

const int ExitSuccess = 0;
const int ExitFailure = 1;
const int ExitConfigurationError = 2;
const int DefaultTimeoutSeconds = 300;

var endpointSetting = Environment.GetEnvironmentVariable("BANKHOLIDAYS_UPDATE_URL");
if (!Uri.TryCreate(endpointSetting, UriKind.Absolute, out var endpoint) ||
    (endpoint.Scheme != Uri.UriSchemeHttps && endpoint.Scheme != Uri.UriSchemeHttp))
{
    Console.Error.WriteLine("BANKHOLIDAYS_UPDATE_URL must be set to an absolute http(s) URL of the existing update endpoint.");
    return ExitConfigurationError;
}

var allowHttp = string.Equals(Environment.GetEnvironmentVariable("BANKHOLIDAYS_ALLOW_HTTP"), "true", StringComparison.OrdinalIgnoreCase);
if (endpoint.Scheme == Uri.UriSchemeHttp && !allowHttp)
{
    Console.Error.WriteLine("BANKHOLIDAYS_UPDATE_URL must use https. Set BANKHOLIDAYS_ALLOW_HTTP=true only for local testing.");
    return ExitConfigurationError;
}

var timeoutSetting = Environment.GetEnvironmentVariable("BANKHOLIDAYS_UPDATE_TIMEOUT_SECONDS");
var timeoutSeconds = DefaultTimeoutSeconds;
if (!string.IsNullOrWhiteSpace(timeoutSetting) && (!int.TryParse(timeoutSetting, out timeoutSeconds) || timeoutSeconds <= 0))
{
    Console.Error.WriteLine("BANKHOLIDAYS_UPDATE_TIMEOUT_SECONDS must be a positive whole number of seconds.");
    return ExitConfigurationError;
}

using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    shutdown.Cancel();
};
// ACA stops job replicas with SIGTERM.
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
{
    context.Cancel = true;
    shutdown.Cancel();
});

// Redirects are treated as failures so a login or error page can never be reported as success.
using var handler = new HttpClientHandler { AllowAutoRedirect = false };
using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

var target = endpoint.GetLeftPart(UriPartial.Path);
var stopwatch = Stopwatch.StartNew();
Console.WriteLine($"Triggering bank holiday update: POST {target} (timeout {timeoutSeconds}s)");

try
{
    using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);

    // The update endpoint requires an Entra ID token with the BankHolidays.Refresh app role.
    // DefaultAzureCredential uses the managed identity selected by AZURE_CLIENT_ID in Azure.
    var tokenScope = Environment.GetEnvironmentVariable("BANKHOLIDAYS_TOKEN_SCOPE");
    if (!string.IsNullOrWhiteSpace(tokenScope))
    {
        var token = await new DefaultAzureCredential().GetTokenAsync(new TokenRequestContext(new[] { tokenScope }), timeout.Token);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
    }

    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

    if (response.StatusCode == HttpStatusCode.OK)
    {
        Console.WriteLine($"Bank holiday update succeeded: HTTP 200 in {stopwatch.ElapsedMilliseconds} ms.");
        return ExitSuccess;
    }

    Console.Error.WriteLine($"Bank holiday update failed: HTTP {(int)response.StatusCode} {response.ReasonPhrase} in {stopwatch.ElapsedMilliseconds} ms.");
    return ExitFailure;
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
{
    Console.Error.WriteLine($"Bank holiday update cancelled after {stopwatch.ElapsedMilliseconds} ms; the server-side update outcome is unknown.");
    return ExitFailure;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine($"Bank holiday update timed out after {timeoutSeconds}s; the server-side update outcome is unknown.");
    return ExitFailure;
}
catch (HttpRequestException ex)
{
    Console.Error.WriteLine($"Bank holiday update request failed after {stopwatch.ElapsedMilliseconds} ms: {ex.Message}");
    return ExitFailure;
}
catch (AuthenticationFailedException ex)
{
    Console.Error.WriteLine($"Bank holiday update could not obtain an access token: {ex.Message}");
    return ExitFailure;
}
