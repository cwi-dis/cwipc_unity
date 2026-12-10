using System.Globalization;
using Unity.Collections;
using UnityEngine;

namespace Cwipc
{
    using Timestamp = System.Int64;

    /// <summary>
    /// Finds the head in a point cloud (#106). Pure computation on the points, independent of where they
    /// come from, so it can be tested with synthetic points.
    ///
    /// First version, for a point cloud with one person in view:
    /// - The top of the head is the highest height that has at least a few points above it, so a few
    ///   stray points don't set it.
    /// - The head slab is the points within slabDepth below the top. Its centroid is the detected head.
    /// - Confidence comes from the horizontal spread of the head slab (RMS distance to its centroid in X/Z):
    ///   a head gives a spread of under about 10 cm; a raised hand, a second person or an object in the
    ///   slab makes it larger.
    /// </summary>
    public static class HeadDetection
    {
        /// <summary>Voxel size (meters) the point cloud is reduced to before detection.</summary>
        public const float voxelSize = 0.01f;
        /// <summary>Depth of the head slab below the top of the head, in meters.</summary>
        public const float slabDepth = 0.2f;
        /// <summary>Height resolution for finding the top, in meters.</summary>
        public const float binSize = 0.01f;
        /// <summary>Minimum number of points above the top of the head that are ignored as noise.</summary>
        public const int minTopPoints = 10;
        /// <summary>Fraction of all points above the top of the head that is ignored as noise, if more than minTopPoints.</summary>
        public const float topPointsFraction = 0.0005f;
        /// <summary>Fewer points in the head slab means confidence 0.</summary>
        public const int minSlabPoints = 30;
        /// <summary>Slab spread (meters) up to which confidence is 1.</summary>
        public const float spreadFullConfidence = 0.12f;
        /// <summary>Slab spread (meters) from which confidence is 0.</summary>
        public const float spreadZeroConfidence = 0.25f;

        /// <summary>
        /// Detect the head in points given in cwipc coordinates (right-handed, Y up). The result is in
        /// Unity coordinates: X mirrored. Returns null for an empty point cloud.
        /// </summary>
        public static DetectedHead? Detect(NativeArray<cwipc.point> points, Timestamp timestamp)
        {
            int n = points.Length;
            if (n == 0) return null;
            //
            // Find the top: a histogram of heights, walked from the top down.
            //
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                float y = points[i].y;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            float bin = binSize;
            int nBins = (int)((maxY - minY) / bin) + 1;
            const int maxBins = 2000;
            if (nBins > maxBins)
            {
                // Very tall point cloud (outliers far away): coarser bins rather than a huge histogram.
                bin = (maxY - minY) / (maxBins - 1);
                nBins = maxBins;
            }
            int[] histogram = new int[nBins];
            for (int i = 0; i < n; i++)
            {
                int b = (int)((points[i].y - minY) / bin);
                if (b >= nBins) b = nBins - 1;
                histogram[b]++;
            }
            int ignoreAbove = Mathf.Max(minTopPoints, (int)(n * topPointsFraction));
            int cumulative = 0;
            int topBin = nBins - 1;
            for (; topBin > 0; topBin--)
            {
                cumulative += histogram[topBin];
                if (cumulative > ignoreAbove) break;
            }
            float topY = minY + (topBin + 1) * bin;
            if (topY > maxY) topY = maxY;
            //
            // The head slab: centroid and horizontal spread.
            //
            float slabBottom = topY - slabDepth;
            double sumX = 0, sumY = 0, sumZ = 0;
            int nSlab = 0;
            for (int i = 0; i < n; i++)
            {
                cwipc.point p = points[i];
                if (p.y < slabBottom || p.y > topY) continue;
                sumX += p.x;
                sumY += p.y;
                sumZ += p.z;
                nSlab++;
            }
            float confidence = 0;
            float spread = 0;
            Vector3 centroid = new Vector3(0, topY, 0);
            if (nSlab > 0)
            {
                centroid = new Vector3((float)(sumX / nSlab), (float)(sumY / nSlab), (float)(sumZ / nSlab));
                double sumSq = 0;
                for (int i = 0; i < n; i++)
                {
                    cwipc.point p = points[i];
                    if (p.y < slabBottom || p.y > topY) continue;
                    double dx = p.x - centroid.x;
                    double dz = p.z - centroid.z;
                    sumSq += dx * dx + dz * dz;
                }
                spread = (float)System.Math.Sqrt(sumSq / nSlab);
                if (nSlab >= minSlabPoints)
                {
                    confidence = 1 - Mathf.InverseLerp(spreadFullConfidence, spreadZeroConfidence, spread);
                }
            }
            Vector3 top = new Vector3(centroid.x, topY, centroid.z);
            // cwipc is right-handed, Unity left-handed: mirror X, like AsyncPointCloudReader.ComputePosition().
            top.x = -top.x;
            centroid.x = -centroid.x;
            return new DetectedHead
            {
                timestamp = timestamp,
                confidence = confidence,
                top = top,
                centroid = centroid,
                diagnostics = string.Format(CultureInfo.InvariantCulture,
                    "slab_spread={0:F3}, slab_points={1}, slab_fraction={2:F4}, total_points={3}",
                    spread, nSlab, (double)nSlab / n, n),
            };
        }

