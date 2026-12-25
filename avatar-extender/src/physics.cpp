#include "physics.hpp"

#include <algorithm>
#include <functional>
#include <map>
#include <optional>
#include <set>
#include <stdexcept>
#include <unordered_map>

#include "bundle.hpp"

namespace AvatarExtender {
    static float Clamp(float v) { return std::clamp(v, 0.f, 1.f); }
    static Vec ToVec(Value const& v) { return {v["x"].Real(), v["y"].Real(), v["z"].Real()}; }

    float Curve::At(float time) const {
        if (keys.empty()) return 1;
        if (time <= keys.front().time) return keys.front().value;
        for (size_t i = 1; i < keys.size(); i++) {
            auto const &a = keys[i - 1], &b = keys[i];
            if (time > b.time) continue;
            float const long_ = b.time - a.time;
            if (long_ <= 0) return b.value;
            // An endless slope is a step
            if (!std::isfinite(a.out) || !std::isfinite(b.in)) return a.value;
            float const t = (time - a.time) / long_, t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * a.value + (t3 - 2 * t2 + t) * long_ * a.out + (3 * t2 - 2 * t3) * b.value + (t3 - t2) * long_ * b.in;
        }
        return keys.back().value;
    }

    static Curve ToCurve(Value const& value) {
        Curve curve;
        for (auto const& key : value["m_Curve"].items) curve.keys.push_back({key["time"].Real(), key["value"].Real(), key["inSlope"].Real(), key["outSlope"].Real()});
        return curve;
    }

