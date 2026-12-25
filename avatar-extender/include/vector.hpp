#pragma once
#include <cmath>

namespace AvatarExtender {
    struct Vec { float x = 0, y = 0, z = 0; };
    struct Quat { float x = 0, y = 0, z = 0, w = 1; };

    inline Vec operator+(Vec a, Vec b) { return {a.x + b.x, a.y + b.y, a.z + b.z}; }
    inline Vec operator-(Vec a, Vec b) { return {a.x - b.x, a.y - b.y, a.z - b.z}; }
    inline Vec operator*(Vec a, float k) { return {a.x * k, a.y * k, a.z * k}; }
    inline float Dot(Vec a, Vec b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
    inline Vec Cross(Vec a, Vec b) { return {a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x}; }
    inline float Length(Vec a) { return std::sqrt(Dot(a, a)); }
    inline Vec Unit(Vec a) { float const l = Length(a); return l > 1e-9f ? a * (1 / l) : Vec{}; }
    inline Vec Mix(Vec a, Vec b, float t) { return a + (b - a) * t; }

    inline Quat operator*(Quat a, Quat b) {
        return {a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y, a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x, a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w, a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z};
    }
    inline Quat Back(Quat q) { return {-q.x, -q.y, -q.z, q.w}; }
    inline Quat Unit(Quat q) {
        float const l = std::sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        return l > 1e-9f ? Quat{q.x / l, q.y / l, q.z / l, q.w / l} : Quat{};
    }
    inline Vec Rotate(Quat q, Vec v) { Vec const u{q.x, q.y, q.z}, t = Cross(u, v) * 2; return v + t * q.w + Cross(u, t); }
    inline Quat Mix(Quat a, Quat b, float t) {
        float const sign = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w < 0 ? -t : t, s = 1 - t;
        return Unit(Quat{a.x * s + b.x * sign, a.y * s + b.y * sign, a.z * s + b.z * sign, a.w * s + b.w * sign});
    }
    /// The shortest turn from one direction to another
    inline Quat Between(Vec a, Vec b) {
        Vec const u = Unit(a), v = Unit(b);
        float const w = 1 + Dot(u, v);
        if (Dot(u, u) < .5f || Dot(v, v) < .5f) return {};
        if (w < 1e-5f) { Vec const side = Unit(std::abs(u.x) < .9f ? Cross(u, {1, 0, 0}) : Cross(u, {0, 1, 0})); return {side.x, side.y, side.z, 0}; }
        Vec const c = Cross(u, v);
        return Unit(Quat{c.x, c.y, c.z, w});
    }
}
