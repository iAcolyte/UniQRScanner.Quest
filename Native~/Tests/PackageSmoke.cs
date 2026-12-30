#nullable enable
using System;
using System.IO;
using System.Threading;
using UniQRScanner;
using UniQRScanner.Quest;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

public static class PackageSmoke {
    sealed class Camera : IQrStereoSource {
        public int RightWidth => Width;
        public int RightHeight => Height;
        public byte[]? RightFrame { get; set; }
        public bool Located;
        public bool TryLocate(QrPosition left, QrPosition right, out QrGeometry geometry) {
            geometry = new QrGeometry(new Pose(Vector3.forward, Quaternion.identity), Vector2.one, default, default, default, default);
            return Located;
        }
        public int Width => 1280;
        public int Height => 960;
        public bool RequestingPermission { get; set; }
        public QrFrameState State;
        public byte[]? Frame;
        public bool Fail;
        public int Starts, Stops;
        public void StartCapture() {
            Starts++;
            if (Fail) throw new InvalidOperationException();
        }
        public QrFrameState Read(byte[]? destination) {
            if (destination != null && Frame != null) Frame.CopyTo(destination, 0);
            return State;
        }
        public void StopCapture() => Stops++;
    }

    static void Check(bool ok, string name) {
        if (!ok) throw new Exception(name);
    }

    static void Pump(QrScanner scanner, QrScanHint hint = QrScanHint.None) {
        var clock = Clock.StartNew();
        while (scanner.IsScanning && clock.ElapsedMilliseconds < 3000) {
            scanner.Tick();
            if (hint != QrScanHint.None && scanner.Hint == hint) return;
            Thread.Sleep(2);
        }
        Check(!scanner.IsScanning && hint == QrScanHint.None, "Waiting for " + hint);
    }

    static byte[] Frame(string name) => File.ReadAllBytes("QrFixtures/" + name + ".y");

