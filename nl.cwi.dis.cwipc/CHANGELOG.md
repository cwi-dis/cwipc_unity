# Changelog

## [8.3.5] - 2026-12-14

- The view is also set after a scene change, not only after a reset view (#119)
- Still uses cwipc 8.3.1

## [8.3.4] - 2026-12-14

- Point cloud reset view: puts the participant back where they were, keeps the calibration across scenes, and a quick re-fit instead of the full reset view when the headset is put back on (#119)
- Windows players get the Orbbec SDK's `extensions` folder too, so they no longer crash on the first Orbbec point cloud (#118)
- Still uses cwipc 8.3.1

## [8.3.3] - 2026-12-13

- Completely reworked self-calibration of point clouds: the point cloud is fitted to the HMD automatically, and a calibration world guides the participant to a good capture position. `ViewAdjust`'s old point cloud alignment is deprecated (#108, #116)
- Statistics: no more false drops at the end of a session from prerecorded readers, and numbers no longer depend on the locale (#105, #98)
- Various minor bugs fixed (`PointCloudRenderer` draws on its GameObject's layer, `source.get_config()` no longer returns garbage)
- Still uses cwipc 8.3.1

## [8.3.2] - 2026-12-08

- Head detector: finds the head in the captured point cloud and writes it as stats records, with an indicator for checking it (#106)
- Still uses cwipc 8.3.1: from now on cwipc_unity can be a patch release ahead of cwipc, and the next cwipc release skips to the next free number

## [8.3.1] - 2026-12-03

- Supports cwipc 8.3.1 (Android native libraries updated), which fixes the hugely negative latencies with the Orbbec capturer (#99, cwi-dis/cwipc#392)
- Statistics: every component writes a final record when it stops, the default interval is final-only, and records no longer depend on the locale. Breaking for `Statistics` subclasses: they implement `OutputAggregate()`, and the constructor takes no interval (#89)
- More in the stats records: a record for every dropped frame (#102), encoded point cloud sizes (#96), threads that don't stop in time (#88), and `latency_max_ms` is the highest display age (#57); camera readers' `selfdrop_fps` is now `fps_dropped_self` (#97)

## [8.3.0] - 2026-11-20

- Supports cwipc 8.3.0; Android native libraries updated, and IL2CPP builds (Quest) work again (#64, #73)
- Statistics: compiled in by default (`VRT_WITHOUT_STATS` to leave them out), absolute output paths, and an error when configured too late (#59, #61, #68)
- URP is a first-class render pipeline, no longer experimental; projects without URP are supported and tested (#72, #55)
- Stopping pipelines and switching scenes no longer crash, hang, throw or leak (#58, #74, #79, #82, #84, #85)
- Errors are reported once and clearly: no doubled native errors, a disconnected camera gives one exception so fallbacks work, and the Networked source works again (#67, #81, #83)
- VR samples: teleporting works with the XRI 3 rig, and a scene switcher to move between the samples in the headset (#75, #78)
- The package declares its dependencies on the XR Interaction Toolkit and the Input System (#65)
- Various minor fixes (#61, #80, #86)

## [8.2.1] - 2026-11-11

- Fixed an intermittent native crash when a point cloud reader is stopped (#60)
- `ViewAdjust` writes stats records for HMD tracking lost/regained and for reset view started/done, with the view correction (cwi-dis/VR2Gather#392)
- `ViewAdjust` detects the headset being put on and taken off from the head device's tracking state; the `m_hmdTrackingAction` input action is replaced by a *Reset view when headset is put on* checkbox (cwi-dis/VR2Gather#393)

## [8.2.0] - 2026-07-13

- Experimental URP (Universal Render Pipeline) support, alongside the existing BIRP support (#40)

## [8.1.0] - 2026-03-27

- Require Unity 6000.3.
- Require XRI Toolkit 3.3.

## [8.0.0] - 2026-03-09

- Use native cwipc v8.0 package
- Rationalized the way cwipc native log messages are forwarded to Unity
- Rationalized the way cwipc configuration parameters can be set
- Allow overriding cwipc native loader path (enables native debugging)

## [7.7.6] - 2025-12-07

- Minor change in logging output to make debugging easier.

## [7.7.5] - 2025-11-21

- Updated for new cwipc release
- Fixed version number to be in line with cwipc again

## [7.6.13] - 2025-10-31

- Updated to Unity 2022.3.62
- Fixed view position fixing with point clouds (#51)

## [7.6.12] - 2025-07-03

- Underlying cwipc has some fixes (in v7.6.12) that were needed here.
- Various fixes needed by VR2Gather LiveTileSelector (#50)
- Minor fixes.

## [7.6.8] - 2025-07-01

- Allow tiled point clouds to be rendered at th same point size (#47)

## [7.6.7] - 2025-05-30

- Fixed off-by-one error for tile numbering (#44)

## [7.6.3] - 2025-02-21

- Fixed failure to run on Android (#42)

## [7.6.2] - 2025-02-17

- Closed some memory leaks, especially with uncompressed TCP transport (#41)

## [7.6.1] - 2025-01-21

- When building a Windows player including this package copy the cwipc DLLs into the player (#39)

## [7.6.0] - 2025-01-19

- New version of native cwipc package

## [7.5.7] - 2024-11-05

- Include Quest native libraries (from git lfs) in zip distribution (#37)

## [7.5.6] - 2024-10-30

- Compatible with Meta Quest (#21)
- Added point cloud streaming prefab and sample scene (#36)

## [7.5.5] - 2024-07-02

- Better exception messages when cwipc is not installed correctly (#35)
- Allow compressed point cloud streams to be used for prerecoded reader (#20)

## [7.5.4] - 2024-05-28

- Fixed PrerecordedPointCloudReader issue (#33)
- TCP protocol constructor signatures added (#32)

## [7.5.3] - 2024-04-23

- Removed WetRTC files that should not have been there and are unused.

## [7.5.1] - 2024-03-28

- First official release.
- Version numbers now match cwipc version numbering scheme.

## [0.21.0] - 2024-02-02

- More self-calibration fixes.
- Added get_centroid() method to cwipc.pointcloud.

## [0.20.0] - 2023-11-04

- Self-calibration fixes

## [0.19.0] - 2023-10-30

- Self-calibration fix for use without HMD 

## [0.18.0] - 2023-10-27

- Self-calibration (aligning HMD viewpoint to captured point cloud) improved 

## [0.17.0] - 2023-08-29

- Not being able to load capturers (for the generic capturer) isn't a fatal error.

## [0.16.0] - 2023-08-08

- Added support for cwipc_capturer (which uses whatever capturer is specified in cameraconfig.json)

## [0.15.0] - 2023-08-06

- Added support for reading pointclouds from a remote camera (using cwipc_forward on the camera machine)

## [0.14.0] - 2023-08-04

- Load native dynamic libraries from /opt/homebrew on Silicon Macs.

## [0.13.0] - 2023-07-27

-Native support for the Oculus Quest added.


## [0.12.0] - 2023-03-29

- ViewAdjust has moved from Samples/VR to Runtime and adjusts self-pointcloud-playback.
- Samples renamed.

## [0.11.0] - 2023-02-26

- Added cwipc\_playback prefab and PointCloudPlayback script to allow more control over prerecorded playback.
- Rendering point clouds on Mac should be improved.

## [0.10.0] - 2022-12-28

- Upped minimum Unity version to 2021.3. Turns out we are dependent on something too modern for 2019.3

## [0.9.11] - 2022-12-22

- FrameInfo renamed to FrameMetadata, contains prerecorded reader filenames, accessible from various places.

## [0.9.10] - 2022-12-21

- Allow switching PrerecordedPointCloudReader source by setting new value in dirName attribute

## [0.9.9] - 2022-12-13

- Fixed prerecorded reader, allow setting default pointsize (for ply files).

## [0.9.8] - 2022-12-12

- Changed Pointcloud material values of pointfactorsize and cutoff values to prevent pointcloud to disappear in the distance

## [0.9.7] - 2022-12-10

- Added methods to allow access to individual points in a cloud, and creating a cloud from a list of points. Plus example code.

## [0.9.6] - 2022-12-08

- Added support for mirroring Z (in stead of X) in renderer.
- Added support to adjust pointSizeFactor in renderer.

## [0.9.5] - 2022-12-08

- Added support for prerecorded pointcloud playback.

## [0.9.4] - 2022-11-30

- Added support for OpenXR.

## [0.9.3] - 2022-11-24

- Added kinect skeleton support

## [0.9.0] - 2022-11-23

- First public release