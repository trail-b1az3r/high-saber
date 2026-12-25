// Tests everything that doesn't need the game: physics_test [avatars...]. For each avatar it says what is set up, and swings it.
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>

#include "bundle.hpp"
#include "physics.hpp"

using namespace DynamicBones;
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
        std::printf("%s: root \"%s\", %zu rows, %zu bones, %zu colliders, read in %.0f ms, bones and points differ by up to %.4f\n", given[i], physics.root.c_str(), physics.rows.size(), bones, physics.colliders.size(), took, most);
        if (!physics.rows.empty()) { auto const& r = physics.rows[0]; std::printf("   first: holder %s, bone %s, damping %.2f, elasticity %.2f, stiffness %.2f, inert %.2f, gravity %.4f, %zu colliders\n", r.holder.empty() ? "-" : r.holder.back().name.c_str(), r.bones[0].path.back().name.c_str(), r.damping, r.elasticity, r.stiffness, r.inert, r.gravity.y, r.colliders.size()); }
    } catch (std::exception const& error) { std::printf("%s: %s\n", given[i], error.what()); }
    std::puts(failed ? "Some checks failed" : "All checks passed");
    return failed ? 1 : 0;
}
