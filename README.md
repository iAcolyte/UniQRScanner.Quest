# UniQRScanner.Quest

Camera2 frame source and scanner component for Quest 3 and 3S. Requires Unity 6000.3, Android ARM64 and UniQRScanner 0.1.0.

## Installation

In Unity Package Manager, choose **Install package from git URL** for each package. Install [UniQRScanner](https://github.com/iAcolyte/UniQRScanner) first, then UniQRScanner.Quest.

**1. UniQRScanner**

```text
https://github.com/iAcolyte/UniQRScanner.git
```

**2. UniQRScanner.Quest**

```text
https://github.com/iAcolyte/UniQRScanner.Quest.git
```

Keep both entries in `Packages/manifest.json`. For local checkouts, select each repository's root `package.json` from disk in the same order.

To pin a revision, append `#` followed by the full commit hash to the Git URL.

## Scan on Quest 3 or 3S

Add `QuestQrScanner` to an active GameObject. The package includes a Camera2 AAR with the headset camera permission. No Meta SDK or UI is required.

```csharp
using System.Threading;
using UniQRScanner;
using UniQRScanner.Quest;
using UnityEngine;

public static class Example {
    public static async Awaitable<QrScanResult> ReadOperation(QuestQrScanner scanner, CancellationToken token) {
        scanner.Configure(new QrLinkParser("example"));
        return await scanner.ScanAsync(QrScanRequest.DeepLink("operation"), token);
    }
}
```

Configure the parser once before scanning. The example accepts `example://v1/operation/123`. The route comparison is case sensitive. Parameters preserve order and duplicate keys. The caller validates permissions and decides what to do with the result. No URI is opened.

- `Any()` is the default. It returns the original text and also a parsed link when the configured scheme and version match.
- `Text()` preserves the original string including spaces and leading zeros, even for URLs. It skips parsing.
- `DeepLink(route, mismatchHint)` requires a parser. Both arguments are optional. A mismatch keeps scanning. The UI can display the request's custom hint when `Hint` is `Mismatch`. Multiple codes also keep the request open. Searching appears after ten seconds. There is no overall timeout.
- Call on the Unity main thread. Await each result once. Concurrent requests return `Busy`. An unsupported source or missing required parser returns `NotSupported`. Check for `PermissionDenied` and `Error` before using the payload.
- `Cancel()`, disabling the component and pausing the app return `Cancelled`. The permission dialog can pause the app temporarily. Token cancellation throws `OperationCanceledException` when processed on the next tick or during teardown.
- Enable `EnablePreview` before scanning for a temporary R8 texture. Bind `Preview` once available, flip Y and display the central half of each dimension as the aim area. Capture is 1280 × 960. The worker decodes the center 640 × 480 at up to 10 Hz. The texture belongs to the source and is released on completion.

## Editor checks

In a disposable Windows Unity 6000.3 project install both local packages. Copy `Native~/Tests/PackageSmoke.cs` to `Assets/Editor`. From the test project root run `python <repo>/Native~/Tests/fixtures.py` with the qrcode package installed. Run Unity with `-batchmode -nographics -quit -projectPath <test-project> -executeMethod PackageSmoke.Run` and check for `PackageSmoke PASS`. These checks use the Windows decoder and simulated frame source. Verify camera permission, backgrounding and device performance separately on Quest.

## Rebuild the camera plugin

The package includes `Runtime/Plugins/Android/UniQRCamera.aar`. To rebuild on Windows, install the Android SDK with platform 35 and the JDK through Unity Hub. From the repository root run

```powershell
$android = 'C:/Program Files/Unity/Hub/Editor/6000.3.16f1/Editor/Data/PlaybackEngines/AndroidPlayer'
./Native~/Build.ps1 -AndroidPlayer $android
```

## License

The original code in this repository is licensed under the [MIT License](LICENSE.md).

Copyright (c) 2026 Aleksandr Gorozhankin