    Physics ReadPhysics(std::filesystem::path const& avatar) {
        enum { GameObject = 1, Transform = 4, MonoBehaviour = 114, MonoScript = 115, AssetBundle = 142 };
        auto const objects = ReadBundle(avatar, {GameObject, Transform, MonoBehaviour, MonoScript, AssetBundle});
        // References to other files are nothing here
        auto at = [&](Value const& reference, int kind) -> Value const* {
            auto const found = reference["m_FileID"].whole == 0 ? objects.find(reference["m_PathID"].whole) : objects.end();
            return found != objects.end() && found->second.kind == kind ? &found->second.value : nullptr;
        };
        struct Node { int64_t object = 0, parent = 0; std::vector<int64_t> children; Vec position; Quat rotation; float scale = 1; };
        std::map<int64_t, Node> nodes;
        std::unordered_map<int64_t, int64_t> places;
        for (auto const& [id, object] : objects) if (object.kind == Transform) {
            auto const& v = object.value;
            auto const& r = v["m_LocalRotation"];
            Node node{v["m_GameObject"]["m_PathID"].whole, v["m_Father"]["m_PathID"].whole, {}, ToVec(v["m_LocalPosition"]), Unit(Quat{r["x"].Real(), r["y"].Real(), r["z"].Real(), r["w"].Real(1)}), v["m_LocalScale"]["x"].Real(1)};
            for (auto const& child : v["m_Children"].items) node.children.push_back(child["m_PathID"].whole);
            places[node.object] = id;
            nodes.emplace(id, std::move(node));
        }
        auto name = [&](int64_t id) { auto const found = objects.find(nodes.at(id).object); return found == objects.end() ? std::string() : found->second.value["m_Name"].text; };

        Physics physics;
        int64_t top = 0;
        for (auto const& [id, object] : objects) if (object.kind == AssetBundle)
            for (auto const& entry : object.value["m_Container"].items) {
                // A pair: the path, and what is there
                if (entry.fields.size() != 2) continue;
                std::string path = entry.fields[0].second.text;
                std::transform(path.begin(), path.end(), path.begin(), [](unsigned char c) { return std::tolower(c); });
                auto const found = places.find(entry.fields[1].second["asset"]["m_PathID"].whole);
                if (path == "assets/_customavatar.prefab" && found != places.end()) top = found->second;
            }
        if (!top) throw std::runtime_error("the avatar isn't where it should be in the bundle");
        physics.root = name(top);

        auto way = [&](int64_t id) -> std::optional<Path> {
            Path path;
            for (; id != top; id = nodes.at(id).parent) {
                auto const parent = nodes.contains(id) ? nodes.find(nodes.at(id).parent) : nodes.end();
                if (parent == nodes.end() || path.size() > 200) return std::nullopt;
                auto const& all = parent->second.children;
                path.push_back({int(std::find(all.begin(), all.end(), id) - all.begin()), name(id)});
            }
            std::reverse(path.begin(), path.end());
            return path;
        };
        // Everything, parents first, for the hands and for bones nobody set up
        std::function<void(int64_t, int)> list = [&](int64_t id, int parent) {
            if (!nodes.contains(id) || physics.joints.size() > 20000) return;
            auto const& node = nodes.at(id);
            auto path = way(id);
            if (!path) return;
            int const here = int(physics.joints.size());
            physics.joints.push_back({std::move(*path), name(id), parent, parent < 0 ? Vec{} : node.position, parent < 0 ? Quat{} : node.rotation, parent < 0 ? 1.f : node.scale});
            for (int64_t const child : node.children) list(child, here);
        };
        list(top, -1);
        auto turned = [&](int64_t id) { Quat q; for (int deep = 0; nodes.contains(id) && deep < 200; id = nodes.at(id).parent, deep++) q = nodes.at(id).rotation * q; return Unit(q); };
        auto script = [&](Value const& v) { auto const* found = at(v["m_Script"], MonoScript); return found ? (*found)["m_ClassName"].text : std::string(); };

        std::unordered_map<int64_t, int> colliders;
        for (auto const& [id, object] : objects) {
            if (object.kind != MonoBehaviour || !object.value["m_Enabled"].whole) continue;
            auto const& v = object.value;
            std::string const kind = script(v);
            bool const plane = kind == "DynamicBonePlaneCollider";
            auto const place = places.find(v["m_GameObject"]["m_PathID"].whole);
            if ((!plane && kind != "DynamicBoneCollider") || place == places.end()) continue;
            auto path = way(place->second);
            if (!path) continue;
            colliders[id] = int(physics.colliders.size());
            float const radius = v["m_Radius"].Real();
            physics.colliders.push_back({std::move(*path), plane, int(v["m_Direction"].whole), ToVec(v["m_Center"]), v["m_Bound"].whole == 1, radius, v["m_Height"].Real(), v["m_Radius2"].Real() > 0 ? v["m_Radius2"].Real() : radius});
        }

        for (auto const& [id, object] : objects) {
            if (object.kind != MonoBehaviour || !object.value["m_Enabled"].whole || script(object.value) != "DynamicBone") continue;
            auto const& v = object.value;
            float const weight = Clamp(v["m_BlendWeight"].Real(1));
            auto const own = places.find(v["m_GameObject"]["m_PathID"].whole);
            if (weight <= 0 || own == places.end()) continue;
            std::set<int64_t> without;
            for (auto const& one : v["m_Exclusions"].items) without.insert(one["m_PathID"].whole);
            // Newer versions can have many in one script
            std::vector<int64_t> roots;
            auto take = [&](Value const& reference) { auto const root = reference["m_PathID"].whole; if (reference["m_FileID"].whole == 0 && nodes.contains(root) && std::find(roots.begin(), roots.end(), root) == roots.end()) roots.push_back(root); };
            take(v["m_Root"]);
            for (auto const& one : v["m_Roots"].items) take(one);
            float const longer = v["m_EndLength"].Real();
            Vec const end = ToVec(v["m_EndOffset"]);
            for (int64_t const root : roots) {
                // The avatar as a whole is moved by the player
                if (root == top) continue;
                auto holder = way(nodes.at(root).parent);
                if (!holder) continue;
                Row row;
                row.holder = std::move(*holder);
                std::function<void(int64_t, int)> add = [&](int64_t bone, int parent) {
                    if (without.contains(bone) || !nodes.contains(bone) || row.bones.size() > 2000) return;
                    auto const& node = nodes.at(bone);
                    int const here = int(row.bones.size());
                    row.bones.push_back({*way(bone), parent, node.position, node.rotation, node.scale});
                    for (int64_t const child : node.children) add(child, here);
                    // The last ones get a point beyond them, if the maker wants that
                    if (int(row.bones.size()) > here + 1) return;
                    if (longer > 0) row.tips.push_back({here, parent >= 0 ? Rotate(Back(node.rotation), node.position) * (longer / (std::abs(node.scale) > 1e-6f ? node.scale : 1)) : Vec{longer, 0, 0}});
                    else if (Length(end) > 1e-7f) row.tips.push_back({here, Rotate(Back(turned(bone)) * turned(own->second), end)});
                };
                add(root, -1);
                if (row.bones.size() + row.tips.size() < 2) continue;
                row.rate = v["m_UpdateRate"].Real(60) > 0 ? v["m_UpdateRate"].Real(60) : 60;
                row.damping = v["m_Damping"].Real(); row.dampings = ToCurve(v["m_DampingDistrib"]);
                row.elasticity = v["m_Elasticity"].Real(); row.elasticities = ToCurve(v["m_ElasticityDistrib"]);
                row.stiffness = v["m_Stiffness"].Real(); row.stiffnesses = ToCurve(v["m_StiffnessDistrib"]);
                // Half switched on is half as free
                row.stiffness = 1 - (1 - row.stiffness) * weight;
                row.inert = v["m_Inert"].Real(); row.inerts = ToCurve(v["m_InertDistrib"]);
                row.friction = v["m_Friction"].Real(); row.frictions = ToCurve(v["m_FrictionDistrib"]);
                row.radius = v["m_Radius"].Real(); row.radii = ToCurve(v["m_RadiusDistrib"]);
                row.gravity = ToVec(v["m_Gravity"]); row.force = ToVec(v["m_Force"]);
                row.freeze = int(v["m_FreezeAxis"].whole);
                for (auto const& one : v["m_Colliders"].items) if (auto const found = colliders.find(one["m_PathID"].whole); found != colliders.end()) row.colliders.push_back(found->second);
                physics.rows.push_back(std::move(row));
            }
        }
        physics.made = physics.rows.size();
        return physics;
    }

