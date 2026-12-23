#include "core/curve.hpp"

#include <cmath>

namespace HighSaber::Curve {
    std::optional<Touch> Meet(std::array<float, 3> const& from, std::array<float, 3> const& along, float radius) {
        auto [x, y, z] = from;
        auto [dx, dy, dz] = along;
        if (radius < 1) {
            if (dz <= 1e-6f) return {};
            float times = -z / dz;
            if (times < 0) return {};
            return Touch{x + dx * times, y + dy * times, times};
        }
        // A cylinder around the point one radius in front of the screen. The player stands inside, so it is the far side that counts
        float ahead = z + radius, a = dx * dx + dz * dz, b = x * dx + ahead * dz, c = x * x + ahead * ahead - radius * radius, under = b * b - a * c;
        if (a < 1e-9f || under < 0) return {};
        float times = (-b + std::sqrt(under)) / a;
        if (times < 0) return {};
        return Touch{std::atan2(x + dx * times, ahead + dz * times) * radius, y + dy * times, times};
    }

    std::array<float, 3> Bend(float x, float y, float radius) {
        if (radius < 1) return {x, y, 0};
        return {std::sin(x / radius) * radius, y, std::cos(x / radius) * radius - radius};
    }
}