    static void Cancelled(Awaitable<QrScanResult> pending) {
        try { pending.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { return; }
        throw new Exception("Expected token cancellation");
    }

    sealed class TestFilter : IJitterFilter {
        public int Resets, Samples;
        public void Reset() => Resets++;
        public void Apply(Pose raw, Vector2 size, double time, out Pose pose, out Vector2 extent) {
            Samples++;
            pose = new Pose(raw.position * 2, raw.rotation);
            extent = size * 3;
        }
    }

    static void CheckTracking() {
        var plane = Frame("plain");
        var camera = new Camera { Frame = plane, RightFrame = plane, Located = true, State = QrFrameState.Ready };
        using var scanner = new QrScanner(camera, new QrLinkParser("example"), 640, 480);
        int thread = Thread.CurrentThread.ManagedThreadId;
        int callbacks = 0;
        var options = new QrTrackingOptions { TargetFrameRate = 60, RecognitionDuration = .08f };
        var scan = scanner.ScanAsync(QrScanRequest.Text(), options, data => {
            Check(Thread.CurrentThread.ManagedThreadId == thread, "callback thread");
            if (++callbacks == 1) {
                Check(data.HasPose && data.Progress == 0, "pose before completion");
                camera.Located = false;
            }
        });
        Pump(scanner);
        var result = scan.GetAwaiter().GetResult();
        Check(result.Status == QrScanStatus.Success && result.HasPose && result.Size == Vector2.one &&
            callbacks >= 2 && camera.Stops == 1, "last pose and shutdown");
        options.RecognitionDuration = 0;
        camera.RightFrame = null;
        var noPose = scanner.ScanAsync(default, options, d => Check(d.State == QrTrackingState.Completed &&
            d.Progress == 1 && !d.HasPose, "missing pose"));
        Pump(scanner);
        var noPoseResult = noPose.GetAwaiter().GetResult();
        Check(noPoseResult.Status == QrScanStatus.Success && !noPoseResult.HasPose, "unpaired success");
        options.Mode = QrTrackingMode.Continuous;
        int count = 0;
        var tracking = scanner.ScanAsync(default, options, d => {
            Check(d.Progress == 1 && d.State == QrTrackingState.Tracking, "continuous");
            if (++count == 4) scanner.Cancel();
        });
        Pump(scanner);
        Check(tracking.GetAwaiter().GetResult().Status == QrScanStatus.Cancelled &&
            count == 4 && camera.Starts == camera.Stops, "continuous cancel");

        var filter = new TestFilter();
        options.Filter = filter;
        camera.Located = true;
        camera.RightFrame = plane;
        var badge = Frame("badge");
        int seen = 0;
        var filtered = scanner.ScanAsync(default, options, d => {
            Check(d.HasPose && d.Pose.position == Vector3.forward * 2 && d.Size == Vector2.one * 3 &&
                d.Progress == 1 && d.Position.HasValue, "filtered callback");
            if (++seen == 2) camera.Frame = camera.RightFrame = badge;
            if (seen == 4) scanner.Cancel();
        });
        options.Filter = null;
        Pump(scanner);
        Check(filtered.GetAwaiter().GetResult().Status == QrScanStatus.Cancelled &&
            filter.Resets == 2 && filter.Samples == 4, "filter snapshot and new payload");
        options.Filter = filter;
        options.Mode = QrTrackingMode.Single;
        var single = scanner.ScanAsync(default, options, d => Check(d.State == QrTrackingState.Completed, "complete"));
        Pump(scanner);
        var final = single.GetAwaiter().GetResult();
        Check(final.Status == QrScanStatus.Success && final.Pose.position == Vector3.forward * 2 &&
            final.Size == Vector2.one * 3 && filter.Resets == 3 && filter.Samples == 5, "filtered result and reuse");

        float[] Lens(float x) => new float[] { 1280, 960, 1000, 1000, 640, 480, 1, 0, 0, 0, x, 0, 0 };
        var stereo = new QuestStereoProjection(Lens(-.032f), Lens(.032f), 1280, 960);
        var head = new Pose(new Vector3(1, 2, 3), Quaternion.Euler(0, 30, 0));
        foreach (float yaw in new float[] { -30, 0, 30 }) {
            var rotation = Quaternion.Euler(15, yaw, 25);
            QrPosition Corners(float eye) {
                int[] pixels = new int[8];
                int index = 0;
                foreach (var corner in new[] { new Vector3(-1,1), new Vector3(1,1), new Vector3(1,-1), new Vector3(-1,-1) }) {
                    var v = rotation * corner * .07f + Vector3.forward * .55f;
                    pixels[index++] = Mathf.RoundToInt(640 + (v.x - eye) * 1000 / v.z);
                    pixels[index++] = Mathf.RoundToInt(480 - v.y * 1000 / v.z);
                }
                return System.Runtime.InteropServices.MemoryMarshal.Read<QrPosition>(
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()));
            }
            var left = Corners(-.032f);
            var right = Corners(.032f);
            Check(stereo.TryLocate(left, right, head, out var g), "stereo");
            Check(Vector3.Distance(g.Pose.position, head.position + head.rotation * Vector3.forward * .55f) < .005f &&
                Vector2.Distance(g.Size, Vector2.one * .14f) < .01f &&
                Quaternion.Angle(g.Pose.rotation, head.rotation * rotation) < 4 &&
                Vector3.Dot(g.Normal, head.position - g.Pose.position) > 0, "plane orientation");
            Check(!stereo.TryLocate(left, left, head, out _), "no disparity");
            if (yaw == 30) {
                for (int i = 0; i < 1000; i++) stereo.TryLocate(left, right, head, out _);
                var timer = new Clock();
                long start = GC.GetAllocatedBytesForCurrentThread();
                timer.Start();
                int valid = 0;
                for (int i = 0; i < 10000; i++) if (stereo.TryLocate(left, right, head, out _)) valid++;
                timer.Stop();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                Check(valid == 10000, "pose benchmark");
                Debug.Log($"Stereo pose 10000 elapsedMs={timer.Elapsed.TotalMilliseconds:F3} allocated={bytes}");
            }
        }
    }

