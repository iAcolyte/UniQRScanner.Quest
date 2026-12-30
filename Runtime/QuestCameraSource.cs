#nullable enable
using System;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
using Unity.Collections;
using UnityEngine.XR;
#endif

namespace UniQRScanner.Quest {
    public sealed class QuestCameraSource : IQrStereoSource {
        public int Width => 1280;
        public int Height => 960;
        public bool RequestingPermission { get; private set; }
        readonly byte[]? m_right;
        public bool HasStereoFrame { get; private set; }

        readonly bool m_tracking;
        public static QuestCameraSource ForTracking() => new QuestCameraSource(true);
        QuestCameraSource(bool tracking) : this(new byte[1280 * 960]) => m_tracking = tracking;
        public QuestCameraSource() { }

        int IQrStereoSource.RightWidth => Width;
        int IQrStereoSource.RightHeight => Height;
        byte[]? IQrStereoSource.RightFrame => m_tracking && HasStereoFrame ? m_right : null;

        public bool TryLocate(QrPosition left, QrPosition right, out QrGeometry geometry) {
            geometry = default;
#if UNITY_ANDROID && !UNITY_EDITOR
            return HasStereoFrame && m_projection != null && m_headPose is Pose pose &&
                m_projection.TryLocate(left, right, pose, out geometry);
#else
            return false;
#endif
        }

        public QuestCameraSource(byte[] rightLuminance) {
            if (rightLuminance == null || rightLuminance.Length != Width * Height)
                throw new ArgumentException("Expected a complete right luminance plane.", nameof(rightLuminance));
            m_right = rightLuminance;
        }

        public bool EnablePreview { get; set; }
        public Texture2D? Preview { get; private set; }
#if UNITY_ANDROID && !UNITY_EDITOR
        const string PermissionName = "horizonos.permission.HEADSET_CAMERA";
        static bool s_inUse;
        QuestStereoProjection? m_projection;
        InputDevice m_head;
        Pose? m_headPose;

        Pose? ReadPose() {
            if (!m_head.isValid) m_head = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            if (m_head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && !tracked) return null;
            if (!m_head.TryGetFeatureValue(CommonUsages.centerEyePosition, out var pos) &&
                !m_head.TryGetFeatureValue(CommonUsages.devicePosition, out pos)) return null;
            if (!m_head.TryGetFeatureValue(CommonUsages.centerEyeRotation, out var rot) &&
                !m_head.TryGetFeatureValue(CommonUsages.deviceRotation, out rot)) return null;
            return new Pose(pos, rot);
        }
        readonly jvalue[] m_args = Array.Empty<jvalue>();
        AndroidJavaObject? m_camera;
        AndroidJavaObject? m_buffer;
        AndroidJavaObject? m_rightBuffer;
        NativeArray<byte> m_rightPixels;
        NativeArray<byte> m_pixels;
        IntPtr m_instance, m_acquire, m_release;
        PermissionCallbacks? m_callbacks;
        bool m_owned;
        QrFrameState m_state;

        public void StartCapture() {
            if (m_owned) throw new InvalidOperationException("Capture already active.");
            if (s_inUse) { m_state = QrFrameState.Busy; return; }
            HasStereoFrame = false;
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
            if (m_right != null) {
                m_rightBuffer = m_camera.Call<AndroidJavaObject>("enableStereo");
                m_rightPixels = AndroidJNI.GetDirectByteBuffer(m_rightBuffer.GetRawObject());
                if (m_rightPixels.Length != m_right.Length) throw new InvalidOperationException("Unexpected right plane size.");
            }
            using var context = AndroidApplication.currentActivity.Call<AndroidJavaObject>("getApplicationContext");
            if (m_tracking) {
                try {
                    using var stream = new AndroidJavaClass("com.iacolyte.uniqrscanner.quest.CameraStream");
                    m_projection = new QuestStereoProjection(stream.CallStatic<float[]>("calibration", context, 0),
                        stream.CallStatic<float[]>("calibration", context, 1), Width, Height);
                } catch (Exception) {
                    m_projection = null;
                }
            }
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
                case 1: case 2: break;
                default: return QrFrameState.Error;
            }

            try {
                if (destination != null) {
                    if (m_tracking) m_headPose = ReadPose();
                    m_pixels.CopyTo(destination);
                    HasStereoFrame = state == 2;
                    if (HasStereoFrame) m_rightPixels.CopyTo(m_right!);
                }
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
                if (m_tracking && m_right != null) {
                    Array.Clear(m_right, 0, m_right.Length);
                    m_projection = null;
                    m_headPose = null;
                }
                m_rightPixels = default;
                m_rightBuffer?.Dispose();
                m_rightBuffer = null;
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
