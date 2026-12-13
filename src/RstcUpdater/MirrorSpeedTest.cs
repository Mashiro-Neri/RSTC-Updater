using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Spectre.Console;

namespace RstcUpdater
{
    /// <summary>
    /// 原版下载源自动测速：BMCLAPI2 / BMCLAPI / Mojang 官方 × 直连 / 代理，取最快。
    /// 只影响原版下载（镜像根地址 + 代理策略），不影响整合包/GitHub。
    /// </summary>
    internal static class MirrorSpeedTest
    {
        internal enum Source
        {
            BmclApi2,
            BmclApi,
            Official
        }

        internal sealed class Pick
        {
            public Source Source;
            public string BaseUrl;
            public ProxyMode Proxy = ProxyMode.Configured;
            public string Label = "默认";
            public double MibPerSecond;
            public bool Tested;
        }

        /// <summary>1 MB 的 26.3 资源文件（assets 对象按内容寻址，各版本通用）。</summary>
        private const string ProbeObject = "85/853da2928e9ca37e6d7c9aeaad58d4cbfeca77d4";
        /// <summary>26.3 必带的库文件；同时验证镜像的 /maven 路径可用（BMCLAPI 常在这里 403）。</summary>
        private const string ProbeLibrary = "com/mojang/authlib/10.0.77/authlib-10.0.77.jar";
        private static readonly TimeSpan ProbeCap = TimeSpan.FromSeconds(2);

        private static readonly object Gate = new object();
        private static Pick _prepared;

        internal static Pick PrepareIfNeeded(string gameDir)
        {
            lock (Gate)
            {
                if (_prepared == null)
                {
                    _prepared = Test(gameDir);
                }

                return _prepared;
            }
        }

        private static Pick Test(string gameDir)
        {
            Pick forced = Forced();
            if (forced != null)
            {
                Apply(forced);
                Ui.Phase("下载源");
                AnsiConsole.MarkupLine("[grey]  已由 RSTC_VANILLA_SOURCE 指定：[/]" + Markup.Escape(forced.Label));
                return forced;
            }

            if (VanillaReady(gameDir))
            {
                return Apply(new Pick
                {
                    Source = Source.BmclApi2,
                    BaseUrl = MirrorHttpHandler.BaseUrl,
                    Proxy = ProxyMode.Configured,
                    Label = "默认"
                });
            }

            var sources = new List<Source>();
            if (NetworkConfig.UseMirror)
            {
                sources.Add(Source.BmclApi2);
                sources.Add(Source.BmclApi);
            }

            sources.Add(Source.Official);

            var proxies = new List<ProxyMode> { ProxyMode.Direct };
            if (NetworkConfig.ProxyUrl == null)
            {
                if (SystemProxyAvailable())
                {
                    proxies.Add(ProxyMode.SystemProxy);
                }
            }
            else if (NetworkConfig.ProxyUrl.Length > 0)
            {
                proxies.Add(ProxyMode.Configured);
            }

            Ui.Phase("下载源测速");
            AnsiConsole.MarkupLine("[grey]  每个源各试 2 MB 资源 + 库文件，选最快（约 3–5 秒）…[/]");

            var candidates = new List<Pick>();
            foreach (ProxyMode proxy in proxies)
            {
                foreach (Source source in sources)
                {
                    // 代理通道只测两个主源，避免测速本身耗时过长。
                    if (proxy != ProxyMode.Direct && source == Source.BmclApi)
                    {
                        continue;
                    }

                    candidates.Add(new Pick
                    {
                        Source = source,
                        BaseUrl = BaseOf(source),
                        Proxy = proxy,
                        Label = LabelOf(source, proxy),
                        Tested = true
                    });
                }
            }

            // 所有候选并行测，整体耗时≈单个候选；绝对速度会被分摊，但排序仍有意义。
            Task<Pick>[] probes = candidates.Select(async candidate =>
            {
                double assets = await ProbeAssetsAsync(ProbeUrl(candidate.Source, ProbeObject), candidate.Proxy)
                    .ConfigureAwait(false);
                bool libraryOk = await ProbeLibraryOkAsync(ProbeUrl(candidate.Source, ProbeLibrary), candidate.Proxy)
                    .ConfigureAwait(false);
                // 库文件必须可用，避免“资源快、/maven 403”的镜像被选中。
                candidate.MibPerSecond = libraryOk ? assets : -1;
                return candidate;
            }).ToArray();
            Pick[] measured = Task.WhenAll(probes).GetAwaiter().GetResult();

            var results = new List<KeyValuePair<Pick, double>>();
            foreach (Pick candidate in measured)
            {
                results.Add(new KeyValuePair<Pick, double>(candidate, candidate.MibPerSecond));
                AnsiConsole.MarkupLine("  [grey]· " +
                                       Markup.Escape(Ui.PadDisplay(candidate.Label, 18)) +
                                       (candidate.MibPerSecond > 0
                                           ? candidate.MibPerSecond.ToString("F1") + " MiB/s"
                                           : "不可用") + "[/]");
            }

            Pick best = results
                .Where(r => r.Value > 0)
                .OrderByDescending(r => r.Value)
                .Select(r => r.Key)
                .FirstOrDefault();

            if (best == null)
            {
                best = new Pick
                {
                    Source = Source.BmclApi2,
                    BaseUrl = NetworkConfig.UseMirror ? MirrorHttpHandler.BmclApi2 : null,
                    Proxy = ProxyMode.Configured,
                    Label = "默认（测速失败）"
                };
                Ui.Note("测速均失败，使用默认源；可用 RSTC_VANILLA_SOURCE 手动指定。");
            }
            else
            {
                string bestSpeed = results.Where(r => r.Key == best).Select(r => r.Value).First().ToString("F1") + " MiB/s";
                AnsiConsole.MarkupLine("[red]  选择 [/][white]" + Markup.Escape(best.Label) + "（" + bestSpeed + "）[/]");
            }

            return Apply(best);
        }

