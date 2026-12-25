// Tests everything that doesn't need the game: physics_test [avatars...]. For each avatar it says what is set up, and swings it.
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>

#include "bundle.hpp"
#include "hands.hpp"
#include "physics.hpp"

using namespace AvatarExtender;
static int failed = 0;
#define CHECK(...) do { if (!(__VA_ARGS__)) { std::printf("FAILED line %d: %s\n", __LINE__, #__VA_ARGS__); failed++; } } while (0)

static Row Chain(int count, Vec step) {
    Row row{};
    row.rate = 60; row.damping = .1f; row.elasticity = .05f; row.stiffness = .1f;
    for (int i = 0; i < count; i++) row.bones.push_back({{}, i - 1, i ? step : Vec{}, {}, 1});
    return row;
}
/// Where the turns put the bones, worked out as the game does it
static std::vector<Vec> Placed(Swing const& swing, Pose holder) {
    auto const& bones = swing.Settings().bones;
    std::vector<Vec> at; std::vector<Quat> turn; std::vector<float> scale;
    for (size_t i = 0; i < bones.size(); i++) {
        int const p = bones[i].parent;
        Vec own = bones[i].position;
        for (auto const& [bone, place] : swing.Places()) if (bone == int(i)) own = place;
        Quat const q = p < 0 ? holder.rotation : turn[p]; float const s = p < 0 ? holder.scale : scale[p];
        at.push_back((p < 0 ? holder.position : at[p]) + Rotate(q, own * s)); turn.push_back(q * swing.Turns()[i]); scale.push_back(s * bones[i].scale);
    }
    return at;
}
static bool Fine(Vec v) { return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z); }


/// The arm of an avatar by the names that most rigs use, for tests: the game knows them from the avatar's skeleton instead
static Arm ArmByNames(std::vector<Joint> const& joints, char side) {
    auto low = [](std::string s) { for (auto& c : s) c = char(std::tolower(static_cast<unsigned char>(c))); return s; };
    auto find = [&](std::vector<std::string> const& words) {
        for (size_t i = 0; i < joints.size(); i++) {
            auto const n = low(joints[i].name);
            bool all = !n.ends_with("_end") && !n.ends_with("target");
            for (auto const& w : words) all = all && n.find(w) != std::string::npos;
            if (all) return int(i);
        }
        return -1;
    };
    std::string const s(1, side), word = side == 'l' ? "left " : "right ";
    Arm arm;
    arm.upper = find({word + "arm"}); arm.lower = find({word + "elbow"}); arm.hand = find({word + "wrist"});
    char const* fingers[] = {"thumb", "index", "middle", "ring", "little"};
    for (int f = 0; f < 5; f++) for (int k = 0; k < 3; k++) arm.fingers[f * 3 + k] = find({fingers[f], f ? std::to_string(k + 1) : std::to_string(k), "_" + s});
    return arm;
}

/// A right arm in a T-pose with a hand and five fingers: joints, and its arm
static std::pair<std::vector<Joint>, Arm> TPose() {
    std::vector<Joint> joints{{{}, "Root", -1, {}, {}, 1}};
    auto add = [&](char const* name, int parent, Vec at) { joints.push_back({{}, name, parent, at, {}, 1}); return int(joints.size()) - 1; };
    Arm arm;
    arm.upper = add("UpperArm", 0, {.2f, 1.4f, 0}); arm.lower = add("LowerArm", arm.upper, {.28f, 0, 0}); arm.hand = add("Hand", arm.lower, {.26f, 0, 0});
    // Thumb forward and a little down, the fingers out to the side, index in front
    int t = add("Thumb1", arm.hand, {.025f, -.01f, .03f}); arm.fingers[0] = t; t = add("Thumb2", t, {.02f, 0, .025f}); arm.fingers[1] = t; arm.fingers[2] = add("Thumb3", t, {.02f, 0, .02f});
    float const across[4] = {.03f, .01f, -.01f, -.03f};
    for (int f = 1; f < 5; f++) { int a = add("F1", arm.hand, {.09f, 0, across[f - 1]}); arm.fingers[f * 3] = a; a = add("F2", a, {.035f, 0, 0}); arm.fingers[f * 3 + 1] = a; arm.fingers[f * 3 + 2] = add("F3", a, {.025f, 0, 0}); }
    return {joints, arm};
}