    bool Jiggles(std::string const& name) {
        std::string low = name;
        std::transform(low.begin(), low.end(), low.begin(), [](unsigned char c) { return std::tolower(c); });
        if (low.find("button") != std::string::npos || low.ends_with("_end") || low.ends_with(".end")) return false;
        for (char const* word : {"breast", "bust", "boob", "oppai", "chichi", "butt", "glute", "buttock"}) if (low.find(word) != std::string::npos) return true;
        return false;
    }

    void AddJiggle(Physics& physics, float strength) {
        strength = std::clamp(strength, 0.f, 2.f);
        if (strength <= 0) return;
        auto const& joints = physics.joints;
        auto same = [](Path const& a, Path const& b) { return a.size() == b.size() && std::equal(a.begin(), a.end(), b.begin(), [](Step const& x, Step const& y) { return x.name == y.name; }); };
        // What the maker set up already swings as they wanted
        std::vector<bool> taken(joints.size());
        for (size_t i = 0; i < joints.size(); i++) for (auto const& row : physics.rows) for (auto const& bone : row.bones) if (same(bone.path, joints[i].path)) taken[i] = true;
        std::vector<std::vector<int>> below(joints.size());
        for (size_t i = 1; i < joints.size(); i++) below[joints[i].parent].push_back(int(i));
        for (size_t i = 1; i < joints.size(); i++) {
            auto const& joint = joints[i];
            if (taken[i] || !Jiggles(joint.name) || (joint.parent > 0 && Jiggles(joints[joint.parent].name))) continue;
            Row row{};
            row.holder = joints[joint.parent].path;
            // The bone, and what hangs on it: often only its end
            std::function<void(int, int, int)> add = [&](int at, int parent, int deep) {
                int const here = int(row.bones.size());
                auto const& j = joints[at];
                row.bones.push_back({j.path, parent, j.position, j.rotation, j.scale});
                taken[at] = true;
                if (deep < 3) for (int child : below[at]) add(child, here, deep + 1);
                if (int(row.bones.size()) > here + 1) return;
                // Without a bone beyond it, a point as far out as the bone is long
                float const scale = std::abs(j.scale) > 1e-6f ? j.scale : 1;
                Vec const out = parent >= 0 ? Rotate(Back(j.rotation), j.position) * (1 / scale) : Vec{};
                row.tips.push_back({here, Length(out) > 1e-5f ? out : Vec{0, 0, .08f / scale}});
            };
            add(int(i), -1, 0);
            if (row.bones.size() + row.tips.size() < 2) continue;
            // A firm pull back with little damping: it overshoots and settles in a few quick bounces without going far. More strength is softer.
            row.rate = 60;
            row.damping = std::clamp(.15f - .03f * strength, .05f, .2f);
            row.elasticity = std::clamp(.16f - .04f * strength, .04f, .16f);
            row.stiffness = std::clamp(.84f - .12f * strength, .5f, .92f);
            row.inert = .15f;
            row.friction = 0;
            row.radius = 0;
            row.gravity = {0, -.0004f * strength, 0};
            row.freeze = 0;
            physics.rows.push_back(std::move(row));
        }
    }

