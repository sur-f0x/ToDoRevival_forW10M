using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage;

namespace todoRevival
{
    internal sealed class ServiceException : Exception
    {
        public int Status { get; private set; }
        public bool DefinitelyRejected { get { return Status >= 400 && Status < 500 && Status != 408; } }
        public ServiceException(int status, string message) : base(message) { Status = status; }
    }

    internal sealed class TickTickClient
    {
        private const string VaultResource = "TodoRevival.TickTick";
        private readonly HttpClient http;
        private readonly ApplicationDataContainer settings = ApplicationData.Current.LocalSettings;
        public string AccountId { get { return settings.Values["TickTickConnectionKey"] as string; } }
        public string AccountName { get { return "TickTick"; } }
        public bool IsConnected { get { return !string.IsNullOrEmpty(AccountId); } }
        public string CacheFile { get { return IsConnected ? "ticktick-" + AccountId + ".json" : "tasks.json"; } }

        public TickTickClient(HttpMessageHandler handler = null)
        {
            http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false });
            http.Timeout = TimeSpan.FromSeconds(45);
        }

        public async Task ConnectAsync(string token, CancellationToken cancellation)
        {
            token = (token ?? "").Trim();
            if (token.Length == 0 || token.Length > 4096 || token.Any(char.IsControl))
                throw new InvalidOperationException(L.Get("TickTickTokenRequired"));
            if (IsConnected) throw new InvalidOperationException(L.Get("SignOutFirst"));
            var response = await RequestAsync("GET", "project", null, token, cancellation);
            if (response.ValueType != JsonValueType.Array) throw new InvalidOperationException(L.Get("TickTickInvalidResponse"));
            var bytes = CryptographicBuffer.ConvertStringToBinary(token, BinaryStringEncoding.Utf8);
            var key = CryptographicBuffer.EncodeToHexString(HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha256).HashData(bytes));
            new PasswordVault().Add(new PasswordCredential(VaultResource, key, token));
            settings.Values["TickTickConnectionKey"] = key;
        }

        public async Task<IJsonValue> SendAsync(string method, string path, IJsonValue body, CancellationToken cancellation)
        {
            if (!IsConnected) throw new InvalidOperationException(L.Get("TickTickSignInRequired"));
            PasswordCredential credential;
            try { credential = new PasswordVault().Retrieve(VaultResource, AccountId); credential.RetrievePassword(); }
            catch { throw new InvalidOperationException(L.Get("CredentialsUnavailable")); }
            return await RequestAsync(method, path, body, credential.Password, cancellation);
        }

        public async Task<JsonObject> ObjectAsync(string method, string path, IJsonValue body, CancellationToken cancellation)
        {
            var value = await SendAsync(method, path, body, cancellation);
            if (value.ValueType != JsonValueType.Object) throw new InvalidOperationException(L.Get("TickTickInvalidResponse"));
            return value.GetObject();
        }

        public async Task<JsonArray> ArrayAsync(string method, string path, IJsonValue body, CancellationToken cancellation)
        {
            var value = await SendAsync(method, path, body, cancellation);
            if (value.ValueType != JsonValueType.Array) throw new InvalidOperationException(L.Get("TickTickInvalidResponse"));
            return value.GetArray();
        }

        private async Task<IJsonValue> RequestAsync(string method, string path, IJsonValue body, string token, CancellationToken cancellation)
        {
            var uri = new Uri(path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? path : "https://api.ticktick.com/open/v1/" + path);
            if (uri.Scheme != "https" || uri.Host != "api.ticktick.com" || uri.Port != 443 || !string.IsNullOrEmpty(uri.UserInfo) ||
                !uri.AbsolutePath.StartsWith("/open/v1/", StringComparison.Ordinal) || !string.IsNullOrEmpty(uri.Fragment))
                throw new InvalidOperationException(L.Get("TickTickInvalidUrl"));
            for (var attempt = 0; ; attempt++)
            {
                using (var request = new HttpRequestMessage(new HttpMethod(method), uri))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    if (body != null) request.Content = new StringContent(body.Stringify(), System.Text.Encoding.UTF8, "application/json");
                    using (var response = await http.SendAsync(request, cancellation))
                    {
                        if (method == "GET" && (response.StatusCode == (HttpStatusCode)429 || response.StatusCode == HttpStatusCode.ServiceUnavailable) && attempt < 2)
                        {
                            var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2);
                            await Task.Delay(delay > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : delay, cancellation);
                            continue;
                        }
                        if (method == "DELETE" && response.StatusCode == HttpStatusCode.NotFound) return new JsonObject();
                        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new ServiceException(401, L.Get("TickTickTokenExpired"));
                        var text = response.Content == null ? "" : await response.Content.ReadAsStringAsync();
                        if (!response.IsSuccessStatusCode)
                        {
                            JsonObject error;
                            var detail = JsonObject.TryParse(text, out error) ? TaskData.Text(error, "errorMessage", TaskData.Text(error, "message", "")) : "";
                            throw new ServiceException((int)response.StatusCode, "TickTick HTTP " + (int)response.StatusCode + " " + detail);
                        }
                        return string.IsNullOrWhiteSpace(text) ? (IJsonValue)new JsonObject() : JsonValue.Parse(text);
                    }
                }
            }
        }

        public void SignOut()
        {
            if (IsConnected)
            {
                try { var vault = new PasswordVault(); vault.Remove(vault.Retrieve(VaultResource, AccountId)); }
                catch (Exception error) when (error.HResult == unchecked((int)0x80070490)) { }
            }
            settings.Values.Remove("TickTickConnectionKey");
        }
    }
}
