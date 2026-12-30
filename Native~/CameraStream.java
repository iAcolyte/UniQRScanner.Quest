package com.iacolyte.uniqrscanner.quest;

import android.content.Context;
import android.graphics.ImageFormat;
import android.hardware.camera2.*;
import android.hardware.camera2.params.StreamConfigurationMap;
import android.media.Image;
import android.media.ImageReader;
import android.os.Handler;
import android.os.HandlerThread;
import android.util.Log;
import android.util.Size;
import android.view.Surface;
import java.nio.ByteBuffer;
import java.util.Collections;
import java.util.concurrent.atomic.AtomicInteger;

public final class CameraStream {
    private static final String TAG = "UniQRCamera";
    private static final int W = 1280, H = 960;
    private static final int EMPTY = 0, WRITING = 1, READY = 2, READING = 3;
    private final ByteBuffer pixels = ByteBuffer.allocateDirect(W * H);
    private final AtomicInteger slot = new AtomicInteger(EMPTY);
    private final HandlerThread thread = new HandlerThread("QuestY");
    private Handler handler;
    private CameraDevice device;
    private CameraCaptureSession session;
    private ImageReader reader;
    private volatile int result;
    private boolean received, closed, opening;

    private Context contextForStereo;
    private int eye;
    private CameraStream right;
    private long timestamp, waitingSince;
    private boolean paired, mono;
    private int diagnostics;

    public ByteBuffer enableStereo() {
        right = new CameraStream();
        right.eye = 1;
        return right.buffer();
    }

    public ByteBuffer buffer() { return pixels; }

    public int acquire() {
        int left = lockFrame();
        if (left != 1 || right == null || mono) return left;
        int other = right.lockFrame();
        boolean discardLeft = false;
        if (other == 1) {
            long delta = timestamp - right.timestamp;
            if (diagnostics < 6) {
                diagnostics++;
                Log.i(TAG, "Stereo delta us=" + delta / 1000);
            }
            if (timestamp > 0 && right.timestamp > 0 && Math.abs(delta) <= 8000000L) {
                paired = true;
                waitingSince = 0;
                return 2;
            }
            discardLeft = delta < 0;
            right.slot.set(discardLeft ? READY : EMPTY);
        }
        long now = android.os.SystemClock.elapsedRealtime();
        if (waitingSince == 0) waitingSince = now;
        if (other < 0) {
            mono = true;
            right.stop();
            Log.w(TAG, "Using left camera only, right status=" + other);
            return 1;
        }
        if (now - waitingSince >= 350) {
            waitingSince = 0;
            return 1;
        }
        slot.set(discardLeft ? EMPTY : READY);
        return 0;
    }

    private int lockFrame() {
        int status = result;
        if (status != 0) return status;
        return slot.compareAndSet(READY, READING) ? 1 : 0;
    }

    public void release() {
        if (paired) right.release();
        paired = false;
        slot.set(EMPTY);
    }

    public void start(Context context) {
        contextForStereo = context;
        thread.start();
        handler = new Handler(thread.getLooper());
        handler.post(() -> open(context));
        handler.postDelayed(() -> { if (!received) finish(-2, "first frame timeout"); }, 10000);
    }

    public void stop() {
        if (handler != null) handler.post(() -> finish(-1, "stopped"));
    }

    private static int scalar(CameraCharacteristics cc, String name) {
        for (CameraCharacteristics.Key<?> key : cc.getKeys()) {
            if (!key.getName().equals("com.meta.extra_metadata." + name)) continue;
            Object val = cc.get(key);
            if (val instanceof byte[] && ((byte[])val).length > 0) return ((byte[])val)[0];
            if (val instanceof int[] && ((int[])val).length > 0) return ((int[])val)[0];
            if (val instanceof Number) return ((Number)val).intValue();
        }
        return -1;
    }

    public static float[] calibration(Context context, int eye) throws CameraAccessException {
        CameraManager manager = context.getSystemService(CameraManager.class);
        for (String id : manager.getCameraIdList()) {
            CameraCharacteristics cc = manager.getCameraCharacteristics(id);
            if (scalar(cc,"camera_source") != 0 || scalar(cc,"position") != eye) continue;
            float[] k = cc.get(CameraCharacteristics.LENS_INTRINSIC_CALIBRATION);
            float[] q = cc.get(CameraCharacteristics.LENS_POSE_ROTATION);
            float[] t = cc.get(CameraCharacteristics.LENS_POSE_TRANSLATION);
            android.graphics.Rect area = cc.get(CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE);
            if (k == null || q == null || t == null || area == null) continue;
            return new float[] { area.width(), area.height(), k[0], k[1], k[2], k[3],
                q[0], q[1], q[2], q[3], t[0], t[1], t[2] };
        }
        return new float[0];
    }

