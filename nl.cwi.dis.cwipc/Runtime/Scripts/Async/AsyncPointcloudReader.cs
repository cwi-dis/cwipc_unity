using System.Collections;
using System.Collections.Generic;
using System.Transactions;
using UnityEngine;
#if !VRT_WITHOUT_STATS
using Statistics = Cwipc.Statistics;
#endif

namespace Cwipc
{
    using Timestamp = System.Int64;
    using Timedelta = System.Int64;

    public abstract class AsyncPointCloudReader : AsyncReader, ITileDescriptionProvider, IPointCloudPositionProvider
    {
        protected cwipc.source reader;
        public float voxelSize;
        protected System.TimeSpan frameInterval;  // Interval between frame grabs, if maximum framerate specified
        protected System.DateTime earliestNextCapture;    // Earliest time we want to do the next capture, if non-null.
        protected QueueThreadSafe outQueue;
        protected QueueThreadSafe out2Queue;
        protected bool dontWait = false;
        protected float[] bbox;
        private cwipc.pointcloud mostRecentPC = null;
        
        protected AsyncPointCloudReader(QueueThreadSafe _outQueue, QueueThreadSafe _out2Queue = null) : base()
        {
            outQueue = _outQueue;
            out2Queue = _out2Queue;
        }

        /// <summary>
        /// Start the native reader (if this class uses one: subclasses that get their point clouds
        /// elsewhere leave reader null, #83) and then the worker thread.
        /// Throws if the native reader can't be started (for example a camera that is configured but
        /// not connected), instead of running a worker thread that polls a reader that isn't
        /// playing (#81). The queues are left open: the caller may pass them to a fallback reader.
        /// </summary>
        protected override void Start()
        {
            if (reader != null && !reader.start())
            {
                reader.free();
                reader = null;
                throw new System.Exception($"{Name()}: cannot start point cloud reader");
            }
#if !VRT_WITHOUT_STATS
            // Here, not in the constructor: a reader that never runs (AsyncPrerecordedBaseReader, whose
            // tile readers do the work) gets no stats, so it has no Final() to call (#89).
            stats = new Stats(Name());
#endif
            base.Start();
        }

        public virtual PointCloudTileDescription[] getTiles()
        {
            cwipc.tileinfo[] origTileInfo;
            // Called on the main thread; AsyncOnStop() frees the reader on the worker thread (#82).
            lock (this)
            {
                if (reader == null) return null;
                origTileInfo = reader.get_tileinfo();
            }
            if (origTileInfo == null || origTileInfo.Length == 0) return null;
            int nTile = origTileInfo.Length;
            PointCloudTileDescription[] rv = new PointCloudTileDescription[nTile];
            for (int i = 0; i < nTile; i++)
            {
                rv[i].normal = new Vector3((float)origTileInfo[i].normal.x, (float)origTileInfo[i].normal.y, (float)origTileInfo[i].normal.z).normalized;
                rv[i].cameraName = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(origTileInfo[i].cameraName);
                rv[i].cameraMask = origTileInfo[i].cameraMask;
            }
            return rv;
        }

        public void SetCrop(float[] _bbox)
        {
            bbox = _bbox;
        }

        public void ClearCrop()
        {
            bbox = null;
        }
        /// <summary>
        /// This method is called on every pointcloud just as it has been gotten from the source, before further processing.
        /// It can be implemented by subclasses, for example to get access to pointcloud metadata.
        /// </summary>
        /// <param name="pc"></param>
        protected virtual void OptionalProcessing(cwipc.pointcloud pc)
        {

        }

        public override void Stop()
        {
            // Runs on the calling (main) thread. Only signal the worker thread: it may be inside
            // reader.get() right now (the synthetic reader sleeps there until the next frame is due),
            // and stopping or freeing the native reader under it crashes in native code (#60).
            // AsyncOnStop() cleans up on the worker thread, once its loop has ended.
            base.Stop();
            // Closing the queues does belong here: a worker blocked in Enqueue on a full,
            // non-dropping queue needs it to wake up.
            if (outQueue != null && !outQueue.IsClosed()) outQueue.Close();
            if (out2Queue != null && !out2Queue.IsClosed()) out2Queue.Close();
        }

        public override void AsyncOnStop()
        {
            // Runs on the worker thread, after its loop has ended. The main thread may still call
            // getTiles() or GetCameraCount(), so free the reader under the same lock (#82).
            lock (this)
            {
                if (reader != null)
                {
                    reader.stop();
                    reader.free();
                    reader = null;
                }
            }
            if (outQueue != null && !outQueue.IsClosed()) outQueue.Close();
            if (out2Queue != null && !out2Queue.IsClosed()) out2Queue.Close();
            lock (this)
            {
                if (mostRecentPC != null)
                {
                    mostRecentPC.free();
                    mostRecentPC = null;
                }
            }
#if !VRT_WITHOUT_STATS
            stats.Final();
#endif
            base.AsyncOnStop();
        }

