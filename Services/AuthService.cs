using System;
using System.Configuration;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CadPlugins.Services
{
    /// <summary>
    /// 登录状态管理与 MaterialPro 登录 API（POST /api/v1/auth/login）；支持管理员 Nkadmin/NK123456 作为本地调试后门。
    /// </summary>
    public static class AuthService
    {
        private const string AdminUserID = "Nkadmin";
        private const string AdminPassword = "NK123456";

        private static string _currentUserID;
        private static string _currentUserName;
        private static bool _isLoggedIn;
        private static string _token;
        private static string _refreshToken;

        public static bool IsLoggedIn => _isLoggedIn;
        public static string CurrentUserID => _currentUserID;
        public static string CurrentUserName => _currentUserName ?? _currentUserID ?? "";
        public static string Token => _token;
        public static string RefreshToken => _refreshToken;

        /// <summary>
        /// 登录：先校验管理员账号（Nkadmin/NK123456）绕过 API，否则调用 MaterialPro 登录接口。
        /// 请求体：{ "userName", "password" }；响应含 accessToken, refreshToken, expiresAt, user。
        /// </summary>
        public static (bool success, string message, bool requiresPasswordInit) Login(string userID, string password)
        {
            _token = null;
            _refreshToken = null;

            if (string.Equals(userID?.Trim(), AdminUserID, StringComparison.OrdinalIgnoreCase)
                && password == AdminPassword)
            {
                _currentUserID = AdminUserID;
                _currentUserName = "管理员";
                _isLoggedIn = true;
                return (true, "管理员登录", false);
            }

            var baseUrl = LoginState.GetConfiguredMaterialApiBaseUrl(appendApiSuffix: true);
            var apiUrl = baseUrl + "/v1/auth/login";
            var body = new { userName = userID ?? "", password = password ?? "" };
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(body);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            try
            {
                using (var client = CreateClient())
                {
                    var response = client.PostAsync(apiUrl, content).GetAwaiter().GetResult();
                    var responseText = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

                    JObject jo = null;
                    try
                    {
                        jo = JObject.Parse(responseText);
                    }
                    catch
                    {
                        if (!response.IsSuccessStatusCode)
                            return (false, "请求失败: " + response.StatusCode, false);
                        return (false, "响应格式错误", false);
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        var errMsg = jo?["message"]?.ToString();
                        return (false, string.IsNullOrEmpty(errMsg) ? "请求失败: " + response.StatusCode : errMsg, false);
                    }

                    _token = jo["accessToken"]?.ToString() ?? "";
                    _refreshToken = jo["refreshToken"]?.ToString() ?? "";
                    var userNode = jo["user"] as JObject;
                    var uid = userNode?["userName"]?.ToString() ?? userID ?? "";
                    var displayName = userNode?["displayName"]?.ToString();
                    var requiresPasswordInit = userNode?["mustChangePassword"]?.Value<bool>() ?? false;

                    if (string.IsNullOrWhiteSpace(_token))
                        return (false, "登录失败：接口未返回访问令牌。", false);

                    _currentUserID = uid;
                    _currentUserName = !string.IsNullOrWhiteSpace(displayName) ? displayName : uid;
                    _isLoggedIn = true;
                    return (true, "登录成功", requiresPasswordInit);
                }
            }
            catch (HttpRequestException ex)
            {
                return (false, "网络错误: " + ex.Message + "\r\n当前请求地址：" + apiUrl, false);
            }
            catch (TaskCanceledException)
            {
                return (false, "请求超时：请确认该电脑能直接访问物料系统 API。\r\n当前请求地址：" + apiUrl + "\r\n建议在本机浏览器测试：" + baseUrl + "/v1/auth/login", false);
            }
            catch (Exception ex)
            {
                return (false, "请求异常: " + ex.Message + "\r\n当前请求地址：" + apiUrl, false);
            }
        }

        public static (bool success, string message) TestMaterialApiConnection(string rawBaseUrl)
        {
            var apiBaseUrl = LoginState.NormalizeMaterialApiBaseUrl(rawBaseUrl, appendApiSuffix: true);
            var url = apiBaseUrl + "/v1/materials?page=1&pageSize=1";
            try
            {
                using (var client = CreateClient())
                {
                    var response = client.GetAsync(url).GetAwaiter().GetResult();
                    if (response.StatusCode == HttpStatusCode.Unauthorized)
                        return (true, "API 可访问，返回 401 未授权属于正常现象，请继续登录。\r\n测试地址：" + url);
                    if ((int)response.StatusCode >= 200 && (int)response.StatusCode < 500)
                        return (true, "API 可访问，状态码：" + (int)response.StatusCode + " " + response.StatusCode + "\r\n测试地址：" + url);
                    return (false, "API 返回异常状态码：" + (int)response.StatusCode + " " + response.StatusCode + "\r\n测试地址：" + url);
                }
            }
            catch (TaskCanceledException)
            {
                return (false, "请求超时，插件无法访问 API。\r\n测试地址：" + url + "\r\n请检查后端是否监听 0.0.0.0、Windows 防火墙是否放行端口、客户端是否能访问该 API 路径。");
            }
            catch (Exception ex)
            {
                return (false, "测试失败：" + ex.Message + "\r\n测试地址：" + url);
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
            client.Timeout = TimeSpan.FromSeconds(GetTimeoutSeconds());
            return client;
        }

        private static int GetTimeoutSeconds()
        {
            var timeoutSec = 20;
            if (!int.TryParse(ConfigurationManager.AppSettings["MaterialApiTimeoutSeconds"], out timeoutSec))
                timeoutSec = 20;
            if (timeoutSec < 1) timeoutSec = 1;
            if (timeoutSec > 300) timeoutSec = 300;
            return timeoutSec;
        }

        public static void SetLoggedIn(string userID)
        {
            _currentUserID = userID ?? "";
            _currentUserName = _currentUserID;
            _isLoggedIn = true;
        }

        public static void Logout()
        {
            _currentUserID = null;
            _currentUserName = null;
            _token = null;
            _refreshToken = null;
            _isLoggedIn = false;
        }
    }
}
