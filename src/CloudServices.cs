using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenTranslate;

internal sealed class CloudException(string message) : Exception(message);

internal sealed class CloudServices : IDisposable
{
    private static readonly Uri OcrEndpoint = new("https://api.ocr.space/parse/image");
    private static readonly Uri TranslateEndpoint = new("https://translate.google.com/_/TranslateWebserverUi/data/batchexecute?rpcids=MkEWBc&hl=en&rt=c");
    private const string TranslateRpc = "MkEWBc";
    private static readonly JsonSerializerOptions RpcJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly HttpClient _direct = CreateClient(useProxy: false);
    private readonly HttpClient _system = CreateClient(useProxy: true);
    private readonly BingTranslator _bing;
    private OcrCache? _lastOcr;
    private TextCache? _lastTranslation;

    private sealed record OcrCache(string Fingerprint, string Key, string Text);
    private sealed record TextCache(string Original, string Target, TranslationProvider Provider, string Translation);

    internal CloudServices() => _bing = new BingTranslator(_direct, _system);

    private static HttpClient CreateClient(bool useProxy)
    {
        return new HttpClient(new SocketsHttpHandler
        {
            UseProxy = useProxy,
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(useProxy ? 6 : 3),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
    }

    internal async Task<string> RecognizeAsync(EncodedImage image, string apiKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string key = apiKey.Length == 0 ? "helloworld" : apiKey;
        string fingerprint = image.Fingerprint;
        if (_lastOcr is { } cached && cached.Fingerprint == fingerprint && cached.Key == key)
            return cached.Text;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(17));
        try
        {
            string recognized;
            try
            {
                recognized = await RequestOcrAsync(_direct, image, key, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (IsConnectionFailure(error, timeout.Token) && !HttpClient.DefaultProxy.IsBypassed(OcrEndpoint))
            {
                recognized = await RequestOcrAsync(_system, image, key, timeout.Token).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            _lastOcr = new OcrCache(fingerprint, key, recognized);
            return recognized;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CloudException("云端识别超时，请重试。");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            throw new CloudException("无法连接 OCR.Space，请检查网络后重试。");
        }
        catch (JsonException)
        {
            throw new CloudException("OCR.Space 返回异常，请稍后重试。");
        }
    }

    private static bool IsConnectionFailure(Exception error, CancellationToken token)
    {
        return !token.IsCancellationRequested && (error is OperationCanceledException
            or HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError });
    }

    private static async Task<string> RequestOcrAsync(HttpClient client, EncodedImage image, string key, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, OcrEndpoint)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        request.Headers.Add("apikey", key);
        var multipart = new MultipartFormDataContent();
        request.Content = multipart;
        var file = new ByteArrayContent(image.Bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(image.ContentType);
        multipart.Add(file, "file", "region." + image.Extension);
        multipart.Add(new StringContent("2"), "OCREngine");
        multipart.Add(new StringContent("auto"), "language");
        multipart.Add(new StringContent("false"), "isOverlayRequired");

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new CloudException("OCR.Space 达到免费请求上限。可稍后重试，或在设置中填写个人免费密钥。");
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new CloudException("OCR.Space 拒绝请求，请检查密钥或在设置中填写个人免费密钥。");
        if (!response.IsSuccessStatusCode)
            throw new CloudException($"OCR.Space 暂不可用（HTTP {(int)response.StatusCode}）。");

        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new CloudException("OCR.Space 返回异常，请稍后重试。");
        if (root.TryGetProperty("IsErroredOnProcessing", out var failed) && failed.ValueKind == JsonValueKind.True)
        {
            string description = root.TryGetProperty("ErrorMessage", out var message) ? message.GetRawText() : "";
            if (description.Contains("limit", StringComparison.OrdinalIgnoreCase) || description.Contains("quota", StringComparison.OrdinalIgnoreCase))
                throw new CloudException("OCR.Space 达到免费请求上限。可稍后重试，或在设置中填写个人免费密钥。");
            if (description.Contains("key", StringComparison.OrdinalIgnoreCase))
                throw new CloudException("OCR.Space 密钥不可用，请在设置中检查。");
            throw new CloudException("OCR.Space 未能识别这张截图，请重试。");
        }
        if (!root.TryGetProperty("ParsedResults", out var results) || results.ValueKind != JsonValueKind.Array)
            throw new CloudException("OCR.Space 未返回识别结果，请重试。");

        var recognized = new List<string>();
        foreach (var result in results.EnumerateArray())
        {
            if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("ParsedText", out var text) && text.ValueKind == JsonValueKind.String)
                recognized.Add(text.GetString() ?? "");
        }
        return string.Join("\n", recognized).Trim();
    }

    internal async Task<string> TranslateAsync(string text, string target, TranslationProvider provider, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_lastTranslation is { } cached && cached.Original == text && cached.Target == target && cached.Provider == provider)
            return cached.Translation;

        string serviceName = TranslationProviders.Names[provider];
        int limit = provider == TranslationProvider.Bing ? BingTranslator.ChunkLimit : 4500;
        Func<string, string, CancellationToken, Task<string>> request = provider == TranslationProvider.Bing
            ? _bing.TranslateAsync : RequestGoogleTranslationAsync;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(18));
        try
        {
            var result = new StringBuilder();
            foreach (var (chunk, separator) in SplitText(text, limit))
            {
                if (string.IsNullOrWhiteSpace(chunk))
                {
                    result.Append(chunk).Append(separator);
                    continue;
                }
                string translated;
                try
                {
                    translated = await request(chunk, target, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception error) when (!timeout.IsCancellationRequested && error is (HttpRequestException or IOException))
                {
                    await Task.Delay(180, timeout.Token).ConfigureAwait(false);
                    translated = await request(chunk, target, timeout.Token).ConfigureAwait(false);
                }
                result.Append(translated).Append(separator);
            }
            cancellationToken.ThrowIfCancellationRequested();
            string translation = result.ToString();
            _lastTranslation = new TextCache(text, target, provider, translation);
            return translation;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CloudException($"{serviceName}超时，请检查网络后重试。");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            throw new CloudException($"无法连接{serviceName}，请检查网络或系统代理。");
        }
        catch (JsonException)
        {
            throw new CloudException($"{serviceName}返回异常，请稍后重试。");
        }
    }

    private async Task<string> RequestGoogleTranslationAsync(string text, string target, CancellationToken token)
    {
        // Google Translate's web client sends a JSON argument inside the form's f.req batch.
        var arguments = new object?[][] { [text, "auto", target, true], [null] };
        var rpc = new object?[][][] { [[TranslateRpc, JsonSerializer.Serialize(arguments, RpcJson), null, "generic"]] };
        using var request = new HttpRequestMessage(HttpMethod.Post, TranslateEndpoint)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = new FormUrlEncodedContent([new("f.req", JsonSerializer.Serialize(rpc, RpcJson))])
        };
        request.Headers.Referrer = new Uri("https://translate.google.com/");

        using var response = await _system.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new CloudException("Google 翻译暂时限流，请稍后再按快捷键。");
        if (!response.IsSuccessStatusCode)
            throw new CloudException($"Google 翻译暂不可用（HTTP {(int)response.StatusCode}）。");

        string raw = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return ParseTranslation(raw, target);
    }

