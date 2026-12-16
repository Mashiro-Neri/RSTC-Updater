using System;

namespace RstcUpdater
{
    /// <summary>单行进度条（\r 原地刷新）：标签 + 彩色进度条 + 百分比 + MB + 速度 + 剩余时间。</summary>
    internal static class ProgressLine
    {
        private static int _lastLength;

        public static bool ParallelRequested;
        private static bool _parallel;
        private static long _vDone, _vTotal, _pDone, _pTotal;
        private static double _vSpeed, _pSpeed;
        private static bool _vFinished, _pFinished;
        private static string _vSummary = "", _pSummary = "";
        private static int _vanillaWaitSeconds;
        private static int _fileDone, _fileTotal;
        private static int _packConnectSeconds;
        private static int _packStallSeconds;
        private static string _packSource = "";
        private static bool _suspended;
        private static readonly object RenderGate = new object();

        public static bool Parallel
        {
            get { return _parallel; }
        }

        public static void Draw(string label, long done, long total, double mibPerSecond, string extra = null)
        {
            int percent = total > 0 ? (int)Math.Min(100, done * 100L / total) : 0;
            const int barWidth = 28;
            int filled = Math.Max(0, Math.Min(barWidth, percent * barWidth / 100));
            string filledBar = new string('█', filled);
            string emptyBar = new string('░', barWidth - filled);
            string eta = "--:--";
            if (mibPerSecond > 0.05 && total > done)
            {
                int seconds = (int)Math.Min(359999, (total - done) / 1048576.0 / mibPerSecond);
                eta = TimeSpan.FromSeconds(seconds).ToString("mm\\:ss");
            }

            string head = "\r  " + label + " [";
            string tail = string.Format("] {0,3}%  {1:F1}/{2:F1} MB  {3:F1} MB/s  剩余 {4}",
                percent, done / 1048576.0, total / 1048576.0, mibPerSecond, eta);
            string suffix = string.IsNullOrEmpty(extra) ? "" : "  " + extra;

            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write(head);
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write(filledBar);
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write(emptyBar);
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write(tail);
            if (suffix.Length > 0)
            {
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.Write(suffix);
            }

            Console.ResetColor();
            int length = VisibleLength(head) + barWidth + VisibleLength(tail) + VisibleLength(suffix);
            if (_lastLength > length)
            {
                Console.Write(new string(' ', _lastLength - length));
            }

            _lastLength = length;
            Console.Out.Flush();
        }

        public static void Clear()
        {
            if (_lastLength > 0)
            {
                Console.Write("\r" + new string(' ', Math.Min(_lastLength, 200)) + "\r");
                _lastLength = 0;
            }

            Console.Out.Flush();
        }

        /// <summary>
        /// 耗时的未知进度扫描：转轮 + 已发现文件数 + 已用秒数，原地刷新且不换行。
        /// 调用方在扫描结束后必须调用 Clear()。只用于交互式前台扫描，不参与并行下载渲染。
        /// </summary>
        public static void DrawLoading(string label, int frame, TimeSpan elapsed, int filesFound)
        {
            string spin = "|/-\\"[((frame % 4) + 4) % 4].ToString();
            string detail = filesFound > 0
                ? "  已发现 " + filesFound.ToString("N0") + " 个文件  ·  " + (int)elapsed.TotalSeconds + "s"
                : "  正在读取来源文件夹  ·  " + (int)elapsed.TotalSeconds + "s";
            string headText = "  " + spin + " " + label;
            int width;
            try
            {
                width = Console.WindowWidth;
            }
            catch (Exception)
            {
                width = 0;
            }

            if (width > 0)
            {
                int available = Math.Max(1, width - 1);
                if (VisibleLength(headText) > available)
                {
                    label = TruncateToWidth(label, Math.Max(0, available - 4));
                    headText = "  " + spin + " " + label;
                }

                int detailWidth = Math.Max(0, available - VisibleLength(headText));
                detail = TruncateToWidth(detail, detailWidth);
            }

            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write("\r  ");
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Write(spin);
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write(" " + label);
            if (detail.Length > 0)
            {
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.Write(detail);
            }

            Console.ResetColor();
            int length = VisibleLength(headText) + VisibleLength(detail);
            if (_lastLength > length)
            {
                Console.Write(new string(' ', _lastLength - length));
            }

            _lastLength = length;
            Console.Out.Flush();
        }

