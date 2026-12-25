using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace C64UViewer.Services;

/// <summary>
/// Minimal client for the Ultimate REST API (/v1/streams). Since firmware 3.12 the
/// Ultimate can require a "Network Password", sent as the X-Password header on
/// every request; a missing or wrong password is answered with 403 Forbidden.
/// </summary>
public static class UltimateRestClient
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static Task StartStreamAsync(string host, string? password, string stream, string destination,
        CancellationToken token) =>
        // Keep the ':' of "ip:port" literal (valid in a query); the firmware's parser may not decode %3A.
        SendAsync(host, password,
            $"/v1/streams/{stream}:start?ip={Uri.EscapeDataString(destination).Replace("%3A", ":")}", token);

    /// <summary>
    /// Starts the video stream and asks for palette packets (firmware 3.16+). Older firmware rejects the
    /// unknown parameter with 400 and starts nothing.
    /// </summary>
    /// <returns>False if the firmware does not support this; the stream is not started then.</returns>
    public static async Task<bool> TryStartVideoWithPaletteAsync(string host, string? password, string destination,
        CancellationToken token)
    {
        try
        {
            await SendAsync(host, password,
                $"/v1/streams/video:start?ip={Uri.EscapeDataString(destination).Replace("%3A", ":")}&palette=1", token);
            return true;
        }
        catch (UltimateRestException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            return false;
        }
    }

    /// <summary>Name of the configured palette file; empty for the firmware's default colors, null if unknown.</summary>
    public static Task<string?> GetPaletteNameAsync(string host, string? password, CancellationToken token) =>
        GetSettingAsync(host, password, "U64 Specific Settings", "Palette Definition", token);

    /// <returns>Whether the Command Interface is switched on, or null if the firmware does not tell.</returns>
    public static async Task<bool?> IsCommandInterfaceEnabledAsync(string host, string? password,
        CancellationToken token)
    {
        try
        {
            return await GetSettingAsync(host, password, "C64 and Cartridge Settings", "Command Interface", token)
                switch { "Enabled" => true, "Disabled" => false, _ => null };
        }
        catch (UltimateRestException ex) when (ex.StatusCode != null)
        {
            return null;
        }
    }

    private static async Task<string?> GetSettingAsync(string host, string? password, string category, string item,
        CancellationToken token)
    {
        byte[] json = await SendAsync(host, password,
            $"/v1/configs/{Uri.EscapeDataString(category)}/{Uri.EscapeDataString(item)}", token, HttpMethod.Get);
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty(category).GetProperty(item).GetProperty("current").GetString();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Reads C64 memory as seen on the bus, including I/O registers.</summary>
    public static Task<byte[]> ReadMemoryAsync(string host, string? password, int address, int length,
        CancellationToken token) =>
        SendAsync(host, password, $"/v1/machine:readmem?address={address:X4}&length={length}", token, HttpMethod.Get);

    public static Task WriteMemoryAsync(string host, string? password, int address, byte value,
        CancellationToken token) =>
        SendAsync(host, password, $"/v1/machine:writemem?address={address:X4}&data={value:X2}", token);

    /// <summary>Stops the C64's CPU until <see cref="ResumeAsync"/>; the Ultimate itself keeps running.</summary>
    public static Task PauseAsync(string host, string? password, CancellationToken token) =>
        SendAsync(host, password, "/v1/machine:pause", token);

    public static Task ResumeAsync(string host, string? password, CancellationToken token) =>
        SendAsync(host, password, "/v1/machine:resume", token);

    public static Task StopStreamAsync(string host, string? password, string stream, CancellationToken token) =>
        SendAsync(host, password, $"/v1/streams/{stream}:stop", token);

    /// <summary>Accepts "192.168.1.64", "c64u.local:80" or "http://192.168.1.64/".</summary>
    public static Uri? BuildBaseUri(string? host)
    {
        host = host?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(host))
            return null;

        if (!host.Contains("://", StringComparison.Ordinal))
            host = "http://" + host;

        return Uri.TryCreate(host, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? new Uri(uri.GetLeftPart(UriPartial.Authority))
            : null;
    }

    private static async Task<byte[]> SendAsync(string host, string? password, string pathAndQuery,
        CancellationToken token, HttpMethod? method = null)
    {
        var baseUri = BuildBaseUri(host) ?? throw new UltimateRestException("Invalid C64U address.");
        using var request = new HttpRequestMessage(method ?? HttpMethod.Put, new Uri(baseUri, pathAndQuery));
        if (!string.IsNullOrEmpty(password))
            request.Headers.TryAddWithoutValidation("X-Password", password);

        HttpResponseMessage response;
        try
        {
            response = await Client.SendAsync(request, token);
        }
        catch (HttpRequestException ex)
        {
            throw new UltimateRestException($"C64U not reachable ({ex.Message}).", ex);
        }
        catch (TaskCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new UltimateRestException("C64U did not answer (timeout).", ex);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw new UltimateRestException(string.IsNullOrEmpty(password)
                    ? "C64U requires a network password."
                    : "C64U rejected the network password.");

            byte[] content = await response.Content.ReadAsByteArrayAsync(token);
            if (!response.IsSuccessStatusCode)
            {
                string body = Encoding.UTF8.GetString(content);
                // The firmware answers 404 when it cannot find the destination's MAC address,
                // typically when Wi-Fi and wired Ethernet are both enabled on the C64U.
                if (response.StatusCode == HttpStatusCode.NotFound &&
                    body.Contains("Resolve", StringComparison.OrdinalIgnoreCase))
                    throw new UltimateRestException(
                        "C64U cannot reach this PC. Disable Wi-Fi on the C64U and try again.");

                throw new UltimateRestException(
                    $"C64U error {(int)response.StatusCode}: {Shorten(body)}".TrimEnd(' ', ':'))
                {
                    StatusCode = response.StatusCode
                };
            }

            return content;
        }
    }

    private static string Shorten(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length <= 120 ? text : text[..120] + "…";
    }
}

public sealed class UltimateRestException(string message, Exception? inner = null) : Exception(message, inner)
{
    public HttpStatusCode? StatusCode { get; init; }
}