        protected override void AsyncUpdate()
        {
            //
            // Limit framerate, if required
            //
            if (earliestNextCapture != null)
            {
                System.TimeSpan sleepDuration = earliestNextCapture - System.DateTime.Now;
                if (sleepDuration > System.TimeSpan.FromSeconds(0))
                {
                    System.Threading.Thread.Sleep(sleepDuration);
                }
            }
            if (frameInterval != null)
            {
                earliestNextCapture = System.DateTime.Now + frameInterval;
            }
           
            cwipc.pointcloud pc = GetOnePointcloud();
           
            if (pc == null) return;
            if (!isRunning)
            {
                // Stopped while we were capturing: the queues are (being) closed, don't enqueue (#60).
                pc.free();
                return;
            }
           
            OptionalProcessing(pc);
            Timedelta downsampleDuration = 0;
            if (voxelSize != 0)
            {
                System.DateTime downsampleStartTime = System.DateTime.Now;
                var newPc = cwipc.downsample(pc, voxelSize);
                if (newPc == null)
                {
                    Debug.LogWarning($"{Name()}: Voxelating pointcloud with {voxelSize} got rid of all points?");
                }
                else
                {
                    pc.free();
                    pc = newPc;
                }
                System.DateTime downsampleStopTime = System.DateTime.Now;
                downsampleDuration = (Timedelta)(downsampleStopTime - downsampleStartTime).TotalMilliseconds;

            }

            if (bbox != null)
            {
                cwipc.pointcloud newPc = cwipc.crop(pc, bbox);
                pc.free();
                pc = newPc;
            }

#pragma warning disable CS0219 // Variable is assigned but its value is never used
            bool didDrop = false;
            bool didDropSelf = false;
#pragma warning restore CS0219 // Variable is assigned but its value is never used
            Timedelta encoderQueuedDuration = 0;
            if (outQueue == null)
            {
                //Debug.LogError($"Programmer error: {Name()}: no outQueue, dropping pointcloud");
            }
            else
            {
                bool ok = outQueue.Enqueue(pc.AddRef());
                if (!ok)
                {
                    didDropSelf = true;
                }
            }
            if (out2Queue == null)
            {
                // This is not an error. Debug.LogError($"{Name()}: no outQueue2, dropping pointcloud");
            }
            else
            {
                encoderQueuedDuration = out2Queue.QueuedDuration();
                bool ok = out2Queue.Enqueue(pc.AddRef());
                if (!ok)
                {
                    didDrop = true;
                }
            }
#if !VRT_WITHOUT_STATS
            // While stopping (Stop() closes the queues) a failed Enqueue() is not a drop, and a missing queue not unused (cwi-dis/VR2Gather#457).
            stats.statsUpdate(pc.count(), pc.cellsize(), downsampleDuration, didDrop && isRunning, didDropSelf && isRunning, out2Queue == null && isRunning, outQueue == null && isRunning, encoderQueuedDuration, pc.timestamp());
#endif
            lock(this)
            {
                mostRecentPC?.free();
                mostRecentPC = pc;
            }
        }

        protected virtual cwipc.pointcloud GetOnePointcloud()
        {
            if (dontWait)
            {
                if (!reader.available(false)) return null;
            }
            return reader?.get();
        }

        public Vector3? GetPosition()
        {
            cwipc.pointcloud pc = null;
            lock (this)
            {
                pc = mostRecentPC;
                if (pc == null)
                {
                    return null;
                }

                Vector3? rv = ComputePosition(pc);
                return rv;
            }
        }

        /// <summary>
        /// Find the head in the most recent point cloud (#106): DetectBody() without the forward.
        /// </summary>
        public DetectedHead? DetectHead(bool octreeVoxelization = false)
        {
            return DetectBody(octreeVoxelization)?.head;
        }

        /// <summary>
        /// Find the head and the body's forward direction in the most recent point cloud (#113). Runs on
        /// the caller's thread: only taking a reference to the point cloud holds the lock, so the capture
        /// thread isn't held up.
        /// </summary>
        public DetectedBody? DetectBody(bool octreeVoxelization = false)
        {
            cwipc.pointcloud pc;
            lock (this)
            {
                if (mostRecentPC == null) return null;
                pc = (cwipc.pointcloud)mostRecentPC.AddRef();
            }
            try
            {
                return BodyDetection.Detect(pc, octreeVoxelization);
            }
            finally
            {
                pc.free();
            }
        }

        /// <summary>The capturer's JSON configuration, or null if this reader has none (only camera capturers do).</summary>
        public virtual string GetCaptureConfig() => null;

        public int GetCameraCount()
        {
            cwipc.tileinfo[] origTileInfo;
            // Called on the main thread; AsyncOnStop() frees the reader on the worker thread (#82).
            lock (this)
            {
                if (reader == null) return 0;
                origTileInfo = reader.get_tileinfo();
            }
            if (origTileInfo == null) return 0;
            return origTileInfo.Length;
        }