        /// <summary>按字节进度的单行（迁移等大文件场景）：标签 + 进度条 + 百分比 + MB + 文件数 + 当前文件 + 剩余。</summary>
        public static void DrawTransfer(string label, long doneBytes, long totalBytes, int doneFiles, int totalFiles,
            string current, TimeSpan elapsed)
        {
            int percent = totalBytes > 0 ? (int)Math.Min(100, doneBytes * 100L / totalBytes) : 0;
            double speed = elapsed.TotalSeconds > 0.2 ? doneBytes / elapsed.TotalSeconds / 1048576.0 : 0;
            string eta = "--:--";
            if (speed > 0.02 && totalBytes > doneBytes)
            {
                int seconds = (int)Math.Min(359999, (totalBytes - doneBytes) / 1048576.0 / speed);
                eta = TimeSpan.FromSeconds(seconds).ToString("mm\\:ss");
            }

            string head = "\r  " + label + " [";
            string tailFull = string.Format("] {0,3}%  {1:F1}/{2:F1} MiB  {3}/{4}  {5:F1} MB/s  剩余 {6}",
                percent, doneBytes / 1048576.0, totalBytes / 1048576.0,
                doneFiles, totalFiles, speed, eta);
            string tailShort = string.Format("] {0,3}%  {1:F1}/{2:F1} MiB  {3:F1} MB/s  {4}/{5}",
                percent, doneBytes / 1048576.0, totalBytes / 1048576.0, speed, doneFiles, totalFiles);
            string tailMini = string.Format("] {0,3}%", percent);
            string suffix = string.IsNullOrEmpty(current) ? "" : "  " + current;
            int width = SafeWindowWidth();
            int barWidth = 24;
            string tail = tailFull;
            bool showBar = true;
            if (width > 0)
            {
                // 逐级收缩：宽屏完整显示；80 列去掉“剩余”与文件名；窄屏用最短尾串并按剩余列数缩条，绝不折行。
                int available = Math.Max(1, width - 1);
                if (VisibleLength(head) + barWidth + VisibleLength(tail) > available)
                {
                    tail = tailShort;
                    barWidth = Math.Min(barWidth, available - VisibleLength(head) - VisibleLength(tail));
                }

                if (barWidth < 10)
                {
                    tail = tailMini;
                    barWidth = Math.Min(24, available - VisibleLength(head) - VisibleLength(tail));
                }

                if (barWidth < 4)
                {
                    // 窗口窄到连 4 格条都放不下（约 ≤17 列）：放弃进度条，只留标签与百分比。
                    showBar = false;
                }
                else
                {
                    int used = VisibleLength(head) + barWidth + VisibleLength(tail);
                    suffix = TruncateToWidth(suffix, Math.Max(0, width - used - 2));
                }
            }

            if (!showBar)
            {
                string compact = "  " + label + " " + percent + "%";
                if (VisibleLength(compact) > width - 1)
                {
                    compact = " " + percent + "%";
                }

                compact = TruncateToWidth(compact, Math.Max(0, width - 1));
                Console.ForegroundColor = ConsoleColor.Gray;
                Console.Write("\r" + compact);
                Console.ResetColor();
                int compactLength = VisibleLength(compact);
                if (_lastLength > compactLength)
                {
                    Console.Write(new string(' ', _lastLength - compactLength));
                }

                _lastLength = compactLength;
                Console.Out.Flush();
                return;
            }

            int filled = Math.Max(0, Math.Min(barWidth, percent * barWidth / 100));
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write(head);
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write(new string('█', filled));
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write(new string('░', barWidth - filled));
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write(tail);
            if (suffix.Length > 0)
            {
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.Write(suffix);
            }

            Console.ResetColor();
            int length = VisibleLength(head) + barWidth + VisibleLength(tail) + VisibleLength(suffix);
            if (_lastLength > length)
            {
                Console.Write(new string(' ', _lastLength - length));
            }

            _lastLength = length;
            Console.Out.Flush();
        }

        private static int SafeWindowWidth()
        {
            try
            {
                return Console.WindowWidth;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static string TruncateToWidth(string text, int maxWidth)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 0)
            {
                return "";
            }

            int width = 0;
            var builder = new System.Text.StringBuilder();
            foreach (char c in text)
            {
                int charWidth = c >= 0x2E80 ? 2 : 1;
                if (width + charWidth > maxWidth)
                {
                    break;
                }

                builder.Append(c);
                width += charWidth;
            }

            return builder.ToString();
        }