    std::vector<Row> Apart(Row const& row, std::set<int> const& held) {
        if (held.empty()) return {row};
        std::vector<Row> all;
        // Bones come after the one they are on, so a part is known when its bones come
        std::vector<std::pair<int, int>> now(row.bones.size(), {-1, -1});
        for (int i = 0; i < int(row.bones.size()); i++) {
            if (held.contains(i)) continue;
            auto const& bone = row.bones[i];
            int part = bone.parent >= 0 ? now[bone.parent].first : -1;
            if (part < 0) {
                part = int(all.size());
                Row own = row;
                own.bones.clear(); own.tips.clear();
                if (bone.parent >= 0) own.holder = row.bones[bone.parent].path;
                all.push_back(std::move(own));
            }
            now[i] = {part, int(all[part].bones.size())};
            all[part].bones.push_back(bone);
            all[part].bones.back().parent = bone.parent >= 0 ? now[bone.parent].second : -1;
        }
        for (auto const& tip : row.tips) if (now[tip.bone].first >= 0) all[now[tip.bone].first].tips.push_back({now[tip.bone].second, tip.offset});
        std::erase_if(all, [](Row const& part) { return part.bones.size() + part.tips.size() < 2; });
        return all;
    }

    Swing::Swing(Row given) : row(std::move(given)) {
        size_t const count = row.bones.size();
        std::vector<float> far;
        float whole = 0;
        auto place = [&](int parent, int bone, Vec offset) {
            float scale = 1;
            for (int i = parent; i >= 0; i = row.bones[i].parent) scale *= row.bones[i].scale;
            float const length = parent < 0 ? 0 : far[parent] + Length(offset) * std::abs(scale);
            far.push_back(length);
            whole = std::max(whole, length);
            points.push_back(Point{.parent = parent, .bone = bone, .offset = offset});
        };
        for (size_t i = 0; i < count; i++) place(row.bones[i].parent, int(i), row.bones[i].position);
        for (auto const& tip : row.tips) place(tip.bone, -1, tip.offset);
        children.assign(count, 0); only.assign(count, -1); turns.resize(count); turned.resize(count);
        for (size_t i = 0; i < points.size(); i++) {
            auto& p = points[i];
            float const t = whole > 0 ? far[i] / whole : 0;
            p.damping = Clamp(row.damping * row.dampings.At(t)); p.elasticity = Clamp(row.elasticity * row.elasticities.At(t)); p.stiffness = Clamp(row.stiffness * row.stiffnesses.At(t));
            p.inert = Clamp(row.inert * row.inerts.At(t)); p.friction = Clamp(row.friction * row.frictions.At(t)); p.radius = std::max(0.f, row.radius * row.radii.At(t));
            if (p.parent >= 0) { children[p.parent]++; only[p.parent] = int(i); }
        }
    }

    std::vector<Vec> Swing::Points() const { std::vector<Vec> all; for (auto const& p : points) all.push_back(p.at); return all; }

    /// How each bone would be turned if nothing swung
    void Swing::Rest(Pose const& holder) {
        for (auto& p : points) {
            auto const* above = p.parent >= 0 ? &points[p.parent] : nullptr;
            p.turn = above ? above->turn : holder.rotation; p.scale = above ? above->scale : holder.scale;
            p.rest = Rotate(p.turn, p.offset * p.scale);
            if (p.bone >= 0) { p.turn = Unit(p.turn * row.bones[p.bone].rotation); p.scale *= row.bones[p.bone].scale; }
        }
    }

    void Swing::Reset(Pose const& holder) {
        Rest(holder);
        for (auto& p : points) { p.at = (p.parent >= 0 ? points[p.parent].at : holder.position) + p.rest; p.speed = {}; }
        // What gravity does to the shape the maker gave it is in that shape already. This is which way that was, seen from the holder
        pulled = Rotate(Back(holder.rotation), points.size() > 1 ? Unit(points[1].rest) : Vec{});
        last = holder; started = true;
        Turn(holder);
    }

    void Swing::Move(Pose const& holder, std::vector<Collider> const& kinds, std::vector<Pose> const& colliders, float seconds) {
        // After a jump to another place, or a long wait, it starts afresh
        if (!started || Length(holder.position - last.position) > 1.5f || seconds > .5f || std::abs(holder.scale - last.scale) > 1e-3f * std::abs(last.scale)) { Reset(holder); return; }
        if (seconds > 0) {
            int const steps = std::clamp(int(std::ceil(seconds * 70)), 1, 8);
            Vec const moved = (holder.position - last.position) * (1.f / steps);
            for (int i = 1; i <= steps; i++) {
                float const t = float(i) / steps;
                Step({Mix(last.position, holder.position, t), Mix(last.rotation, holder.rotation, t), holder.scale}, moved, kinds, colliders, seconds / steps * row.rate);
            }
            last = holder;
        }
        Turn(holder);
    }