    public static void Run() {
        CheckTracking();
        var parser = new QrLinkParser("example");
        const string url = "example://v1/operation/123";
        Check(parser.TryParse("example://v1/other/a%20b?k=1&k=2", out var link)
            && link!.Segments[0] == "a b" && link.Parameters[1].Value == "2", "parameters");
        foreach (var raw in new[] { "https://v1/foo", "example://v2/foo", "example://v1/", "example://v1/foo/%2F", "  000AbC  " }) {
            Check(parser.TryMatch(default, raw, out var r) && r.DeepLink == null && r.Text == raw, "fallback");
            Check(!parser.TryMatch(QrScanRequest.DeepLink(), raw, out _), "reject");
        }
        Check(!parser.TryMatch(QrScanRequest.DeepLink("auth"), url, out _), "route");
        using var editor = new QrScanner(new QuestCameraSource(), parser);
        var unsupported = editor.ScanAsync();
        editor.Tick();
        Check(unsupported.GetAwaiter().GetResult().Status == QrScanStatus.NotSupported, "editor");
        var source = new Camera();
        using var scanner = new QrScanner(source, parser, 640, 480);
        var first = scanner.ScanAsync();
        Check(scanner.ScanAsync().GetAwaiter().GetResult().Status == QrScanStatus.Busy && source.Starts == 1, "busy");
        scanner.Cancel();
        scanner.Cancel();
        Check(first.GetAwaiter().GetResult().Status == QrScanStatus.Cancelled && source.Stops == 1, "cancel");
        using var token = new CancellationTokenSource();
        var active = scanner.ScanAsync(default, token.Token);
        token.Cancel();
        scanner.Tick();
        Cancelled(active);
        Cancelled(scanner.ScanAsync(default, token.Token));
        Check(source.Starts == 2 && source.Stops == 2, "token");
        source.RequestingPermission = true;
        var pause = scanner.ScanAsync();
        scanner.SetPaused(true);
        Check(scanner.IsScanning, "permission dialog");
        scanner.SetPaused(false);
        source.RequestingPermission = false;
        scanner.SetPaused(true);
        Check(pause.GetAwaiter().GetResult().Status == QrScanStatus.Cancelled, "pause");
        scanner.SetPaused(false);
        foreach (var state in new[] { QrFrameState.PermissionDenied, QrFrameState.NotSupported, QrFrameState.Busy, QrFrameState.Error }) {
            source.State = state;
            var failure = scanner.ScanAsync();
            scanner.Tick();
            Check(failure.GetAwaiter().GetResult().Status.ToString() == state.ToString(), "state");
        }
        source.Fail = true;
        Check(scanner.ScanAsync().GetAwaiter().GetResult().Status == QrScanStatus.Error, "exception");
        source.Fail = false;
        source.State = QrFrameState.Ready;
        source.Frame = Frame("two");
        var scan = scanner.ScanAsync(QrScanRequest.DeepLink("operation"));
        Pump(scanner, QrScanHint.Multiple);
        source.Frame = Frame("badge");
        Pump(scanner, QrScanHint.Mismatch);
        source.Frame = Frame("plain");
        Pump(scanner);
        var match = scan.GetAwaiter().GetResult();
        Check(match.Text == url && match.DeepLink?.Route == "operation", "filtered");
        foreach (string name in new[] { "badge", "unicode", "plain" }) {
            source.Frame = Frame(name);
            var pending = scanner.ScanAsync(QrScanRequest.Text());
            Pump(scanner);
            var result = pending.GetAwaiter().GetResult();
            Check(result.DeepLink == null && result.Text == (name == "badge" ? "  000AbC-123  " : name == "unicode" ? "Привет, мир!" : url), name);
        }
        double decode = 0;
        for (int i = 0; i < 20; i++) {
            var repeat = scanner.ScanAsync();
            Pump(scanner);
            Check(repeat.GetAwaiter().GetResult().DeepLink?.Raw == url && scanner.Attempts == 1, "repeat");
            decode += scanner.MeanDecodeMs;
            var abort = scanner.ScanAsync();
            scanner.Tick();
            scanner.Cancel();
            Check(abort.GetAwaiter().GetResult().Status == QrScanStatus.Cancelled, "active cancel");
        }
        source.State = QrFrameState.Pending;
        var wait = scanner.ScanAsync();
        for (int i = 0; i < 1000; i++) scanner.Tick();
        var timer = Clock.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) scanner.Tick();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        timer.Stop();
        scanner.Dispose();
        Check(wait.GetAwaiter().GetResult().Status == QrScanStatus.Cancelled && source.Stops == source.Starts, "release");
        Debug.Log($"PackageSmoke PASS sessions={source.Starts} decodeMs={decode / 20:F3} pendingTicksMs={timer.Elapsed.TotalMilliseconds:F3} allocated={allocated}");
    }
}