        private static Pick Apply(Pick pick)
        {
            MirrorHttpHandler.BaseUrl = pick.BaseUrl;
            return pick;
        }

        private static Pick Forced()
        {
            string value = (Environment.GetEnvironmentVariable("RSTC_VANILLA_SOURCE") ?? "").Trim().ToLowerInvariant();
            if (value.Length == 0 || value == "auto")
            {
                return null;
            }

            Source source;
            if (value == "official" || value == "mojang")
            {
                source = Source.Official;
            }
            else if (value == "bmclapi")
            {
                source = Source.BmclApi;
            }
            else if (value == "bmclapi2")
            {
                source = Source.BmclApi2;
            }
            else
            {
                Ui.Note("RSTC_VANILLA_SOURCE=" + value + " 无效（auto/bmclapi2/bmclapi/official），改为自动测速。");
                return null;
            }

            return new Pick
            {
                Source = source,
                BaseUrl = BaseOf(source),
                Proxy = ProxyMode.Configured,
                Label = LabelOf(source, ProxyMode.Configured)
            };
        }

        private static bool VanillaReady(string gameDir)
        {
            try
            {
                return File.Exists(Path.Combine(gameDir, "versions", Provisioner.TargetVersion,
                    Provisioner.TargetVersion + ".jar"));
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool SystemProxyAvailable()
        {
            try
            {
                IWebProxy proxy = WebRequest.GetSystemWebProxy();
                if (proxy == null)
                {
                    return false;
                }

                Uri resolved = proxy.GetProxy(new Uri("https://resources.download.minecraft.net/"));
                return resolved != null &&
                       !string.Equals(resolved.Host, "resources.download.minecraft.net", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string BaseOf(Source source)
        {
            switch (source)
            {
                case Source.BmclApi2:
                    return MirrorHttpHandler.BmclApi2;
                case Source.BmclApi:
                    return MirrorHttpHandler.BmclApi;
                default:
                    return null;
            }
        }

        private static string ProbeUrl(Source source, string path)
        {
            bool asset = path == ProbeObject;
            if (source == Source.Official)
            {
                return asset
                    ? "https://resources.download.minecraft.net/" + ProbeObject
                    : "https://libraries.minecraft.net/" + ProbeLibrary;
            }

            return asset
                ? BaseOf(source) + "/assets/" + ProbeObject
                : BaseOf(source) + "/maven/" + ProbeLibrary;
        }

        private static string LabelOf(Source source, ProxyMode proxy)
        {
            string name = source == Source.Official ? "官方" : (source == Source.BmclApi2 ? "BMCLAPI2" : "BMCLAPI");
            if (proxy == ProxyMode.Direct)
            {
                return name + " 直连";
            }

            return name + (proxy == ProxyMode.SystemProxy ? " 系统代理" : " 代理");
        }

        /// <summary>4 路并发各取 512 KB，模拟真实多线程下载，避免单连接首字节延迟把速度算低。</summary>
        private const int ProbeConnections = 4;
        private const long ProbeChunk = 512 * 1024;
        private const long LibraryProbeBytes = 256 * 1024;

        private static async Task<double> ProbeAssetsAsync(string url, ProxyMode mode)
        {
            try
            {
                using (var handler = NetworkConfig.CreateHandler(mode))
                using (var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
                using (var cts = new CancellationTokenSource(ProbeCap))
                {
                    var watch = Stopwatch.StartNew();
                    var tasks = new Task<long>[ProbeConnections];
                    for (int i = 0; i < ProbeConnections; i++)
                    {
                        long from = i * ProbeChunk;
                        tasks[i] = ReadRangeAsync(client, url, from, ProbeChunk, cts.Token);
                    }

                    long[] counts = await Task.WhenAll(tasks).ConfigureAwait(false);
                    long total = counts.Sum();
                    double seconds = Math.Max(0.2, watch.Elapsed.TotalSeconds);
                    return total < ProbeChunk ? -1 : total / 1048576.0 / seconds;
                }
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static async Task<long> ReadRangeAsync(HttpClient client, string url, long from, long length, CancellationToken token)
        {
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    request.Headers.Range = new RangeHeaderValue(from, from + length - 1);
                    request.Headers.UserAgent.ParseAdd("RSTC-Updater/" + SelfUpdater.CurrentVersion);
                    using (HttpResponseMessage response = await client
                               .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                               .ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            return 0;
                        }

                        using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {
                            byte[] buffer = new byte[64 * 1024];
                            long total = 0;
                            while (total < length)
                            {
                                int read;
                                try
                                {
                                    read = await stream.ReadAsync(buffer, 0, (int)Math.Min(buffer.Length, length - total), token)
                                        .ConfigureAwait(false);
                                }
                                catch (OperationCanceledException)
                                {
                                    break;
                                }

                                if (read <= 0)
                                {
                                    break;
                                }

                                total += read;
                            }

                            return total;
                        }
                    }
                }
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>只验证库文件路径可下载（不参与速度），BMCLAPI 的 /maven 对多数库返回 403。</summary>
        private static async Task<bool> ProbeLibraryOkAsync(string url, ProxyMode mode)
        {
            try
            {
                using (var handler = NetworkConfig.CreateHandler(mode))
                using (var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
                using (var cts = new CancellationTokenSource(ProbeCap))
                {
                    long read = await ReadRangeAsync(client, url, 0, LibraryProbeBytes, cts.Token).ConfigureAwait(false);
                    return read >= 16 * 1024;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
