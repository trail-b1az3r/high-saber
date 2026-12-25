#include "hands.hpp"

#include <algorithm>
#include <cmath>
#include <numbers>

namespace AvatarExtender {
    // As HighSaber's replay viewer has them: how far a saber leans forward in the fist, how a hand is tilted on a handle without fingers to measure,
    // where the wrist is on it then, and where the middle of the handle is on a saber
    static constexpr float LEAN = .35f, TILT = .6f, GRIP = .07f;
    static constexpr Vec MIDDLE{0, 0, -.02f};

    Quat Facing(Vec forward, Vec up) {
        Vec const f = Unit(forward);
        if (Dot(f, f) < .5f) return {};
        Vec r = Cross(up, f);
        if (Length(r) < 1e-6f) r = Cross(std::abs(f.y) < .9f ? Vec{0, 1, 0} : Vec{0, 0, 1}, f);
        r = Unit(r);
        Vec const u = Cross(f, r);
        float const trace = r.x + u.y + f.z;
        if (trace > 0) { float const s = std::sqrt(trace + 1) * 2; return Unit(Quat{(u.z - f.y) / s, (f.x - r.z) / s, (r.y - u.x) / s, s / 4}); }
        if (r.x > u.y && r.x > f.z) { float const s = std::sqrt(1 + r.x - u.y - f.z) * 2; return Unit(Quat{s / 4, (u.x + r.y) / s, (f.x + r.z) / s, (u.z - f.y) / s}); }
        if (u.y > f.z) { float const s = std::sqrt(1 + u.y - r.x - f.z) * 2; return Unit(Quat{(u.x + r.y) / s, s / 4, (f.y + u.z) / s, (f.x - r.z) / s}); }
        float const s = std::sqrt(1 + f.z - r.x - u.y) * 2;
        return Unit(Quat{(f.x + r.z) / s, (f.y + u.z) / s, s / 4, (r.y - u.x) / s});
    }

    Quat Around(Vec axis, float angle) { float const s = std::sin(angle / 2); return {axis.x * s, axis.y * s, axis.z * s, std::cos(angle / 2)}; }

    std::vector<Pose> Standing(std::vector<Joint> const& joints) {
        std::vector<Pose> made(joints.size());
        for (size_t i = 0; i < joints.size(); i++) {
            auto const& j = joints[i];
            if (j.parent < 0) { made[i] = {}; continue; }
            auto const& up = made[j.parent];
            made[i] = {up.position + Rotate(up.rotation, j.position * up.scale), Unit(up.rotation * j.rotation), up.scale * j.scale};
        }
        return made;
    }

    Grip GripOf(std::vector<Pose> const& standing, Arm const& arm, float sign) {
        auto const& hand = standing[arm.hand];
        int const index = arm.fingers[3], little = arm.fingers[12] >= 0 ? arm.fingers[12] : arm.fingers[9];
        if (index >= 0 && little >= 0) {
            // The knuckles say how the hand lies: across them towards the thumb, from the wrist to them, and the palm
            Vec const i = standing[index].position, l = standing[little].position, wrist = hand.position;
            Vec const across = Unit(i - l), middle = (i + l) * .5f - wrist;
            Vec const along = Unit(middle - across * Dot(middle, across)), palm = Cross(along, across) * sign;
            float const wide = Length(i - l);
            if (wide > 1e-5f && Dot(along, along) > .5f) {
                // The handle lies in the hollow of the fist, below the knuckles and off the palm by about half a hand's width
                Vec const hollow = along * (Dot(middle, along) * .8f) + across * Dot(middle, across) + palm * (wide * .45f);
                Quat const turn = Unit(Facing({0, -std::cos(LEAN), std::sin(LEAN)}, {0, std::sin(LEAN), std::cos(LEAN)}) * Back(Facing(along, across)));
                return {MIDDLE, Rotate(turn, hollow), Unit(turn * hand.rotation)};
            }
        }
        // A fist around the handle: the thumb's side towards the blade, the palm inwards
        Vec const along = Unit(hand.position - standing[arm.lower].position), point{0, -std::cos(TILT), std::sin(TILT)}, thumb{0, std::sin(TILT), std::cos(TILT)};
        Quat const turn = Unit(Facing(point, thumb) * Back(Facing(along, {0, 0, 1})));
        return {Vec{sign * .015f, 0, 0} - point * GRIP, {}, Unit(turn * hand.rotation)};
    }

