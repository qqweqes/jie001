using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;

namespace CadPlugins.Services
{
    public interface IMaterialApiService
    {
        IReadOnlyList<MaterialListItemDto> SearchMaterials(string keyword, int page = 1, int pageSize = 30);
    }

    public sealed class MaterialListItemDto
    {
        public long Id { get; set; }
        public string MaterialCode { get; set; }
        public string MaterialName { get; set; }
        public string Specification { get; set; }
        public string DrawingNumber { get; set; }
        public string Brand { get; set; }
        public string Unit { get; set; }

        public string DisplayText
        {
            get
            {
                var spec = string.IsNullOrWhiteSpace(Specification) ? "" : " | " + Specification.Trim();
                return (MaterialCode ?? "") + " | " + (MaterialName ?? "") + spec;
            }
        }
    }

    public sealed class MaterialApiService : IMaterialApiService
    {
        public IReadOnlyList<MaterialListItemDto> SearchMaterials(string keyword, int page = 1, int pageSize = 30)
        {
            if (!AuthService.IsLoggedIn || string.IsNullOrWhiteSpace(AuthService.Token))
                throw new InvalidOperationException("请先登录物料系统。");

            if (page < 1) page = 1;
            if (pageSize < 1) pageSize = 1;
            if (pageSize > 100) pageSize = 100;

            var baseUrl = LoginState.GetConfiguredMaterialApiBaseUrl(appendApiSuffix: true);
            var url = string.Format(
                CultureInfo.InvariantCulture,
                "{0}/v1/materials?page={1}&pageSize={2}&filter={3}",
                baseUrl,
                page,
                pageSize,
                Uri.EscapeDataString(keyword ?? ""));

            using (var client = CreateClient())
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AuthService.Token);
                var response = client.SendAsync(request).GetAwaiter().GetResult();
                var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

                if (!response.IsSuccessStatusCode)
                {
                    var msg = TryParseMessage(body);
                    if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                        throw new InvalidOperationException("物料系统登录已失效，请重新登录。");
                    throw new InvalidOperationException(string.IsNullOrEmpty(msg)
                        ? "查询物料失败：" + response.StatusCode
                        : "查询物料失败：" + msg);
                }

                var jo = JObject.Parse(body);
                var items = jo["items"] as JArray;
                var result = new List<MaterialListItemDto>();
                if (items == null) return result;

                foreach (var item in items)
                {
                    if (!(item is JObject obj)) continue;
                    result.Add(new MaterialListItemDto
                    {
                        Id = obj["id"]?.Value<long>() ?? 0,
                        MaterialCode = obj["materialCode"]?.ToString() ?? "",
                        MaterialName = obj["materialName"]?.ToString() ?? "",
                        Specification = obj["specification"]?.ToString() ?? "",
                        DrawingNumber = obj["drawingNumber"]?.ToString() ?? "",
                        Brand = obj["brand"]?.ToString() ?? "",
                        Unit = obj["unit"]?.ToString() ?? ""
                    });
                }

                return result;
            }
        }

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler
            {
                UseProxy = false,
                Proxy = null,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler);
            var timeoutSec = 10;
            if (!int.TryParse(ConfigurationManager.AppSettings["MaterialApiTimeoutSeconds"], out timeoutSec))
                timeoutSec = 20;
            if (timeoutSec < 1) timeoutSec = 1;
            if (timeoutSec > 300) timeoutSec = 300;
            client.Timeout = TimeSpan.FromSeconds(timeoutSec);
            return client;
        }

        private static string TryParseMessage(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return "";
            try
            {
                var jo = JObject.Parse(body);
                return jo["message"]?.ToString() ?? "";
            }
            catch
            {
                return "";
            }
        }
    }
}
