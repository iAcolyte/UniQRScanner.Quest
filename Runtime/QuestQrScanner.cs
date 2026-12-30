#nullable enable
using System;
using System.Threading;
using UnityEngine;

namespace UniQRScanner.Quest {
    [DisallowMultipleComponent]
    public sealed class QuestQrScanner : MonoBehaviour, IQrScanner {
        readonly QuestCameraSource m_camera = new QuestCameraSource();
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
            m_scanner = new QrScanner(m_camera, links, 640, 480);
        }

        public Awaitable<QrScanResult> ScanAsync(QrScanRequest request = default, CancellationToken cancellationToken = default) {
            if (m_scanner == null) Configure(null);
            m_scanner!.SetPaused(m_paused || !isActiveAndEnabled);
            return m_scanner.ScanAsync(request, cancellationToken);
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