    std::vector<std::pair<int, Quat>> Fist(std::vector<Joint> const& joints, std::vector<Pose> const& standing, Arm const& arm, float sign) {
        auto at = [&](int k) -> Pose const* { return arm.fingers[k] >= 0 ? &standing[arm.fingers[k]] : nullptr; };
        auto const *index = at(3), *little = at(12) ? at(12) : at(9), *next = at(4);
        if (!index || !little || !next) return {};
        std::vector<Quat> world(standing.size());
        std::vector<bool> moved(standing.size());
        for (size_t i = 0; i < standing.size(); i++) world[i] = standing[i].rotation;
        Vec const along = Unit(next->position - index->position);
        Vec palm = Unit(Cross(little->position - index->position, along));
        if (sign < 0) palm = palm * -1;
        for (int finger = 0; finger < 5; finger++) {
            auto const *a = at(finger * 3), *b = at(finger * 3 + 1), *c = at(finger * 3 + 2);
            if (!a || !b) continue;
            Vec const first = Unit(b->position - a->position), last = c ? Unit(c->position - b->position) : first;
            // It holds something already
            if (Dot(first, last) < .8f) continue;
            if (finger == 0) {
                // The thumb goes across, over the other fingers
                Vec const side = Unit(Cross(along, palm));
                float const own = Dot(side, first) < 0 ? -1.f : 1.f;
                static constexpr float towards[3][3] = {{.85f, .4f, .15f}, {.95f, .3f, -.05f}, {.95f, .1f, -.25f}};
                for (int k = 0; k < 3; k++) {
                    int const i = arm.fingers[k];
                    if (i < 0) continue;
                    Vec const to = along * towards[k][0] + palm * towards[k][1] + side * (towards[k][2] * own);
                    world[i] = Unit(Between(k ? last : first, to) * standing[i].rotation);
                    moved[i] = true;
                }
                continue;
            }
            Vec const axis = Unit(Cross(first, palm));
            if (Dot(axis, axis) < .5f) continue;
            static constexpr float bend[3] = {.8f, 1.35f, 1};
            float all = 0;
            for (int k = 0; k < 3; k++) {
                int const i = arm.fingers[finger * 3 + k];
                if (i < 0) continue;
                all += bend[k];
                world[i] = Unit(Around(axis, all) * standing[i].rotation);
                moved[i] = true;
            }
        }
        std::vector<std::pair<int, Quat>> made;
        for (size_t i = 0; i < joints.size(); i++) if (moved[i] && joints[i].parent >= 0) made.emplace_back(int(i), Unit(Back(world[joints[i].parent]) * world[i]));
        return made;
    }

    std::pair<Vec, Vec> Reach(Vec from, float a, float b, Vec to, Vec way) {
        Vec const d = to - from;
        float const far = std::clamp(Length(d), std::abs(a - b) + 1e-4f, (a + b) * .9995f);
        Vec dir = Unit(d);
        if (Dot(dir, dir) < .5f) dir = {0, -1, 0};
        Vec side = Unit(way - dir * Dot(way, dir));
        if (Dot(side, side) < .5f) side = Unit(Cross(dir, std::abs(dir.y) < .9f ? Vec{0, 1, 0} : Vec{1, 0, 0}));
        float const c = std::clamp((a * a + far * far - b * b) / (2 * a * far), -1.f, 1.f);
        return {from + dir * (c * a) + side * (std::sqrt(1 - c * c) * a), from + dir * far};
    }

    Holding Hold(ArmRest const& rest, Grip const& grip, Quat root, float scale, Pose const& saber, Vec shoulder, float a, float b, Quat facing, float sign) {
        Holding made;
        made.wrist = saber.position + Rotate(saber.rotation, grip.middle - grip.reach * scale);
        made.hand = Unit(saber.rotation * grip.turn);
        // Elbows out, down and a little back, as the body faces. As made, an arm bends with its elbow back.
        Vec const way = Rotate(facing, Unit(Vec{sign * .8f, -1, -.3f})), restWay = Rotate(root, {0, 0, -1});
        auto const [elbow, end] = Reach(shoulder, a, b, made.wrist, way);
        made.elbow = elbow;
        made.upper = Unit(Facing(elbow - shoulder, way) * Back(Facing(Rotate(root, rest.upperWay), restWay)) * root * rest.upper);
        Quat const straight = Unit(Facing(end - elbow, way) * Back(Facing(Rotate(root, rest.lowerWay), restWay)) * root * rest.lower);
        made.axis = Unit(end - elbow);
        made.twist = TwistAround(Unit(made.hand * Back(straight * Back(rest.lower) * rest.hand)), made.axis);
        made.lower = Unit(Around(made.axis, made.twist * .5f) * straight);
        return made;
    }

    float TwistAround(Quat turn, Vec axis) {
        float angle = 2 * std::atan2(Dot({turn.x, turn.y, turn.z}, axis), turn.w);
        while (angle > std::numbers::pi_v<float>) angle -= 2 * std::numbers::pi_v<float>;
        while (angle < -std::numbers::pi_v<float>) angle += 2 * std::numbers::pi_v<float>;
        return angle;
    }

    Quat Upright(Quat q) {
        Vec look = Rotate(q, {0, 0, 1});
        look.y = 0;
        // Looking straight up or down: where the top of the head points says it
        if (Length(look) < .1f) { look = Rotate(q, {0, 1, 0}) * (Rotate(q, {0, 0, 1}).y > 0 ? -1.f : 1.f); look.y = 0; }
        return Length(look) < 1e-4f ? Quat{} : Facing(look, {0, 1, 0});
    }

    Pose Moved(Pose const& avatar, Pose const& camera, Pose const& head) {
        Quat const turn = Unit(Upright(head.rotation) * Back(Upright(camera.rotation)));
        return {head.position + Rotate(turn, avatar.position - camera.position), Unit(turn * avatar.rotation), avatar.scale};
    }
}
