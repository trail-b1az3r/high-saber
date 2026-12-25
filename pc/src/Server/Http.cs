using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;

namespace HighSaber.PC.Server {
    /// An answer of the server: its status (0 when it didn't answer) and its body
    public readonly struct Response {
        public readonly int Status;
        public readonly byte[] Body;
        public Response(int status, byte[] body) { Status = status; Body = body ?? Array.Empty<byte>(); }
        public bool Ok => Status >= 200 && Status < 300;
        public string Text => System.Text.Encoding.UTF8.GetString(Body);
    }

    /// Requests to the HighSaber server, as the Quest mod makes them with curl
    internal static class Http {
        private const long MaxAnswer = 128L * 1024 * 1024;
        private static readonly HttpClient client = Make();

        private static HttpClient Make() {
            // Unity's Mono starts with old protocols
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            var made = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = MaxAnswer };
            made.DefaultRequestHeaders.UserAgent.ParseAdd("HighSaber-PC/" + typeof(Http).Assembly.GetName().Version);
            return made;
        }

        public static Task<Response> Get(string url, string token, int timeoutSeconds = 20) => Send(HttpMethod.Get, url, token, null, null, timeoutSeconds);

        public static Task<Response> Post(string url, string token, byte[] body, int timeoutSeconds = 20, string type = "application/octet-stream") =>
            Send(HttpMethod.Post, url, token, body ?? Array.Empty<byte>(), type, timeoutSeconds);

        public static Task<Response> Do(string method, string url, string token, int timeoutSeconds = 20) =>
            Send(new HttpMethod(method), url, token, Array.Empty<byte>(), "application/octet-stream", timeoutSeconds);

        private static async Task<Response> Send(HttpMethod method, string url, string token, byte[] body, string type, int timeoutSeconds) {
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return new Response(0, null);
            try {
                using var request = new HttpRequestMessage(method, url);
                if (!string.IsNullOrEmpty(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (body != null) {
                    request.Content = new ByteArrayContent(body);
                    request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
                }
                using var cancel = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                using var answer = await client.SendAsync(request, cancel.Token).ConfigureAwait(false);
                var bytes = await answer.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                return new Response((int)answer.StatusCode, bytes);
            } catch (Exception e) {
                Plugin.Log?.Debug($"{method} {url} failed: {e.Message}");
                return new Response(0, null);
            }
        }
    }
}
