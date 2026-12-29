// The game's screens are bent around the player. Where a pointer meets one, as numbers alone. As quest/src/core/curve.cpp.
using System;

namespace HighSaber.PC.Server {
    public struct ScreenTouch { public float X, Y, Times; }

    public static class BentCurve {
        /// `from` and `along` as seen from the screen: its middle is 0, its right is x and what lies behind it is z. A radius under 1 is a flat one.
        public static ScreenTouch? Meet(float[] from, float[] along, float radius) {
            float x = from[0], y = from[1], z = from[2];
            float dx = along[0], dy = along[1], dz = along[2];
            if (radius < 1) {
                if (dz <= 1e-6f) return null;
                float flat = -z / dz;
                if (flat < 0) return null;
                return new ScreenTouch { X = x + dx * flat, Y = y + dy * flat, Times = flat };
            }
            // A cylinder around the point one radius in front of the screen. The player stands inside, so it is the far side that counts
            float ahead = z + radius, a = dx * dx + dz * dz, b = x * dx + ahead * dz, c = x * x + ahead * ahead - radius * radius, under = b * b - a * c;
            if (a < 1e-9f || under < 0) return null;
            float times = (-b + (float)Math.Sqrt(under)) / a;
            if (times < 0) return null;
            return new ScreenTouch { X = (float)Math.Atan2(x + dx * times, ahead + dz * times) * radius, Y = y + dy * times, Times = times };
        }

        /// How far to the right a place on the bent screen is when the screen is flat: Bend the other way round
        public static float Flat(float x, float z, float radius) => radius < 1 ? x : (float)Math.Atan2(x, z + radius) * radius;

        /// The same place in the room of the screen
        public static float[] Bend(float x, float y, float radius) {
            if (radius < 1) return new[] { x, y, 0 };
            return new[] { (float)Math.Sin(x / radius) * radius, y, (float)Math.Cos(x / radius) * radius - radius };
        }
    }
}
