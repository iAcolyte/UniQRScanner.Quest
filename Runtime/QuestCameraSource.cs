#nullable enable
using System;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
using Unity.Collections;
#endif

namespace UniQRScanner.Quest {
    public sealed class QuestCameraSource : IQrFrameSource {
        public int Width => 1280;
        public int Height => 960;
        public bool RequestingPermission { get; private set; }
        public bool EnablePreview { get; set; }
        public Texture2D? Preview { get; private set; }
#if UNITY_ANDROID && !UNITY_EDITOR
        const string PermissionName = "horizonos.permission.HEADSET_CAMERA";
        static bool s_inUse;
        readonly jvalue[] m_args = Array.Empty<jvalue>();
        AndroidJavaObject? m_camera;
        AndroidJavaObject? m_buffer;
        NativeArray<byte> m_pixels;
        IntPtr m_instance, m_acquire, m_release;
        PermissionCallbacks? m_callbacks;
        bool m_owned;
        QrFrameState m_state;

        public void StartCapture() {
            if (m_owned) throw new InvalidOperationException("Capture already active.");
            if (s_inUse) { m_state = QrFrameState.Busy; return; }
            s_inUse = m_owned = true;
            m_state = QrFrameState.Pending;
            if (Permission.HasUserAuthorizedPermission(PermissionName)) return;
            var callbacks = new PermissionCallbacks();
            m_callbacks = callbacks;
            RequestingPermission = true;
            callbacks.PermissionGranted += Granted;
            callbacks.PermissionDenied += Denied;
            callbacks.PermissionRequestDismissed += Denied;
            Permission.RequestUserPermission(PermissionName, callbacks);
        }

        void Granted(string permission) {
            if (permission == PermissionName) ClearCallbacks();
        }

        void Denied(string permission) {
            if (permission != PermissionName) return;
            m_state = QrFrameState.PermissionDenied;
            ClearCallbacks();
        }

        void ClearCallbacks() {
            RequestingPermission = false;
            if (m_callbacks == null) return;
            m_callbacks.PermissionGranted -= Granted;
            m_callbacks.PermissionDenied -= Denied;
            m_callbacks.PermissionRequestDismissed -= Denied;
            m_callbacks = null;
        }

        void Open() {
            m_camera = new AndroidJavaObject("com.iacolyte.uniqrscanner.quest.CameraStream");
            m_instance = m_camera.GetRawObject();
            m_acquire = AndroidJNI.GetMethodID(m_camera.GetRawClass(), "acquire", "()I");
            m_release = AndroidJNI.GetMethodID(m_camera.GetRawClass(), "release", "()V");
            m_buffer = m_camera.Call<AndroidJavaObject>("buffer");
            m_pixels = AndroidJNI.GetDirectByteBuffer(m_buffer.GetRawObject());
            if (m_pixels.Length != Width * Height) throw new InvalidOperationException("Unexpected plane size.");
            using var context = AndroidApplication.currentActivity.Call<AndroidJavaObject>("getApplicationContext");
            m_camera.Call("start", context);
        }

        public QrFrameState Read(byte[]? destination) {
            if (!m_owned || RequestingPermission || m_state != QrFrameState.Pending) return m_state;
            if (m_camera == null) Open();
            int state = AndroidJNI.CallIntMethod(m_instance, m_acquire, m_args);
            switch (state) {
                case 0: return QrFrameState.Pending;
                case -3: return QrFrameState.NotSupported;
                case -4: return QrFrameState.PermissionDenied;
                case -5: return QrFrameState.Busy;
                case 1: break;
                default: return QrFrameState.Error;
            }

            try {
                if (destination != null) m_pixels.CopyTo(destination);
                if (EnablePreview) {
                    if (Preview == null) Preview = new Texture2D(Width, Height, TextureFormat.R8, false, true);
                    Preview.LoadRawTextureData(m_pixels);
                }
            } finally {
                AndroidJNI.CallVoidMethod(m_instance, m_release, m_args);
            }
            if (EnablePreview) Preview!.Apply(false, false);
            return QrFrameState.Ready;
        }

        public void StopCapture() {
            if (!m_owned) return;
            ClearCallbacks();
            try {
                m_camera?.Call("stop");
            } finally {
                m_pixels = default;
                m_buffer?.Dispose();
                m_buffer = null;
                m_camera?.Dispose();
                m_camera = null;
                if (Preview != null) UnityEngine.Object.Destroy(Preview);
                Preview = null;
                m_owned = s_inUse = false;
            }
        }
#else
        public void StartCapture() { }
        public QrFrameState Read(byte[]? destination) => QrFrameState.NotSupported;
        public void StopCapture() { }
#endif
    }
}