    /// Keeps a point out of a collider, or in it. True when it touched.
    static bool Push(Vec& point, float radius, Collider const& kind, Pose const& pose) {
        Vec const axis = Rotate(pose.rotation, kind.direction == 0 ? Vec{1, 0, 0} : kind.direction == 1 ? Vec{0, 1, 0} : Vec{0, 0, 1}), center = pose.position + Rotate(pose.rotation, kind.center * pose.scale);
        if (kind.plane) {
            Vec const out = kind.inside ? axis * -1 : axis;
            float const above = Dot(point - center, out) - radius;
            if (above >= 0) return false;
            point = point - out * above;
            return true;
        }
        float const scale = std::abs(pose.scale), wide = kind.radius * scale, wide2 = kind.radius2 * scale, tall = kind.height * .5f * scale;
        // A bar with round ends, which may be thicker at one of them
        Vec const a = center + axis * std::max(0.f, tall - wide), b = center - axis * std::max(0.f, tall - wide2), line = b - a;
        float const square = Dot(line, line), t = square > 1e-12f ? Clamp(Dot(point - a, line) / square) : 0;
        float const thick = wide + (wide2 - wide) * t;
        Vec const near = a + line * t, off = point - near;
        float const far = Length(off), limit = kind.inside ? thick - radius : thick + radius;
        if (limit <= 0 || (kind.inside ? far <= limit : far >= limit)) return false;
        point = near + (far > 1e-7f ? off * (limit / far) : Rotate(Between({0, 1, 0}, axis), {limit, 0, 0}));
        return true;
    }

    /// share: how many of the updates the settings are meant for this step is
    void Swing::Step(Pose const& holder, Vec moved, std::vector<Collider> const& kinds, std::vector<Pose> const& colliders, float share) {
        Rest(holder);
        float const scale = std::abs(holder.scale);
        // Only the part of gravity that would bend it out of its own shape
        Vec const down = Unit(row.gravity), along = Rotate(holder.rotation, pulled);
        Vec const pull = (row.gravity - along * (std::max(0.f, Dot(down, along)) * Length(row.gravity)) + row.force) * scale;
        points[0].at = holder.position + points[0].rest;
        for (size_t i = 1; i < points.size(); i++) {
            auto& p = points[i];
            auto const& above = points[p.parent];
            float const length = Length(p.rest);
            Vec const old = p.at + moved * p.inert;
            p.at = old + p.speed * (std::pow(1 - p.damping, share) * share) + pull * (share * share);
            Vec const rest = above.at + p.rest;
            // Being pulled back adds speed too, as gravity does: hence the square
            p.at = Mix(p.at, rest, 1 - std::pow(1 - p.elasticity, share * share));
            // A stiff bone can only get so far from its own place
            if (p.stiffness > 0) { Vec const off = p.at - rest; float const far = Length(off), most = length * (1 - p.stiffness) * 2; if (far > most) p.at = rest + off * (most / far); }
            bool touched = false;
            for (int const one : row.colliders) touched |= Push(p.at, p.radius * scale, kinds[one], colliders[one]);
            if (row.freeze >= 1 && row.freeze <= 3) { Vec const axis = Rotate(above.turn, row.freeze == 1 ? Vec{1, 0, 0} : row.freeze == 2 ? Vec{0, 1, 0} : Vec{0, 0, 1}); p.at = p.at - axis * Dot(p.at - above.at, axis); }
            Vec const line = p.at - above.at;
            float const now = Length(line);
            p.at = now > 1e-7f ? above.at + line * (length / now) : rest;
            p.speed = (p.at - old) * ((touched ? 1 - p.friction : 1) / share);
        }
    }

    /// From where the points are to how the bones have to be turned
    void Swing::Turn(Pose const& holder) {
        places.clear();
        // Drawn from where the holder is now
        for (size_t i = 0; i < row.bones.size(); i++) {
            auto const& bone = row.bones[i];
            Quat const above = bone.parent >= 0 ? turned[bone.parent] : holder.rotation;
            turned[i] = Unit(above * bone.rotation);
            if (children[i] == 1) {
                auto const& next = points[only[i]];
                turned[i] = Unit(Between(Rotate(turned[i], next.offset * points[i].scale), next.at - points[i].at) * turned[i]);
            }
            turns[i] = Unit(Back(above) * turned[i]);
            // One bone can't point at several others, so these are moved
            if (bone.parent >= 0 && children[bone.parent] > 1 && std::abs(points[bone.parent].scale) > 1e-7f) places.emplace_back(int(i), Rotate(Back(above), points[i].at - points[bone.parent].at) * (1 / points[bone.parent].scale));
        }
    }
}
