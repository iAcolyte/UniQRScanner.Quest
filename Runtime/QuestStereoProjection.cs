#nullable enable
using System;
using UnityEngine;

namespace UniQRScanner.Quest {
    public sealed class QuestStereoProjection {
        readonly Lens m_left, m_right;

        public QuestStereoProjection(float[] left, float[] right, int width, int height) {
            m_left = new Lens(left, width, height);
            m_right = new Lens(right, width, height);
        }

        readonly struct Lens {
            readonly Vector2 m_focal, m_center;
            readonly Quaternion m_inverse;
            readonly Vector3 m_origin;

            public Lens(float[] values, int width, int height) {
                if (values == null || values.Length != 13 || width <= 0 || height <= 0 ||
                    values[0] <= 0 || values[1] <= 0 || values[2] <= 0 || values[3] <= 0)
                    throw new ArgumentException("Missing camera calibration.");
                float scale = Mathf.Max(width / values[0], height / values[1]);
                m_focal = new Vector2(values[2], values[3]) * scale;
                m_center = new Vector2(width, height) * .5f +
                    new Vector2(values[4] - values[0] * .5f, values[5] - values[1] * .5f) * scale;
                m_inverse = new Quaternion(-values[6], -values[7], -values[8], values[9]).normalized;
                m_origin = new Vector3(values[10], values[11], values[12]);
            }

            public void Ray(int x, int y, out Vector2 start, out Vector2 slope) {
                var ray = m_inverse * new Vector3((x - m_center.x) / m_focal.x, (y - m_center.y) / m_focal.y, 1);
                slope = new Vector2(ray.x, ray.y) / -ray.z;
                start = new Vector2(m_origin.x, m_origin.y) + m_origin.z * slope;
            }
        }

        bool Point(int x, int y, int rx, int ry, out Vector3 point) {
            m_left.Ray(x, y, out var a, out var u);
            m_right.Ray(rx, ry, out var b, out var v);
            var delta = u - v;
            float depth = Vector2.Dot(b - a, delta) / delta.sqrMagnitude;
            var l = a + depth * u;
            var r = b + depth * v;
            point = new Vector3((l.x + r.x) * .5f, (l.y + r.y) * .5f, depth);
            return depth >= .15f && depth <= 6f && (l - r).sqrMagnitude <= .000036f * depth * depth;
        }

        public bool TryLocate(QrPosition l, QrPosition r, Pose head, out QrGeometry geometry) {
            geometry = default;
            if (!Point(l.X0, l.Y0, r.X0, r.Y0, out var a) || !Point(l.X1, l.Y1, r.X1, r.Y1, out var b) ||
                !Point(l.X2, l.Y2, r.X2, r.Y2, out var c) || !Point(l.X3, l.Y3, r.X3, r.Y3, out var d)) return false;
            var center = (a + b + c + d) * .25f;
            var across = ((b - a) + (c - d)) * .5f;
            var up = ((a - d) + (b - c)) * .5f;
            float width = across.magnitude, height = up.magnitude;
            float side = Mathf.Min(width, height);
            if (!(side > .001f && Mathf.Max(width, height) <= 1.4f * side) ||
                Mathf.Abs(Vector3.Dot(across, up)) > .35f * width * height ||
                (a + c - b - d).sqrMagnitude > .16f * side * side) return false;
            var forward = Vector3.Cross(across, up).normalized;
            if (!(Vector3.Dot(center, forward) > 0)) return false;
            var rotation = Quaternion.LookRotation(forward, up.normalized + Vector3.Cross(forward, across.normalized));
            var pose = new Pose(head.position + head.rotation * center, head.rotation * rotation);
            geometry = new QrGeometry(pose, new Vector2(width, height), head.position + head.rotation * a,
                head.position + head.rotation * b, head.position + head.rotation * c, head.position + head.rotation * d);
            return true;
        }
    }
}