        /// <summary>
        /// Detect the head in a cwipc point cloud. Voxelizes it first (to voxelSize), so the point density
        /// is uniform in space: centroid and spread become properties of the surface, not of the cameras,
        /// and the point-count thresholds become area thresholds (decided in #106). Copies the points;
        /// doesn't free pc.
        ///
        /// octreeVoxelization selects the algorithm of cwipc_downsample(): false is a single VoxelGrid over
        /// the whole point cloud (about 30% faster for one person at 1 cm, measured in #106), true first
        /// splits the point cloud with an octree. The single VoxelGrid indexes all voxels of the bounding
        /// box, so a large capture can overflow it; use the octree for those.
        /// </summary>
        public static DetectedHead? Detect(cwipc.pointcloud pc, bool octreeVoxelization = false)
        {
            return WithVoxelizedPoints<DetectedHead>(pc, octreeVoxelization, (points, nOriginal) =>
            {
                DetectedHead? rv = Detect(points, pc.timestamp());
                if (rv == null) return null;
                DetectedHead h = rv.Value;
                h.diagnostics += string.Format(CultureInfo.InvariantCulture, ", original_points={0}", nOriginal);
                return h;
            });
        }

        /// <summary>
        /// Voxelize pc to voxelSize (see Detect()), copy the points and call detect on them with the
        /// number of points before voxelizing. Returns null for an empty point cloud. Doesn't free pc.
        /// Shared with BodyDetection (#113).
        /// </summary>
        internal static T? WithVoxelizedPoints<T>(cwipc.pointcloud pc, bool octreeVoxelization, System.Func<NativeArray<cwipc.point>, int, T?> detect) where T : struct
        {
            int nOriginal = pc.count();
            if (nOriginal == 0) return null;
            // Always, even if the reader voxelized already: cellsize() is also set on point clouds that
            // weren't voxelized, so it can't tell us. Voxelizing again is cheap.
            // A negative voxel size selects the single VoxelGrid in cwipc_downsample().
            cwipc.pointcloud voxelized = cwipc.downsample(pc, octreeVoxelization ? voxelSize : -voxelSize);
            cwipc.pointcloud work = voxelized ?? pc;
            NativeArray<cwipc.point> points = default;
            try
            {
                int n = work.count();
                if (n == 0) return null;
                points = new NativeArray<cwipc.point>(n, Allocator.Persistent);
                unsafe
                {
                    int nbytes = work.get_uncompressed_size();
                    System.IntPtr ptr = (System.IntPtr)Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafePtr(points);
                    int ret = work.copy_uncompressed(ptr, nbytes);
                    if (ret != n)
                    {
                        throw new CwipcException($"HeadDetection: copied {ret} points, expected {n}");
                    }
                }
                return detect(points, nOriginal);
            }
            finally
            {
                if (points.IsCreated) points.Dispose();
                voxelized?.free();
            }
        }
    }
}