int main(int count, char** given) {
    {
        // "hello hello hello hello" in LZ4
        uint8_t const packed[] = {0x6D, 'h', 'e', 'l', 'l', 'o', ' ', 6, 0, 0x00};
        auto const text = [&] { try { return UnpackLz4(packed, 9, 23); } catch (std::exception const&) { return std::vector<uint8_t>{}; } }();
        CHECK(text.size() == 23 && !std::memcmp(text.data(), "hello hello hello hello", 23));
        bool thrown = false;
        uint8_t const wrong[] = {0x0F, 9, 0, 1};
        try { UnpackLz4(wrong, 4, 30); } catch (std::exception const&) { thrown = true; }
        CHECK(thrown);
    }
    {
        Curve const line{{{0, 0, 1, 1}, {1, 1, 1, 1}}}, step{{{0, .2f, 0, INFINITY}, {1, 1, INFINITY, 0}}};
        CHECK(std::abs(line.At(.25f) - .25f) < 1e-5f && line.At(2) == 1 && Curve{}.At(.3f) == 1 && step.At(.9f) == .2f);
    }
    {
        // It lags behind, comes back to its own shape, and keeps its length
        Swing swing(Chain(6, {0, -.1f, 0}));
        Pose holder{{0, 2, 0}, {}, 1};
        swing.Reset(holder);
        float behind = 0;
        for (int i = 0; i < 30; i++) { holder.position.x += .02f; swing.Move(holder, {}, {}, 1 / 72.f); behind = std::max(behind, holder.position.x - swing.Points().back().x); auto const p = swing.Points(); for (int k = 1; k < 6; k++) CHECK(std::abs(Length(p[k] - p[k - 1]) - .1f) < 1e-4f); }
        CHECK(behind > .05f);
        for (int i = 0; i < 72 * 8; i++) swing.Move(holder, {}, {}, 1 / 72.f);
        CHECK(Length(swing.Points().back() - Vec{holder.position.x, 1.5f, 0}) < .005f);
        // Turns lead to the same places as the points
        holder.rotation = Unit(Quat{.2f, .5f, -.1f, .8f});
        for (int i = 0; i < 5; i++) swing.Move(holder, {}, {}, 1 / 72.f);
        auto const a = Placed(swing, holder), b = swing.Points();
        for (size_t i = 0; i < a.size(); i++) CHECK(Length(a[i] - b[i]) < 1e-3f);
        // Far away at once: no whip
        holder.position.z += 5;
        swing.Move(holder, {}, {}, 1 / 72.f);
        CHECK(Length(swing.Points().back() - Placed(swing, holder).back()) < 1e-3f && Length(swing.Points().back() - holder.position) < .51f);
    }
    {
        // About as far behind at every frame rate
        float at[3]; int n = 0;
        for (int rate : {72, 90, 120}) { Swing swing(Chain(5, {0, -.1f, 0})); Pose holder{{}, {}, 1}; swing.Reset(holder); for (int i = 0; i < rate; i++) { holder.position.x += 1.f / rate; swing.Move(holder, {}, {}, 1.f / rate); } at[n++] = holder.position.x - swing.Points().back().x; }
        std::printf("behind at 72, 90 and 120: %.4f %.4f %.4f\n", at[0], at[1], at[2]);
        CHECK(std::abs(at[0] - at[2]) < .15f * at[0] && std::abs(at[1] - at[2]) < .1f * at[0]);
    }
    {
        // Sideways bones hang under gravity, and stay out of a ball below them
        auto row = Chain(6, {.1f, 0, 0}); row.gravity = {0, -.01f, 0}; row.elasticity = 0; row.stiffness = 0; row.radius = .01f;
        Swing free(row); row.colliders = {0}; Swing held(row);
        std::vector<Collider> const kinds{{{}, false, 1, {}, false, .12f, 0, .12f}}; std::vector<Pose> const balls{{{.25f, -.2f, 0}, {}, 1}};
        Pose holder;
        free.Reset(holder); held.Reset(holder);
        for (int i = 0; i < 400; i++) { free.Move(holder, kinds, balls, 1 / 72.f); held.Move(holder, kinds, balls, 1 / 72.f); }
        CHECK(free.Points().back().y < -.45f);
        for (auto const& p : held.Points()) CHECK(Length(p - balls[0].position) > .115f);
    }
    {
        // Two bones on one: both end up where their points are
        Row row = Chain(2, {0, -.1f, 0}); row.bones.push_back({{}, 1, {.05f, -.1f, 0}, {}, 1}); row.bones.push_back({{}, 1, {-.05f, -.1f, 0}, {}, 1});
        Swing swing(row); Pose holder{{}, {}, 2}; swing.Reset(holder);
        for (int i = 0; i < 20; i++) { holder.position.z += .03f; swing.Move(holder, {}, {}, 1 / 72.f); }
        auto const a = Placed(swing, holder), b = swing.Points();
        CHECK(swing.Places().size() == 2);
        for (size_t i = 0; i < a.size(); i++) CHECK(Length(a[i] - b[i]) < 1e-3f);
    }
    {
        // A script on the whole skeleton: the body's own bones are left alone, and what hangs on them swings by itself
        Row row = Chain(4, {0, .1f, 0}); row.holder = {{0, "Armature"}};
        char const* names[] = {"Hips", "Spine", "Head", "Hair"};
        for (int i = 0; i < 4; i++) { row.bones[i].path = row.holder; for (int k = 0; k <= i; k++) row.bones[i].path.push_back({0, names[k]}); }
        row.bones.push_back({row.bones[3].path, 3, {0, -.1f, 0}, {}, 1}); row.bones[4].path.push_back({0, "Hair2"}); row.tips = {{4, {0, -.05f, 0}}};
        auto const parts = Apart(row, {0, 1, 2});
        CHECK(parts.size() == 1 && parts[0].bones.size() == 2 && parts[0].holder.back().name == "Head" && parts[0].bones[0].parent == -1 && parts[0].bones[1].parent == 0 && parts[0].tips.size() == 1 && parts[0].tips[0].bone == 1);
        CHECK(Apart(row, {}).size() == 1 && Apart(row, {}).at(0).bones.size() == 5 && Apart(row, {0, 1, 2, 3, 4}).empty());
    }
    {
        // Hands: a T-pose right hand holds a saber that points out of the thumb's side of its fist, and the fingers close round the handle
        auto [joints, arm] = TPose();
        auto const standing = Standing(joints);
        Grip const grip = GripOf(standing, arm, 1);
        // Put the saber where the hand is now: the hand doesn't move, the saber does
        Quat const saber = Unit(standing[arm.hand].rotation * Back(grip.turn));
        Vec const wrist = standing[arm.hand].position, at = wrist - Rotate(saber, grip.middle - grip.reach), middle = at + Rotate(saber, grip.middle), blade = Rotate(saber, {0, 0, 1});
        Vec const fromWrist = middle - wrist;
        CHECK(blade.z > .85f);                     // across the palm, out of the thumb's side
        CHECK(fromWrist.x > .04f && fromWrist.x < .12f); // below the knuckles, not at the wrist
        CHECK(fromWrist.y < -.01f && fromWrist.y > -.06f); // off the palm, which faces down
        auto const fist = Fist(joints, standing, arm, 1);
        CHECK(fist.size() == 15);
        // Where the fingertips go once closed: near the handle's line, not through it and not open
        auto bent = joints; for (auto const& [i, turn] : fist) bent[i].rotation = turn;
        auto const closed = Standing(bent);
        for (int f = 1; f < 5; f++) {
            Vec const tip = closed[arm.fingers[f * 3 + 2]].position + Rotate(closed[arm.fingers[f * 3 + 2]].rotation, {.02f, 0, 0}), off = tip - middle;
            float const fromAxis = Length(off - blade * Dot(off, blade));
            CHECK(fromAxis < .06f);
        }
        // An arm reaches a place it can, and keeps its lengths; one too far stays as long as it is
        auto [elbow, end] = Reach({0, 1.4f, 0}, .28f, .26f, {.3f, 1.2f, .25f}, {0, -1, -1});
        CHECK(Length(end - Vec{.3f, 1.2f, .25f}) < 1e-4f && std::abs(Length(elbow - Vec{0, 1.4f, 0}) - .28f) < 1e-4f && std::abs(Length(end - elbow) - .26f) < 1e-4f && elbow.y < 1.4f);
        auto [elbow2, end2] = Reach({0, 1.4f, 0}, .28f, .26f, {2, 1.4f, 0}, {0, -1, 0});
        CHECK(std::abs(Length(end2 - Vec{0, 1.4f, 0}) - .54f) < 1e-3f && Fine(elbow2));
        // Facing looks where it is told
        Quat const f = Facing({1, 0, 0}, {0, 1, 0});
        CHECK(Length(Rotate(f, {0, 0, 1}) - Vec{1, 0, 0}) < 1e-4f && Length(Rotate(f, {0, 1, 0}) - Vec{0, 1, 0}) < 1e-4f);
        CHECK(std::abs(TwistAround(Around({0, 0, 1}, .7f), {0, 0, 1}) - .7f) < 1e-4f);
        // In a replay: the avatar stands where the player was, turned as they were, and not where the camera is
        Pose const camera{{1, 1.6f, -2}, Around({0, 1, 0}, .5f), 1}, head{{0, 1.7f, 0}, Around({0, 1, 0}, -.3f), 1}, avatar{{1, 0, -2.1f}, Around({0, 1, 0}, .5f), 1};
        Pose const moved = Moved(avatar, camera, head);
        CHECK(Length(moved.position - Vec{-.1f * std::sin(-.8f), .1f, -.1f * std::cos(-.8f)}) < 1e-3f);
        CHECK(Length(Rotate(moved.rotation, {0, 0, 1}) - Rotate(head.rotation, {0, 0, 1})) < 1e-3f);
    }
    {
        // Breasts the maker didn't set up bounce: they lag behind, go past where they belong, and settle
        Physics physics;
        physics.joints = {{{}, "Root", -1, {}, {}, 1}, {{{0, "Chest"}}, "Chest", 0, {0, 1.3f, 0}, {}, 1}, {{{0, "Chest"}, {0, "Breast_L"}}, "Breast_L", 1, {-.06f, 0, .08f}, {}, 1}};
        CHECK(Jiggles("BreastUpper2_L") && Jiggles("Butt_R") && !Jiggles("Hips") && !Jiggles("Button") && !Jiggles("BreastUpper2_L_end"));
        AddJiggle(physics, 1);
        CHECK(physics.rows.size() == 1 && physics.rows[0].holder.back().name == "Chest" && physics.rows[0].tips.size() == 1);
        AddJiggle(physics, 1);
        CHECK(physics.rows.size() == 1);
        if (physics.rows.size() == 1) {
            Swing swing(physics.rows[0]);
            Pose holder{{0, 1.3f, 0}, {}, 1};
            swing.Reset(holder);
            Vec const rest = swing.Points().back();
            // Up quickly, then still
            for (int i = 0; i < 10; i++) { holder.position.y += .015f; swing.Move(holder, {}, {}, 1 / 72.f); }
            float low = 1e9f, high = -1e9f;
            int crossed = 0; float last = 0, lateLow = 1e9f, lateHigh = -1e9f;
            for (int i = 0; i < 300; i++) {
                swing.Move(holder, {}, {}, 1 / 72.f);
                float const off = swing.Points().back().y - (rest.y + .15f);
                low = std::min(low, off); high = std::max(high, off);
                if (i && (off > 0) != (last > 0)) crossed++;
                if (i >= 260) { lateLow = std::min(lateLow, off); lateHigh = std::max(lateHigh, off); }
                last = off;
            }
            CHECK(crossed >= 2);                  // it bounces
            CHECK(lateHigh - lateLow < .002f);    // and comes to rest, hanging a little lower than it was made
            CHECK(high - low > .01f && high - low < .2f);
        }
    }
    for (int i = 1; i < count; i++) try {
        auto const start = std::chrono::steady_clock::now();
        auto const physics = ReadPhysics(given[i]);
        double const took = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - start).count();
        size_t bones = 0; for (auto const& row : physics.rows) bones += row.bones.size();
        std::vector<Swing> swings(physics.rows.begin(), physics.rows.end());
        std::vector<Pose> const far(physics.colliders.size(), Pose{{100, 100, 100}, {}, 1});
        Pose holder{{0, 1.5f, 0}, {}, 1}; float most = 0;
        for (int f = 0; f < 1000; f++) {
            float const t = f / 72.f; Vec const before = holder.position;
            holder.position = {.3f * std::sin(t * 5), 1.5f + .1f * std::sin(t * 9), 0}; holder.rotation = Unit(Quat{.2f * std::sin(t * 3), .4f * std::sin(t * 4), 0, 1}); (void)before;
            for (auto& swing : swings) {
                swing.Move(holder, physics.colliders, far, 1 / 72.f);
                auto const a = Placed(swing, holder), b = swing.Points();
                for (size_t k = 0; k < a.size(); k++) { if (!Fine(a[k])) { CHECK(false); f = 1000; break; } most = std::max(most, Length(a[k] - b[k])); }
            }
        }
        {
            auto more = physics; AddJiggle(more, 1);
            std::printf("%s: %zu joints, %zu rows set up by the maker, %zu more for jiggling:", given[i], physics.joints.size(), physics.made, more.rows.size() - more.made);
            for (size_t r = more.made; r < more.rows.size(); r++) std::printf(" %s", more.rows[r].bones[0].path.back().name.c_str());
            std::puts("");
            auto const standing = Standing(physics.joints);
            for (char side : {'l', 'r'}) {
                Arm const arm = ArmByNames(physics.joints, side);
                if (arm.hand < 0 || arm.lower < 0) { std::printf("   %c: no arm found by its names\n", side); continue; }
                float const sign = side == 'l' ? -1 : 1;
                Grip const grip = GripOf(standing, arm, sign);
                Quat const saber = Unit(standing[arm.hand].rotation * Back(grip.turn));
                Vec const wrist = standing[arm.hand].position, middle = wrist - Rotate(saber, grip.middle - grip.reach) + Rotate(saber, grip.middle), blade = Rotate(saber, {0, 0, 1});
                int fingers = 0; for (int f : arm.fingers) fingers += f >= 0;
                auto const fist = Fist(physics.joints, standing, arm, sign);
                Vec const off = middle - wrist;
                std::printf("   %c hand: %d finger bones, %zu close, handle %.3f %.3f %.3f from the wrist, blade %.2f %.2f %.2f\n", side, fingers, fist.size(), off.x, off.y, off.z, blade.x, blade.y, blade.z);
                float const hand = Length(standing[arm.fingers[3]].position - wrist);
                CHECK(fingers == 15 && fist.size() >= 12 && Length(off) > hand * .3f && Length(off) < hand * 1.2f && Fine(blade));
                // Holding a saber in front of the chest, pointing forward and up: the arm gets there with its own lengths, the elbow out and down
                ArmRest const rest{standing[arm.upper].rotation, standing[arm.lower].rotation, standing[arm.hand].rotation, standing[arm.lower].position - standing[arm.upper].position, standing[arm.hand].position - standing[arm.lower].position};
                Vec const shoulder = standing[arm.upper].position;
                float const a = Length(rest.upperWay), b = Length(rest.lowerWay);
                Pose const front{shoulder + Vec{-sign * .25f, -.35f, .9f} * (a + b), Unit(Around({1, 0, 0}, -.6f) * Around({0, 0, 1}, sign * .3f)), 1};
                auto const holding = Hold(rest, grip, {}, 1, front, shoulder, a, b, {}, sign);
                Vec const elbow = shoulder + Rotate(holding.upper * Back(rest.upper), rest.upperWay), wristAt = elbow + Rotate(holding.lower * Back(rest.lower), rest.lowerWay);
                std::printf("   %c arm: elbow off by %.4f, wrist off by %.4f of %.2f, elbow %.2f %.2f %.2f from the shoulder, forearm twisted %.0f degrees\n", side, Length(elbow - holding.elbow), Length(wristAt - holding.wrist), a + b, (elbow - shoulder).x, (elbow - shoulder).y, (elbow - shoulder).z, holding.twist * 57.3f);
                CHECK(Length(elbow - holding.elbow) < (a + b) * 1e-3f && Length(wristAt - holding.wrist) < (a + b) * 1e-3f);
                CHECK((elbow - shoulder).y < 0 && (elbow - shoulder).x * sign > 0);
                // The handle's middle is in the closed hand: near the fist's middle, not at the wrist
                Vec const handle = front.position + Rotate(front.rotation, grip.middle);
                CHECK(Length(handle - holding.wrist) > hand * .3f && Length(handle - holding.wrist) < hand * 1.2f);
            }
        }
        std::printf("%s: root \"%s\", %zu rows, %zu bones, %zu colliders, read in %.0f ms, bones and points differ by up to %.4f\n", given[i], physics.root.c_str(), physics.rows.size(), bones, physics.colliders.size(), took, most);
        if (!physics.rows.empty()) { auto const& r = physics.rows[0]; std::printf("   first: holder %s, bone %s, damping %.2f, elasticity %.2f, stiffness %.2f, inert %.2f, gravity %.4f, %zu colliders\n", r.holder.empty() ? "-" : r.holder.back().name.c_str(), r.bones[0].path.back().name.c_str(), r.damping, r.elasticity, r.stiffness, r.inert, r.gravity.y, r.colliders.size()); }
    } catch (std::exception const& error) { std::printf("%s: %s\n", given[i], error.what()); }
    std::puts(failed ? "Some checks failed" : "All checks passed");
    return failed ? 1 : 0;
}
