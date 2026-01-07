using System.Net;
using System.Text;
using System.Web;

namespace AvisSpeechRouter;

/// <summary>
/// AVIS Speech形式のリクエストを受け付けてルーティングするサービス
/// </summary>
public class RouterService : IDisposable
{
    private readonly Settings _settings;
    private readonly DictionaryManager _dictionary;
    private readonly HttpListener _listener;
    private readonly HttpClient _httpClient;
    private CancellationTokenSource? _cts;

    public RouterService(Settings settings, DictionaryManager dictionary)
    {
        _settings = settings;
        _dictionary = dictionary;
        _listener = new HttpListener();
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    /// <summary>
    /// サーバーを起動して待機を開始
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var prefix = $"http://localhost:{_settings.ListenPort}/";
        _listener.Prefixes.Add(prefix);

        try
        {
            _listener.Start();
            Console.WriteLine($"[INFO] サーバー起動: {prefix}");
            Console.WriteLine($"[INFO] 棒読みちゃん転送先: http://localhost:{_settings.BouyomiPort}/");
            Console.WriteLine($"[INFO] AVIS Speech転送先: http://localhost:{_settings.AvisSpeechPort}/");
            Console.WriteLine("[INFO] Ctrl+C で終了します...");
            Console.WriteLine();

            while (!_cts.Token.IsCancellationRequested)
            {
                try
                {
                    var context = await _listener.GetContextAsync().WaitAsync(_cts.Token);
                    // リクエストを非同期で処理（待機しない）
                    _ = ProcessRequestAsync(context);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (HttpListenerException ex) when (ex.ErrorCode == 995) // 操作中止
                {
                    break;
                }
            }
        }
        finally
        {
            _listener.Stop();
            Console.WriteLine("[INFO] サーバー停止");
        }
    }

    /// <summary>
    /// リクエストを処理する
    /// </summary>
    private async Task ProcessRequestAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;

        try
        {
            // POSTリクエスト以外はAVIS Speechにそのまま転送（透過プロキシ）
            if (request.HttpMethod != "POST")
            {
                Console.WriteLine($"[PROXY] {request.HttpMethod} {request.Url?.PathAndQuery} -> AVIS Speechへ転送");
                var (statusCode, contentType, body) = await ProxyToAvisSpeechAsync(request);
                await SendResponseAsync(response, statusCode, contentType, body);
                return;
            }

            // URLからテキストを抽出
            var queryString = request.Url?.Query ?? "";
            var queryParams = HttpUtility.ParseQueryString(queryString);
            var text = queryParams["text"];

            // textパラメータがない場合はそのままAVIS Speechに転送（透過プロキシ）
            if (string.IsNullOrEmpty(text))
            {
                Console.WriteLine($"[PROXY] POST {request.Url?.PathAndQuery} -> AVIS Speechへ転送（textパラメータなし）");
                var (statusCode, contentType, body) = await ProxyToAvisSpeechAsync(request);
                await SendResponseAsync(response, statusCode, contentType, body);
                return;
            }

            // URLデコード
            text = HttpUtility.UrlDecode(text);
            Console.WriteLine($"[RECV] 受信テキスト: {text}");

            // 1. ReplaceTag.dic でチェック（部分一致）
            if (_dictionary.MatchesTag(text))
            {
                Console.WriteLine($"[INFO] TagPattern一致 -> 棒読みちゃんへ転送");
                var (statusCode, contentType, body) = await SendToBouyomiAsync(text);
                await SendResponseAsync(response, statusCode, contentType, body);
                return;
            }

            // 2. ReplaceTagRegex.dic でチェック（正規表現）
            if (_dictionary.MatchesTagRegex(text))
            {
                Console.WriteLine($"[INFO] TagRegexPattern一致 -> 棒読みちゃんへ転送");
                var (statusCode, contentType, body) = await SendToBouyomiAsync(text);
                await SendResponseAsync(response, statusCode, contentType, body);
                return;
            }

            // 3. 置換ルールを適用してAVIS Speechへ再スロー
            var convertedText = _dictionary.ApplyReplaceRules(text);
            Console.WriteLine($"[INFO] 置換後テキスト: {convertedText}");
            Console.WriteLine($"[INFO] AVIS Speechへ再スロー");

            var (avisStatusCode, avisContentType, avisBody) = await SendToAvisSpeechAsync(request, convertedText);
            await SendResponseAsync(response, avisStatusCode, avisContentType, avisBody);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ERROR] リクエスト処理エラー: {ex.Message}");
            await SendResponseAsync(response, HttpStatusCode.InternalServerError, "text/plain", Encoding.UTF8.GetBytes(ex.Message));
        }
    }

    /// <summary>
    /// 棒読みちゃんにGETリクエストを送信し、レスポンスを返す
    /// </summary>
    private async Task<(HttpStatusCode statusCode, string contentType, byte[] body)> SendToBouyomiAsync(string text)
    {
        var encodedText = HttpUtility.UrlEncode(text);
        var url = $"http://localhost:{_settings.BouyomiPort}/talk?text={encodedText}";

        try
        {
            var result = await _httpClient.GetAsync(url);
            Console.WriteLine($"[INFO] 棒読みちゃん応答: {result.StatusCode}");

            var contentType = result.Content.Headers.ContentType?.ToString() ?? "text/plain";
            var body = await result.Content.ReadAsByteArrayAsync();

            return (result.StatusCode, contentType, body);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ERROR] 棒読みちゃんへの送信エラー: {ex.Message}");
            return (HttpStatusCode.BadGateway, "text/plain", Encoding.UTF8.GetBytes($"Bouyomi error: {ex.Message}"));
        }
    }

    /// <summary>
    /// AVIS Speechにリクエストをそのまま転送（透過プロキシ）
    /// </summary>
    private async Task<(HttpStatusCode statusCode, string contentType, byte[] body)> ProxyToAvisSpeechAsync(HttpListenerRequest originalRequest)
    {
        var path = originalRequest.Url?.PathAndQuery ?? "/";
        var url = $"http://localhost:{_settings.AvisSpeechPort}{path}";

        try
        {
            using var requestMessage = new HttpRequestMessage(new HttpMethod(originalRequest.HttpMethod), url);

            // ヘッダーをコピー（hostは除外）
            foreach (string? headerName in originalRequest.Headers.AllKeys)
            {
                if (headerName == null) continue;
                if (headerName.Equals("Host", StringComparison.OrdinalIgnoreCase)) continue;
                if (headerName.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                if (headerName.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) continue;

                var value = originalRequest.Headers[headerName];
                if (value != null)
                {
                    try
                    {
                        requestMessage.Headers.TryAddWithoutValidation(headerName, value);
                    }
                    catch
                    {
                        // 無効なヘッダーはスキップ
                    }
                }
            }

            // ボディがある場合はコピー
            if (originalRequest.HasEntityBody)
            {
                using var ms = new MemoryStream();
                await originalRequest.InputStream.CopyToAsync(ms);
                var bodyBytes = ms.ToArray();

                requestMessage.Content = new ByteArrayContent(bodyBytes);
                if (originalRequest.ContentType != null)
                {
                    requestMessage.Content.Headers.TryAddWithoutValidation("Content-Type", originalRequest.ContentType);
                }
            }

            var result = await _httpClient.SendAsync(requestMessage);
            Console.WriteLine($"[PROXY] AVIS Speech応答: {result.StatusCode}");

            var contentType = result.Content.Headers.ContentType?.ToString() ?? "application/json";
            var body = await result.Content.ReadAsByteArrayAsync();

            return (result.StatusCode, contentType, body);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ERROR] AVIS Speechへのプロキシエラー: {ex.Message}");
            return (HttpStatusCode.BadGateway, "text/plain", Encoding.UTF8.GetBytes($"AVIS Speech proxy error: {ex.Message}"));
        }
    }

    /// <summary>
    /// AVIS SpeechにPOSTリクエストを再スローし、レスポンスを返す
    /// </summary>
    private async Task<(HttpStatusCode statusCode, string contentType, byte[] body)> SendToAvisSpeechAsync(HttpListenerRequest originalRequest, string convertedText)
    {
        // 元のURLからクエリパラメータを再構築（textだけ置換）
        var queryParams = HttpUtility.ParseQueryString(originalRequest.Url?.Query ?? "");
        queryParams["text"] = convertedText;

        var path = originalRequest.Url?.AbsolutePath ?? "/audio_query";
        var url = $"http://localhost:{_settings.AvisSpeechPort}{path}?{queryParams}";

        try
        {
            using var requestMessage = new HttpRequestMessage(HttpMethod.Post, url);

            // ヘッダーをコピー（hostは除外して新しいものに設定）
            foreach (string? headerName in originalRequest.Headers.AllKeys)
            {
                if (headerName == null) continue;
                if (headerName.Equals("Host", StringComparison.OrdinalIgnoreCase)) continue;
                if (headerName.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                if (headerName.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) continue;

                var value = originalRequest.Headers[headerName];
                if (value != null)
                {
                    try
                    {
                        requestMessage.Headers.TryAddWithoutValidation(headerName, value);
                    }
                    catch
                    {
                        // 無効なヘッダーはスキップ
                    }
                }
            }

            // Content-Type設定（空のボディでもPOSTには必要）
            requestMessage.Content = new StringContent("", Encoding.UTF8, "application/json");

            var result = await _httpClient.SendAsync(requestMessage);
            Console.WriteLine($"[INFO] AVIS Speech応答: {result.StatusCode}");

            var contentType = result.Content.Headers.ContentType?.ToString() ?? "application/json";
            var body = await result.Content.ReadAsByteArrayAsync();

            return (result.StatusCode, contentType, body);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ERROR] AVIS Speechへの送信エラー: {ex.Message}");
            return (HttpStatusCode.BadGateway, "text/plain", Encoding.UTF8.GetBytes($"AVIS Speech error: {ex.Message}"));
        }
    }

    /// <summary>
    /// HTTPレスポンスを送信
    /// </summary>
    private static async Task SendResponseAsync(HttpListenerResponse response, HttpStatusCode statusCode, string contentType, byte[] body)
    {
        response.StatusCode = (int)statusCode;
        response.ContentType = contentType;
        response.ContentLength64 = body.Length;

        await response.OutputStream.WriteAsync(body);
        response.Close();
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _httpClient.Dispose();
        _listener.Close();
    }
}