        /// <summary>按“文件数”计数的进度行（迁移等无法预知字节数的场景）。</summary>
        public static void DrawCount(string label, int done, int total, string extra = null)
        {
            int percent = total > 0 ? (int)Math.Min(100, (long)done * 100L / total) : 0;
            const int barWidth = 24;
            int filled = Math.Max(0, Math.Min(barWidth, percent * barWidth / 100));
            string head = "\r  " + label + " [";
            string tail = string.Format("] {0,3}%  {1}/{2}", percent, done, total);
            string suffix = string.IsNullOrEmpty(extra) ? "" : "  " + extra;

            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write(head);
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write(new string('█', filled));
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write(new string('░', barWidth - filled));
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write(tail);
            if (suffix.Length > 0)
            {
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.Write(suffix);
            }

            Console.ResetColor();
            int length = VisibleLength(head) + barWidth + VisibleLength(tail) + VisibleLength(suffix);
            if (_lastLength > length)
            {
                Console.Write(new string(' ', _lastLength - length));
            }

            _lastLength = length;
            Console.Out.Flush();
        }

        /// <summary>打印卡片等多行输出前暂停刷新，避免进度条盖住卡片首行。</summary>
        public static void Suspend()
        {
            lock (RenderGate)
            {
                _suspended = true;
                Clear();
            }
        }

        public static void Resume()
        {
            lock (RenderGate)
            {
                _suspended = false;
            }
            DrawParallel();
        }

        public static void BeginParallel()
        {
            ParallelRequested = false;
            _parallel = true;
            _vDone = _vTotal = _pDone = _pTotal = 0;
            _vSpeed = _pSpeed = 0;
            _vFinished = _pFinished = false;
            _vSummary = _pSummary = "";
            _vanillaWaitSeconds = 0;
            _fileDone = _fileTotal = 0;
            _packConnectSeconds = 0;
            _packStallSeconds = 0;
            _packSource = "";
            _suspended = false;
        }

        /// <summary>原版下载尚未产生字节时（CmlLib 正在核对本地文件），每秒刷新已等待秒数。</summary>
        public static void SetVanillaWait(int seconds)
        {
            _vanillaWaitSeconds = seconds;
            DrawParallel();
        }

        /// <summary>核对阶段没有字节进度，用 CmlLib 的文件计数显示“核对 1262/5225”。</summary>
        public static void SetVanillaFiles(int done, int total)
        {
            lock (RenderGate)
            {
                _fileDone = done;
                _fileTotal = total;
            }
            DrawParallel();
        }

        /// <summary>整合包还没收到第一个字节（正在连接镜像/等响应）时显示「连接中 Ns · 源」。</summary>
        public static void SetPackConnecting(int seconds, string source)
        {
            lock (RenderGate)
            {
                _packConnectSeconds = seconds;
                _packStallSeconds = 0;
                _packSource = source ?? "";
            }
            DrawParallel();
        }

        /// <summary>整合包已收到字节但长时间没新增（镜像限速/连接半死）时显示等待秒数。</summary>
        public static void SetPackStalled(int seconds)
        {
            _packStallSeconds = seconds;
            DrawParallel();
        }

        public static void UpdateParallelVanilla(long done, long total, double speed)
        {
            _vDone = done;
            _vTotal = total;
            _vSpeed = speed;
            DrawParallel();
        }

        public static void UpdateParallelPack(long done, long total, double speed)
        {
            _pDone = done;
            _pTotal = total;
            _pSpeed = speed;
            _packStallSeconds = 0;
            DrawParallel();
        }

        public static void SetParallelVanillaSummary(string summary)
        {
            _vFinished = true;
            _vSummary = summary;
            DrawParallel();
        }

        public static void SetParallelPackSummary(string summary)
        {
            _pFinished = true;
            _pSummary = summary;
            DrawParallel();
        }

        public static void FinishParallel()
        {
            _parallel = false;
            Clear();
            if (!string.IsNullOrEmpty(_vSummary))
            {
                Console.WriteLine("  " + _vSummary);
            }

            if (!string.IsNullOrEmpty(_pSummary))
            {
                Console.WriteLine("  " + _pSummary);
            }

            _vSummary = _pSummary = "";
            _vFinished = _pFinished = false;
            Console.Out.Flush();
        }

        public static void AbortParallel()
        {
            _parallel = false;
            ParallelRequested = false;
            Clear();
        }

        private static void DrawParallel()
        {
            if (!_parallel)
            {
                return;
            }

            lock (RenderGate)
            {
                if (_suspended)
                {
                    return;
                }
                DrawParallelCore();
            }
        }