    private void open(Context context) {
        try {
            CameraManager manager = context.getSystemService(CameraManager.class);
            for (String id : manager.getCameraIdList()) {
                CameraCharacteristics cc = manager.getCameraCharacteristics(id);
                if (scalar(cc,"camera_source") != 0 || scalar(cc,"position") != eye) continue;
                StreamConfigurationMap map = cc.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP);
                Size[] sizes = map == null ? null : map.getOutputSizes(ImageFormat.YUV_420_888);
                if (sizes == null || !java.util.Arrays.asList(sizes).contains(new Size(W,H))) continue;
                Log.i(TAG, "open eye=" + eye + " id=" + id + " orientation=" + cc.get(CameraCharacteristics.SENSOR_ORIENTATION));
                reader = ImageReader.newInstance(W,H,ImageFormat.YUV_420_888,3);
                reader.setOnImageAvailableListener(this::frame, handler);
                manager.openCamera(id, callback, handler);
                opening = true;
                return;
            }
            finish(-3, "camera or size unavailable eye=" + eye);
        } catch (Exception e) { fail(e); }
    }

    private final CameraDevice.StateCallback callback = new CameraDevice.StateCallback() {
        public void onOpened(CameraDevice camera) {
            opening = false;
            if (closed) { camera.close(); return; }
            device = camera;
            try {
                Surface target = reader.getSurface();
                CaptureRequest.Builder request = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW);
                request.addTarget(target);
                camera.createCaptureSession(Collections.singletonList(target), new CameraCaptureSession.StateCallback() {
                    public void onConfigured(CameraCaptureSession s) {
                        if (closed) { s.close(); return; }
                        session = s;
                        try { s.setRepeatingRequest(request.build(), null, handler); }
                        catch (Exception e) { fail(e); }
                    }
                    public void onConfigureFailed(CameraCaptureSession s) {
                        s.close();
                        finish(-2, "configuration failed");
                    }
                }, handler);
            } catch (Exception e) { fail(e); }
        }
        public void onDisconnected(CameraDevice c) { c.close(); finish(-2, "disconnect"); }
        public void onError(CameraDevice c, int error) { c.close(); finish(error == ERROR_CAMERA_IN_USE || error == ERROR_MAX_CAMERAS_IN_USE ? -5 : -2, "camera error " + error); }
        public void onClosed(CameraDevice c) {
            Log.i(TAG, "camera closed");
            thread.quitSafely();
        }
    };

    private void frame(ImageReader input) {
        if (closed) return;
        try (Image image = input.acquireLatestImage()) {
            if (image == null) return;
            Image.Plane y = image.getPlanes()[0];
            if (y.getPixelStride() != 1 || image.getWidth() != W || image.getHeight() != H)
                throw new IllegalStateException("Unexpected plane layout");
            if (!received && right != null) {
                try { right.start(contextForStereo); }
                catch (RuntimeException e) {
                    Log.w(TAG, "Right camera unavailable", e);
                    right.finish(-2, "right startup failed");
                }
            }
            received = true;
            if (!slot.compareAndSet(EMPTY, WRITING) &&
                !((eye == 1 || right != null) && slot.compareAndSet(READY, WRITING))) return;
            Luma.copy(y.getBuffer(), y.getRowStride(), W, H, pixels);
            timestamp = image.getTimestamp();
            slot.set(READY);
        } catch (Exception e) { fail(e); }
    }

    private void fail(Exception e) {
        Log.e(TAG, "preview failed", e);
        if (e instanceof SecurityException) { finish(-4, "permission"); return; }
        if (e instanceof CameraAccessException) {
            int reason = ((CameraAccessException)e).getReason();
            if (reason == CameraAccessException.CAMERA_IN_USE || reason == CameraAccessException.MAX_CAMERAS_IN_USE) {
                finish(-5, "busy");
                return;
            }
        }
        finish(-2, "error");
    }

    private void finish(int code, String reason) {
        if (closed) return;
        closed = true;
        if (right != null) right.stop();
        result = code;
        if (session != null) session.close();
        if (device != null) device.close();
        if (reader != null) reader.close();
        if (code < -1) Log.w(TAG, reason);
        if (!opening && device == null) thread.quitSafely();
    }
}

