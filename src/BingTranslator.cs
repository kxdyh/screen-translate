using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenTranslate;

internal sealed partial class BingTranslator(HttpClient direct, HttpClient system)
{
    internal const int ChunkLimit = 1000;

    private const string WebUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    private static readonly Uri ChinaPage = new("https://cn.bing.com/translator");
    private static readonly Uri GlobalPage = new("https://www.bing.com/translator");
    private readonly SemaphoreSlim _sessionGate = new(1);
    private Session? _session;

    private sealed record Session(HttpClient Client, Uri Page, string Impression, string Instance, string Key,
                                  string Token, DateTimeOffset ExpiresAt)
    {
        private int _sequence;
        internal string NextSequence() => Interlocked.Increment(ref _sequence).ToString(CultureInfo.InvariantCulture);
    }

    internal async Task<string> TranslateAsync(string text, string target, CancellationToken cancellationToken)
    {
        var session = await GetSessionAsync(cancellationToken).ConfigureAwait(false);
        string origin = session.Page.GetLeftPart(UriPartial.Authority);
        string endpoint = $"{origin}/ttranslatev3?isVertical=1&&IG={session.Impression}&IID={session.Instance}&SFX={session.NextSequence()}";
        string language = target switch { "zh-CN" => "zh-Hans", "zh-TW" => "zh-Hant", _ => target };
        using var request = CreateRequest(HttpMethod.Post, new Uri(endpoint));
        request.Headers.Referrer = session.Page;
        request.Headers.Add("Origin", origin);
        request.Content = new FormUrlEncodedContent([
            new("fromLang", "auto-detect"), new("to", language), new("text", text),
            new("token", session.Token), new("key", session.Key)
        ]);

        using var response = await session.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            Interlocked.CompareExchange(ref _session, null, session);
            throw new CloudException("必应翻译会话不可用，请稍后再按快捷键。");
        }
        EnsureAvailable(response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return ReadTranslation(json.RootElement);
    }

    private async Task<Session> GetSessionAsync(CancellationToken token)
    {
        await _sessionGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_session is { } active && active.ExpiresAt > DateTimeOffset.UtcNow)
                return active;

            using var directTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            directTimeout.CancelAfter(TimeSpan.FromSeconds(6));
            Session session;
            try
            {
                session = await OpenSessionAsync(direct, ChinaPage, directTimeout.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (!token.IsCancellationRequested && error is (HttpRequestException or IOException or OperationCanceledException))
            {
                session = await OpenSessionAsync(system, GlobalPage, token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            _session = session;
            return session;
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.UserAgent.ParseAdd(WebUserAgent);
        request.Headers.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.8");
        return request;
    }

    private static async Task<Session> OpenSessionAsync(HttpClient client, Uri page, CancellationToken token)
    {
        // Reuse the parameters and cookies supplied by Bing's public translator page.
        using var request = CreateRequest(HttpMethod.Get, page);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        EnsureAvailable(response.StatusCode);
        string html = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        string impression = ImpressionPattern().Match(html).Groups[1].Value;
        string instance = InstancePattern().Match(html).Groups[1].Value;
        string parameters = ParametersPattern().Match(html).Groups[1].Value;
        if (impression.Length == 0 || instance.Length == 0 || parameters.Length == 0)
            throw new CloudException("必应翻译网页未返回会话，请稍后重试。");

        using var json = JsonDocument.Parse(parameters);
        var values = json.RootElement;
        if (values.GetArrayLength() < 3 || values[0].ValueKind != JsonValueKind.Number
            || values[1].ValueKind != JsonValueKind.String || values[1].GetString() is not { Length: > 0 } sessionToken
            || values[2].ValueKind != JsonValueKind.Number || !values[2].TryGetInt64(out long lifetime) || lifetime <= 0)
        {
            throw new CloudException("必应翻译网页返回的会话格式异常。");
        }

        var expiry = DateTimeOffset.UtcNow.AddMilliseconds(Math.Clamp(lifetime - 15_000, 0, 3_600_000));
        return new Session(client, page, impression, instance, values[0].GetRawText(), sessionToken, expiry);
    }

    private static void EnsureAvailable(HttpStatusCode status)
    {
        if (status == HttpStatusCode.TooManyRequests)
            throw new CloudException("必应翻译暂时限流，请稍后再按快捷键。");
        if ((int)status is < 200 or >= 300)
            throw new CloudException($"必应翻译暂不可用（HTTP {(int)status}）。");
    }

    private static string ReadTranslation(JsonElement result)
    {
        if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("statusCode", out var status)
            && status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out int code))
        {
            EnsureAvailable((HttpStatusCode)code);
        }

        if (result.ValueKind == JsonValueKind.Array && result.GetArrayLength() > 0 && result[0].ValueKind == JsonValueKind.Object
            && result[0].TryGetProperty("translations", out var translations) && translations.ValueKind == JsonValueKind.Array
            && translations.GetArrayLength() > 0 && translations[0].ValueKind == JsonValueKind.Object
            && translations[0].TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
            && text.GetString()?.Trim() is { Length: > 0 } translated)
        {
            return translated;
        }

        throw new CloudException("必应翻译未返回译文，请稍后重试。");
    }

    [GeneratedRegex(@"\bIG\s*:\s*""([A-Za-z0-9]+)""")]
    private static partial Regex ImpressionPattern();

    [GeneratedRegex(@"<div\b(?=[^>]*\s+id=""rich_tta"")[^>]*\s+data-iid=""(translator\.[0-9.]+)""")]
    private static partial Regex InstancePattern();

    [GeneratedRegex(@"\bparams_AbusePreventionHelper\s*=\s*(\[[^\]\r\n]+\])")]
    private static partial Regex ParametersPattern();
}