        private static void DrawParallelCore()
        {
            int width;
            try
            {
                width = Console.WindowWidth;
            }
            catch (Exception)
            {
                width = 0;
            }

            if (width < 90)
            {
                string vShort = _vFinished
                    ? "完成"
                    : _vTotal > 0
                        ? Percent(_vDone, _vTotal) + "%"
                        : _fileTotal >= 50
                            ? "核对 " + _fileDone + "/" + _fileTotal
                            : _vanillaWaitSeconds >= 3 ? "核对文件 " + _vanillaWaitSeconds + "s" : "准备中";
                string pShort = _pFinished
                    ? "完成"
                    : _pTotal > 0
                        ? Percent(_pDone, _pTotal) + "%" +
                          (_packStallSeconds >= 5 ? " 等待" + _packStallSeconds + "s" : "")
                        : _packConnectSeconds >= 2 ? "连接中 " + _packConnectSeconds + "s" : "准备中";
                string shortLine = string.Format("\r  原版 {0}  整合包 {1}  合计 {2:F1} MB/s   ",
                    vShort, pShort,
                    (_vFinished ? 0 : _vSpeed) + (_pFinished ? 0 : _pSpeed));
                Console.Write(shortLine);
                _lastLength = shortLine.Length;
                Console.Out.Flush();
                return;
            }

            const int barWidth = 14;
            string head = "\r  原版 [";
            string mid = "   整合包 [";
            string vInfo = _vFinished
                ? "完成"
                : _vTotal > 0
                    ? string.Format("{0,3}%  {1:F0}/{2:F0}MB", Percent(_vDone, _vTotal),
                        _vDone / 1048576.0, _vTotal / 1048576.0)
                    : _fileTotal >= 50
                        ? "核对 " + _fileDone + "/" + _fileTotal
                        : _vanillaWaitSeconds >= 3
                            ? "核对文件 " + _vanillaWaitSeconds + "s"
                            : "准备中";
            string pInfo = _pFinished
                ? "完成"
                : _pTotal > 0
                    ? string.Format("{0,3}%  {1:F0}/{2:F0}MB", Percent(_pDone, _pTotal),
                        _pDone / 1048576.0, _pTotal / 1048576.0)
                    : _packConnectSeconds >= 2
                        ? "连接中 " + _packConnectSeconds + "s" + (string.IsNullOrEmpty(_packSource) ? "" : " · " + _packSource)
                        : "准备中";
            if (_pTotal > 0 && _packStallSeconds >= 5)
            {
                pInfo += " · 等待 " + _packStallSeconds + "s";
            }
            string tail = string.Format("   合计 {0:F1} MB/s   ",
                (_vFinished ? 0 : _vSpeed) + (_pFinished ? 0 : _pSpeed));

            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write(head);
            WriteParallelBar(_vDone, _vTotal, _vFinished);
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write("] " + vInfo);
            Console.Write(mid);
            WriteParallelBar(_pDone, _pTotal, _pFinished);
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.Write("] " + pInfo);
            Console.Write(tail);
            Console.ResetColor();

            int length = VisibleLength(head) + barWidth + VisibleLength("] " + vInfo) + VisibleLength(mid) +
                         barWidth + VisibleLength("] " + pInfo) + VisibleLength(tail);
            if (_lastLength > length)
            {
                Console.Write(new string(' ', _lastLength - length));
            }

            _lastLength = length;
            Console.Out.Flush();
        }

        private static void WriteParallelBar(long done, long total, bool finished)
        {
            const int barWidth = 14;
            int percent = finished ? 100 : Percent(done, total);
            int filled = finished ? barWidth : Math.Max(0, Math.Min(barWidth, percent * barWidth / 100));
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write(new string('█', filled));
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write(new string('░', barWidth - filled));
        }

        private static int Percent(long done, long total)
        {
            return total > 0 ? (int)Math.Min(100, done * 100L / total) : 0;
        }

        private static int VisibleLength(string text)
        {
            int width = 0;
            foreach (char c in text)
            {
                width += c >= 0x1100 && (c <= 0x115F || (c >= 0x2E80 && c <= 0xA4CF) ||
                                          (c >= 0xAC00 && c <= 0xD7A3) || (c >= 0xF900 && c <= 0xFAFF) ||
                                          (c >= 0xFE30 && c <= 0xFE6F) || (c >= 0xFF00 && c <= 0xFF60) ||
                                          (c >= 0xFFE0 && c <= 0xFFE6))
                    ? 2
                    : 1;
            }

            return width;
        }
    }
}
