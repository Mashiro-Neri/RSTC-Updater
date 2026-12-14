using System;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace RstcUpdater
{
    /// <summary>代理策略：跟随当前设置 / 强制直连 / 跟随系统代理（用于自动测速）。</summary>
    internal enum ProxyMode
    {
        Configured,
        Direct,
        SystemProxy
    }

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

        private static int _proxyChecked;

        /// <summary>
        /// 跟随系统代理时先探测一次：系统代理连不通而直连可用，就自动改为直连并提示。
        /// 只在未显式设置 RSTC_HTTP_PROXY / RSTC_NO_PROXY 时生效。
        /// </summary>
        public static void EnsureUsableProxy()
        {
            if (Interlocked.Exchange(ref _proxyChecked, 1) == 1 || ProxyUrl != null || !SystemProxyConfigured())
            {
                return;
            }

            // 两个探测并行，最坏等待从 10s 降到 ~5s。
            var viaProxyTask = Probe(true);
            var directTask = Probe(false);
            System.Threading.Tasks.Task.WaitAll(viaProxyTask, directTask);
            ProbeResult viaProxy = viaProxyTask.Result;
            if (viaProxy.Ok)
            {
                return;
            }

            ProbeResult direct = directTask.Result;
            // 直连也拿不到任何响应：大概率就是没网，别改设置、也别误导用户。
            if (!direct.Reachable)
            {
                return;
            }

            // 代理连不通，或代理能用但把这个域名拦成 4xx/5xx 而直连可用 → 改直连。
            if (!direct.Ok && viaProxy.Reachable)
            {
                return;
            }

            ProxyUrl = string.Empty;
            Ui.Note("系统代理不可用，已自动改为直连；需要代理时设 RSTC_HTTP_PROXY=http://127.0.0.1:端口。");
        }

        private static bool SystemProxyConfigured()
        {
            try
            {
                IWebProxy proxy = WebRequest.GetSystemWebProxy();
                var target = new Uri("https://api.github.com/");
                return !proxy.IsBypassed(target) && proxy.GetProxy(target) != target;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private struct ProbeResult
        {
            public bool Reachable;
            public int Status;

            public bool Ok
            {
                get { return Reachable && Status >= 200 && Status < 400; }
            }
        }

        private static async System.Threading.Tasks.Task<ProbeResult> Probe(bool useSystemProxy)
        {
            var result = new ProbeResult();
            try
            {
                using (HttpClient client = CreateHttpClient(TimeSpan.FromSeconds(5),
                           useSystemProxy ? ProxyMode.SystemProxy : ProxyMode.Direct))
                using (var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/"))
                {
                    request.Headers.UserAgent.ParseAdd("RSTC-Updater");
                    using (HttpResponseMessage response = await client.SendAsync(request).ConfigureAwait(false))
                    {
                        result.Reachable = true;
                        result.Status = (int)response.StatusCode;
                    }
                }
            }
            catch (Exception)
            {
            }

            return result;
        }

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
            return CreateHttpClient(timeout, ProxyMode.Configured);
        }

        /// <summary>按指定代理策略创建客户端；Configured 使用菜单/环境变量设置，Direct 强制直连，SystemProxy 跟随 Windows 系统代理。</summary>
        public static HttpClient CreateHttpClient(TimeSpan timeout, ProxyMode mode)
        {
            if (mode == ProxyMode.Configured)
            {
                // 懒探测：只有真的要用网络时才花时间判断系统代理是否可用（--help/--status 不再被拖慢）。
                EnsureUsableProxy();
            }

            HttpClientHandler handler = CreateHandler(mode);
            HttpMessageHandler top = handler;
            if (UseMirror)
            {
                top = new MirrorHttpHandler(handler);
            }

            return new HttpClient(top) { Timeout = timeout };
        }

        internal static HttpClientHandler CreateHandler(ProxyMode mode)
        {
            var handler = new HttpClientHandler();
            if (mode == ProxyMode.Direct)
            {
                handler.UseProxy = false;
                return handler;
            }

            if (mode == ProxyMode.SystemProxy)
            {
                handler.UseProxy = true;
                handler.Proxy = WebRequest.GetSystemWebProxy();
                return handler;
            }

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

            return handler;
        }
    }
}
