using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;

namespace Cwipc.Tests
{
    /// <summary>
    /// Point cloud readers (AsyncPointCloudReader subclasses) on their worker threads.
    /// Need cwipc installed, like NativeLibraryTests.
    /// </summary>
    public class AsyncReaderTests
    {
        /// <summary>
        /// The "Networked" source has no native reader of its own (it reads through a TCP reader
        /// and a decoder), which AsyncPointCloudReader.Start() didn't allow for (#83). Nothing
        /// listens on the port, so its TCP reader only logs connection warnings; it must stop
        /// well within AsyncWorker's join timeout (5 s), without errors.
        /// </summary>
        [Test]
        public void NetworkCaptureReaderStartsAndStops()
        {
            var errors = new List<string>();
            Application.LogCallback onLog = (message, stackTrace, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception)
                {
                    lock (errors) errors.Add(message);
                }
            };
            var outQueue = new QueueThreadSafe("AsyncReaderTests.out");
            Application.logMessageReceivedThreaded += onLog;
            AsyncNetworkCaptureReader reader = null;
            long stopMs;
            try
            {
                reader = new AsyncNetworkCaptureReader("tcp://127.0.0.1:9", false, outQueue);
                System.Threading.Thread.Sleep(200);
            }
            finally
            {
                var timer = Stopwatch.StartNew();
                reader?.StopAndWait();
                stopMs = timer.ElapsedMilliseconds;
                Application.logMessageReceivedThreaded -= onLog;
            }
            // The bound that matters: well under AsyncWorker's join timeout (5 s), i.e. nothing got stuck.
            Assert.Less(stopMs, 4000, $"StopAndWait() took {stopMs} ms: a worker or helper thread didn't wake up");
            lock (errors)
            {
                Assert.That(errors, Is.Empty, "errors logged:\n" + string.Join("\n", errors));
            }
        }

        /// <summary>
        /// The prerecorded reader has no thread of its own, only its tile readers do. StopAndWait()
        /// must stop those too, and close their output queues: it used to return at once with
        /// "No thread", leaving them running after their consumers had stopped (#105).
        /// </summary>
        [Test]
        public void PrerecordedReaderStopAndWaitStopsItsTileReaders()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cwipc_unity_test_" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            var outQueue = new QueueThreadSafe("AsyncReaderTests.prerecordedOut", 2, true);
            AsyncPrerecordedReader reader = null;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"pc{i}.ply"),
                        "ply\nformat ascii 1.0\nelement vertex 3\n" +
                        "property float x\nproperty float y\nproperty float z\n" +
                        "property uchar red\nproperty uchar green\nproperty uchar blue\n" +
                        "end_header\n0 0 0 255 0 0\n0.1 0 0 0 255 0\n0 0.1 0 0 0 255\n");
                }
                reader = new AsyncPrerecordedReader(dir, 0, 15, outQueue);
                System.Threading.Thread.Sleep(300);
                var timer = Stopwatch.StartNew();
                reader.StopAndWait();
                long stopMs = timer.ElapsedMilliseconds;
                Assert.IsTrue(outQueue.IsClosed(), "StopAndWait() didn't stop the tile reader (its output queue is still open)");
                Assert.Less(stopMs, 4000, $"StopAndWait() took {stopMs} ms");
            }
            finally
            {
                reader?.StopAndWait();
                outQueue.Close(); // frees what's left in it
                System.IO.Directory.Delete(dir, true);
            }
        }
    }
}
