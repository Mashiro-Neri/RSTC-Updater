using System;
using System.Net;
using System.Net.Http;

namespace RstcUpdater
{
    /// <summary>统一网络设置：可选 HTTP 代理 + HttpClient 工厂（代理只影响下载，不影响本地逻辑）。</summary>
    internal static class NetworkConfig
    {
        /// <summary>
        /// 形如 http://127.0.0.1:7890。
        /// null = 跟随系统代理（默认）；空字符串 = 强制直连（不使用系统代理）；其它值 = 指定代理。
        /// 可用 RSTC_HTTP_PROXY 指定代理、RSTC_NO_PROXY=1 强制直连（环境变量优先于默认值，菜单设置可再覆盖）。
        /// </summary>
        public static string ProxyUrl = ResolveProxyFromEnvironment();

        /// <summary>MC 原版是否优先走 BMCLAPI 镜像（失败自动回退官方）；RSTC_NO_MIRROR=1 可关闭。</summary>
        public static bool UseMirror = Environment.GetEnvironmentVariable("RSTC_NO_MIRROR") != "1" &&
                                        Environment.GetEnvironmentVariable("RSTC_NO_MIRROR") != "true";

        private static string ResolveProxyFromEnvironment()
        {
            string proxy = Environment.GetEnvironmentVariable("RSTC_HTTP_PROXY");
            if (!string.IsNullOrWhiteSpace(proxy))
            {
                return proxy.Trim();
            }

            string noProxy = Environment.GetEnvironmentVariable("RSTC_NO_PROXY");
            if (string.Equals(noProxy, "1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(noProxy, "true", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            return null;
        }

        public static HttpClient CreateHttpClient(TimeSpan timeout)
        {
            var handler = new HttpClientHandler();
            if (ProxyUrl != null)
            {
                if (ProxyUrl.Length == 0)
                {
                    handler.UseProxy = false;
                }
                else
                {
                    try
                    {
                        handler.Proxy = new WebProxy(ProxyUrl.Trim());
                        handler.UseProxy = true;
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            HttpMessageHandler top = handler;
            if (UseMirror)
            {
                top = new MirrorHttpHandler(handler);
            }

            return new HttpClient(top) { Timeout = timeout };
        }
    }
}