        protected Vector3? ComputePosition(cwipc.pointcloud pc)
        {
            cwipc.pointcloud pcTmp;
            bool pcTmpAllocated = false;
            // Find bounding box and centroid of the point cloud
            Vector3 corner1, corner2, centroid;
            if (!AnalysePointcloud(pc, out corner1, out corner2, out centroid))
            {
                return null;
            }
            // If the bounding box is far too big we should limit it and recompute,
            // to get rid of outliers
            Vector3 bbSize = corner2 - corner1;
            if (bbSize.x > 1 || bbSize.y > 1)
            {
                corner1.x = centroid.x - 0.5f;
                corner1.z = centroid.z - 0.5f;
                corner2.x = centroid.x + 0.5f;
                corner2.z = centroid.z + 0.5f;
                pcTmp = cwipc.crop(pc, corner1, corner2);
                pcTmpAllocated = true;
                AnalysePointcloud(pcTmp, out corner1, out corner2, out centroid);
            } 
            else
            {
                pcTmp = pc;
            }
            // limit pointcloud to torso
            // recompute centroid
            Vector3 rv = centroid;
            rv.y = 0;
            bool mirrorX = true; // Should this be an attribute so we can also opt for mirroring Z?
            if (mirrorX)
            {
                rv.x = -rv.x;
            }
            if (pcTmpAllocated)
            {
                pcTmp.free();
            }
            return rv;
        }

        protected bool AnalysePointcloud(cwipc.pointcloud pc, out Vector3 corner1, out Vector3 corner2, out Vector3 centroid)
        {
            // xxxjack we only compute the centroid, based on a random sample of 300 points.
            // Otherwise things become far too expensive.
            const int minPointsForAnalysis = 3000; // xxxjack This should probably be a configurable parameter
            
            corner1 = Vector3.zero;
            corner2 = Vector3.zero;
            centroid = pc.get_centroid(minPointsForAnalysis);
            return pc.count() >= minPointsForAnalysis;
        }

#if !VRT_WITHOUT_STATS
        protected class Stats : Statistics
        {
            public Stats(string name) : base(name) { }

            bool warnedExcessiveDrops = false;
            double statsTotalPoints = 0;
            double statsTotalPointclouds = 0;
            double statsTotalPointSize = 0;
            double statsDrops = 0;
            double statsSelfDrops = 0;
            double statsUnused = 0;
            double statsUnusedSelf = 0;
            double statsQueuedDuration = 0;
            double statsDownsampleDuration = 0;
            int statsAggregatePackets = 0;
            Timestamp lastTimestamp = 0;

            public void statsUpdate(int pointCount, float pointSize, Timedelta downsampleDuration, bool dropped, bool droppedSelf, bool unused, bool unusedSelf, Timedelta queuedDuration, Timestamp timestamp)
            {
                lock (statsLock)
                {
                    statsTotalPoints += pointCount;
                    statsTotalPointSize += pointSize;
                    statsTotalPointclouds++;
                    statsAggregatePackets++;
                    if (dropped)
                    {
                        statsDrops++;
                        OutputDrop(DropReason.Full);
                    }
                    if (droppedSelf)
                    {
                        statsSelfDrops++;
                        OutputDrop(DropReason.Full, "self");
                    }
                    // No output queue: nobody listens, not a drop (cwi-dis/VR2Gather#457).
                    if (unused) statsUnused++;
                    if (unusedSelf) statsUnusedSelf++;
                    statsQueuedDuration += queuedDuration;
                    statsDownsampleDuration += downsampleDuration;
                    lastTimestamp = timestamp;
                    MaybeOutput();
                }
            }

            protected override void OutputAggregate()
            {
                OutputFields(
                    Rate("fps", statsTotalPointclouds),
                    Average("points_per_cloud", statsTotalPoints, statsTotalPointclouds, "F0"),
                    Average("avg_pointsize", statsTotalPointSize, statsTotalPointclouds, "G4"),
                    Rate("fps_dropped", statsDrops),
                    Rate("fps_dropped_self", statsSelfDrops),
                    Average("encoder_queue_ms", statsQueuedDuration, statsTotalPointclouds, "F0"),
                    Average("downsample_ms", statsDownsampleDuration, statsTotalPointclouds),
                    Field("pc_timestamp", lastTimestamp),
                    Field("aggregate_packets", statsAggregatePackets),
                    Field("n_pointclouds", statsTotalPointclouds),
                    Field("n_dropped", statsDrops),
                    Field("n_dropped_self", statsSelfDrops),
                    Field("n_unused", statsUnused),
                    Field("n_unused_self", statsUnusedSelf));
                if (statsDrops > 1 + 3 * RecordInterval && !warnedExcessiveDrops)
                {
                    // Once per reader: the condition tends to last, and the advice doesn't change (#58).
                    warnedExcessiveDrops = true;
                    double ok_fps = (statsTotalPointclouds - statsDrops) / RecordInterval;
                    Debug.LogWarning($"{name}: excessive dropped frames. Set LocalUser.PCSelfConfig.frameRate <= {ok_fps:F2}  in config.json.");
                }
                statsTotalPoints = 0;
                statsTotalPointclouds = 0;
                statsTotalPointSize = 0;
                statsDrops = 0;
                statsSelfDrops = 0;
                statsUnused = 0;
                statsUnusedSelf = 0;
                statsQueuedDuration = 0;
                statsDownsampleDuration = 0;
            }
        }

        protected Stats stats;
#endif
    }
}
