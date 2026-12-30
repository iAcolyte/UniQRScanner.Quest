#nullable enable
using System;
using System.Threading;
using UnityEngine;

namespace UniQRScanner.Quest {
    [DisallowMultipleComponent]
    public sealed class QuestQrScanner : MonoBehaviour, IQrTrackingScanner {
        QrLinkParser? m_links;
        bool m_tracking;
        QuestCameraSource m_camera = new QuestCameraSource();
        QrScanner? m_scanner;
        bool m_paused;

        public Texture2D? Preview => m_camera.Preview;
        public bool EnablePreview {
            get => m_camera.EnablePreview;
            set => m_camera.EnablePreview = value;
        }
        public bool IsScanning => m_scanner?.IsScanning ?? false;
        public QrScanHint Hint => m_scanner?.Hint ?? QrScanHint.None;
        public int Attempts => m_scanner?.Attempts ?? 0;
        public double MeanDecodeMs => m_scanner?.MeanDecodeMs ?? 0;

        public void Configure(QrLinkParser? links) {
            if (IsScanning) throw new InvalidOperationException("Cannot configure an active scan.");
            m_scanner?.Dispose();
            m_links = links;
            m_scanner = null;
        }

        public Awaitable<QrScanResult> ScanAsync(QrScanRequest request = default, CancellationToken cancellationToken = default) {
            return SelectScanner(false).ScanAsync(request, cancellationToken);
        }

        public Awaitable<QrScanResult> ScanAsync(QrScanRequest request, QrTrackingOptions options,
                Action<QrTrackingData> onTracking, CancellationToken cancellationToken = default) {
            return SelectScanner(true).ScanAsync(request, options, onTracking, cancellationToken);
        }

        QrScanner SelectScanner(bool tracking) {
            if (m_scanner == null || (!IsScanning && m_tracking != tracking)) {
                m_scanner?.Dispose();
                bool preview = EnablePreview;
                m_camera = tracking ? QuestCameraSource.ForTracking() : new QuestCameraSource();
                m_camera.EnablePreview = preview;
                m_tracking = tracking;
                m_scanner = new QrScanner(m_camera, m_links, 640, 480);
            }
            m_scanner.SetPaused(m_paused || !isActiveAndEnabled);
            return m_scanner;
        }

        public void Cancel() => m_scanner?.Cancel();

        void OnEnable() => Application.onBeforeRender += Tick;
        void Tick() => m_scanner?.Tick();

        void OnApplicationPause(bool paused) {
            m_paused = paused;
            m_scanner?.SetPaused(paused);
        }

        void OnDisable() {
            Application.onBeforeRender -= Tick;
            Cancel();
        }

        void OnDestroy() => m_scanner?.Dispose();
    }
}