    private static string ParseTranslation(string response, string target)
    {
        using var reader = new StringReader(response);
        while (reader.ReadLine() is { } line)
        {
            // The response also contains an XSSI prefix and byte-count lines.
            if (!line.StartsWith('['))
                continue;
            using var frame = JsonDocument.Parse(line);
            if (frame.RootElement.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var entry in frame.RootElement.EnumerateArray())
            {
                if (StringAt(entry, 0) != "wrb.fr" || StringAt(entry, 1) != TranslateRpc || StringAt(entry, 2) is not { } payload)
                    continue;
                using var data = JsonDocument.Parse(payload);
                string translated = JoinSegments(At(At(data.RootElement, 1), 0), target);
                if (translated.Length > 0)
                    return translated;
            }
        }
        throw new CloudException("Google 翻译未返回译文，请稍后重试。");
    }

    private static string JoinSegments(JsonElement groups, string target)
    {
        if (groups.ValueKind != JsonValueKind.Array)
            return "";

        var output = new StringBuilder();
        bool useSpaces = target is not ("zh-CN" or "zh-TW" or "ja");
        foreach (var group in groups.EnumerateArray())
        {
            var segments = At(group, 5);
            if (segments.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var part in segments.EnumerateArray())
            {
                if (StringAt(part, 0) is not { Length: > 0 } value)
                    continue;
                if (useSpaces && output.Length > 0 && !char.IsWhiteSpace(output[^1]) && !char.IsWhiteSpace(value[0]))
                    output.Append(' ');
                output.Append(value);
            }
        }
        return output.ToString().Trim();
    }

    private static JsonElement At(JsonElement element, int index) =>
        element.ValueKind == JsonValueKind.Array && element.GetArrayLength() > index ? element[index] : default;

    private static string? StringAt(JsonElement element, int index)
    {
        var value = At(element, index);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static IEnumerable<(string Chunk, string Separator)> SplitText(string text, int limit)
    {
        int start = 0;
        while (text.Length - start > limit)
        {
            int end = start + limit;
            int space = text.LastIndexOfAny(['\n', ' '], end - 1, limit / 2);
            if (space >= 0)
            {
                yield return (text[start..space], text[space].ToString());
                start = space + 1;
            }
            else
            {
                if (char.IsHighSurrogate(text[end - 1])) end--;
                yield return (text[start..end], "");
                start = end;
            }
        }
        if (start < text.Length)
            yield return (text[start..], "");
    }

    public void Dispose()
    {
        _direct.Dispose();
        _system.Dispose();
    }
}
