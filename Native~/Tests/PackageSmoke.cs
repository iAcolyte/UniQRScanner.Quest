#nullable enable
using System;
using System.IO;
using System.Threading;
using UniQRScanner;
using UniQRScanner.Quest;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

public static class PackageSmoke {
    sealed class Camera : IQrFrameSource {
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

    public static void Run() {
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
