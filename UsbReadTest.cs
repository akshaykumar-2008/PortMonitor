using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace PortMonitor
{
    internal static class UsbReadTest
    {
        public static int Run(string path)
        {
            if (path == null)
            {
                Console.Write("Path to a large file on your USB drive (Enter to cancel): ");
                // Explorer can wrap a pasted path in quotes.
                path = Console.ReadLine()?.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(path))
                    return 0;
            }

            using var stop = new CancellationTokenSource();
            ConsoleCancelEventHandler cancel = (_, args) =>
            {
                args.Cancel = true;
                stop.Cancel();
            };
            Console.CancelKeyPress += cancel;
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 0, FileOptions.SequentialScan);
                if (!file.CanSeek || file.Length == 0)
                {
                    Console.Error.WriteLine("Choose a non-empty file.");
                    return 1;
                }

                long length = file.Length;
                var buffer = new byte[1024 * 1024];
                long total = 0;
                Console.WriteLine($"Reading {length / 1_000_000d:N1} MB. Press Ctrl+C to cancel.");
                var timer = Stopwatch.StartNew();
                long nextUpdate = 1_000;
                int progressWidth = 0;
                try
                {
                    while (total < length)
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        int count = file.Read(buffer, 0, (int)Math.Min(buffer.Length, length - total));
                        if (count == 0)
                            throw new IOException("The file ended before the test completed.");
                        total += count;

                        long elapsed = timer.ElapsedMilliseconds;
                        if (elapsed >= nextUpdate && total < length)
                        {
                            double speed = total / (elapsed / 1_000d);
                            double remaining = (length - total) / speed;
                            string eta = remaining < 60 ? $"{Math.Ceiling(remaining):F0} s" : $"{remaining / 60:F1} min";
                            double fractionRead = Math.Floor((double)total / length * 1_000) / 1_000;
                            string progress = $"{fractionRead:P1} read | {speed / 1_000_000:F1} MB/s | ETA {eta}";
                            if (Console.IsErrorRedirected)
                                Console.Error.WriteLine(progress);
                            else
                            {
                                progressWidth = Math.Max(progressWidth, progress.Length);
                                Console.Error.Write("\r" + progress.PadRight(progressWidth));
                            }
                            nextUpdate = elapsed + 1_000;
                        }
                    }
                }
                finally
                {
                    timer.Stop();
                    if (progressWidth > 0)
                        Console.Error.WriteLine();
                }
                stop.Token.ThrowIfCancellationRequested();

                double seconds = timer.Elapsed.TotalSeconds;
                Console.WriteLine($"Read {total:N0} bytes in {seconds:F3} seconds.");
                if (seconds > 0)
                    Console.WriteLine($"Average read speed: {total / seconds / 1_000_000:F2} MB/s");
                else
                    Console.WriteLine("The test was too short to measure. Choose a larger file.");
                Console.WriteLine("Windows may serve some data from its file cache.");
                return seconds > 0 ? 0 : 1;
            }
            catch (OperationCanceledException)
            {
                Console.Error.WriteLine("Read test canceled.");
                return 1;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.Error.WriteLine($"Could not read the file. {error.Message}");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancel;
            }
        }
    }
}
