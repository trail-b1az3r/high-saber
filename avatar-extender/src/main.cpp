// Finds the avatar the CustomAvatars mod shows and swings what its maker set up with Dynamic Bone, and what should jiggle.
// It also puts the avatar's hands on the sabers, closed around their handles, and in replays where the player was rather than where the camera is.
#include <algorithm>
#include <chrono>
#include <fstream>
#include <memory>
#include <mutex>
#include <optional>
#include <thread>
#include <unordered_map>

#include "GlobalNamespace/MainMenuViewController.hpp"
#include "GlobalNamespace/PlayerTransforms.hpp"
#include "GlobalNamespace/Saber.hpp"
#include "GlobalNamespace/SaberType.hpp"
#include "GlobalNamespace/VRController.hpp"
#include "System/Delegate.hpp"
#include "UnityEngine/XR/XRNode.hpp"
#include "UnityEngine/Application.hpp"
#include "UnityEngine/Camera.hpp"
#include "UnityEngine/Events/UnityAction.hpp"
#include "UnityEngine/Animator.hpp"
#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/HumanBodyBones.hpp"
#include "UnityEngine/MonoBehaviour.hpp"
#include "UnityEngine/Quaternion.hpp"
#include "UnityEngine/Time.hpp"
#include "UnityEngine/Transform.hpp"
#include "UnityEngine/Vector3.hpp"
#include "beatsaber-hook/shared/config/config-utils.hpp"
#include "beatsaber-hook/shared/utils/hooking.hpp"
#include "beatsaber-hook/shared/utils/il2cpp-functions.hpp"
#include "beatsaber-hook/shared/utils/logging.hpp"
#include "custom-types/shared/delegate.hpp"
#include "custom-types/shared/macros.hpp"
#include "custom-types/shared/register.hpp"
#include "hands.hpp"
#include "physics.hpp"
#include "scotland2/shared/modloader.h"

namespace fs = std::filesystem;
static constexpr auto logger = Paper::ConstLoggerContext(MOD_ID);
static modloader::ModInfo modInfo = {MOD_ID, VERSION, 0};

DECLARE_CLASS_CODEGEN(AvatarExtender, Mover, UnityEngine::MonoBehaviour) {
    DECLARE_INSTANCE_METHOD(void, Update);
    DECLARE_INSTANCE_METHOD(void, LateUpdate);
    DECLARE_DEFAULT_CTOR();
};
DEFINE_TYPE(AvatarExtender, Mover);

namespace AvatarExtender {
    using Held = SafePtrUnity<UnityEngine::Transform>;

    /// What the player chose in the mod's own folder, settings.txt. It is written with these when it isn't there.
    struct Settings {
        /// 1 as it comes, 0 for none, up to 2 for more
        float jiggle = 1;
        /// Hands on the sabers, closed around their handles
        bool hands = true;
        /// Arms made longer when they are short for the avatar's height, so that the hands get to the sabers
        bool longer = true;
        /// In replays, the avatar where the player was, and the replay's own figure hidden
        bool replays = true;
    };

    /// A human body: the bones that are put where the player is, and how
    struct Body {
        struct Side {
            Held upper, lower, hand;
            std::vector<Held> twists;
            std::vector<Quat> twistRest;
            std::vector<std::pair<Held, Quat>> fist;
            Grip grip;
            /// As the maker left them, in the avatar's own space
            ArmRest rest;
            /// Where the lower arm and the hand are in the bone above, as made, and how much longer the arm is
            Vec lowerAt, handAt;
            float longer = 1;
            bool ready = false;
        };
        Held head;
        Vec headScale{1, 1, 1};
        Side sides[2];
    };

    /// The avatar as it is in the game now
    struct Rig {
        struct Part { Swing swing; Held holder; std::vector<Held> bones; };
        Held root;
        std::vector<Part> parts;
        std::vector<Collider> kinds;
        std::vector<Held> colliders;
        std::optional<Body> body;
    };

    /// What was changed for one frame only and is put back before the other mod moves the avatar again
    struct Undo {
        Held root; UnityEngine::Vector3 at; UnityEngine::Quaternion turn; bool moved = false;
        Held head; UnityEngine::Vector3 scale; bool shown = false;
    };

    /// A file is read beside the game, which waits for nothing
    struct Reading { std::mutex lock; bool done = false; std::shared_ptr<Physics const> physics; };

    static std::unique_ptr<Rig> rig;
    static std::shared_ptr<Reading> reading;
    static Settings settings;
    static Undo undo;
    static SafePtrUnity<GlobalNamespace::PlayerTransforms> player;
    static SafePtrUnity<GlobalNamespace::Saber> sabers[2];
    /// The hands outside of songs, where the menu's pointers stick out of them as sabers do
    static SafePtrUnity<GlobalNamespace::VRController> controllers[2];
    static SafePtrUnity<UnityEngine::GameObject> replayFigure;
    static fs::path worn;
    static fs::file_time_type wornSince;
    static bool failed = false;
    static float wait = 0;

    static Vec From(UnityEngine::Vector3 v) { return {v.x, v.y, v.z}; }
    static Quat From(UnityEngine::Quaternion q) { return {q.x, q.y, q.z, q.w}; }
    static UnityEngine::Vector3 To(Vec v) { return {v.x, v.y, v.z}; }
    static UnityEngine::Quaternion To(Quat q) { q = Unit(q); return {q.x, q.y, q.z, q.w}; }
    static Pose PoseOf(Held& of) {
        auto const r = of->get_rotation();
        auto const s = of->get_lossyScale();
        return {From(of->get_position()), {r.x, r.y, r.z, r.w}, s.x};
    }

    /// The file of the avatar that is worn: the mod notes its name in settings.txt. Nothing when none is.
    static fs::path Worn() {
        static fs::path const folder = [] {
            fs::path own = fs::path(getDataDir(modInfo)).lexically_normal();
            if (!own.has_filename()) own = own.parent_path();
            return own.parent_path() / "CustomAvatars";
        }();
        std::ifstream settings(folder / "settings.txt");
        std::string line, name;
        while (std::getline(settings, line)) if (line.starts_with("avatar=")) name = line.substr(7);
        while (!name.empty() && (name.back() == '\r' || name.back() == ' ')) name.pop_back();
        if (name.empty() || name.find_first_of("/\\") != std::string::npos) return {};
        return folder / "Avatars" / name;
    }

    static Settings ReadSettings() {
        fs::path const file = fs::path(getDataDir(modInfo)) / "settings.txt";
        Settings made;
        std::ifstream in(file);
        if (!in) {
            std::error_code error;
            fs::create_directories(file.parent_path(), error);
            std::ofstream out(file);
            out << "# AvatarExtender. Changes count once the avatar is put on again, or the game starts again.\n"
                   "# How much breasts and bottoms jiggle when the avatar's maker didn't set them up: 0 for not at all, 1 as it comes, up to 2\n"
                   "jiggle=1\n"
                   "# Hands on the sabers, closed around their handles\n"
                   "hands=on\n"
                   "# Arms made longer when they are too short for the avatar's height to get to the sabers\n"
                   "longer=on\n"
                   "# In replays, the avatar where the player was instead of where the camera is, and the replay's own figure hidden\n"
                   "replays=on\n";
            return made;
        }
        std::string line;
        auto on = [](std::string value) { return !(value == "off" || value == "0" || value == "false" || value == "no"); };
        while (std::getline(in, line)) {
            while (!line.empty() && (line.back() == '\r' || line.back() == ' ')) line.pop_back();
            auto const is = line.find('=');
            if (line.empty() || line[0] == '#' || is == std::string::npos) continue;
            std::string const key = line.substr(0, is), value = line.substr(is + 1);
            if (key == "jiggle") { try { made.jiggle = std::clamp(std::stof(value), 0.f, 2.f); } catch (...) {} }
            else if (key == "hands") made.hands = on(value);
            else if (key == "longer") made.longer = on(value);
            else if (key == "replays") made.replays = on(value);
        }
        return made;
    }

    static void Read(fs::path const& file) {
        reading = std::make_shared<Reading>();
        settings = ReadSettings();
        std::thread([file, into = reading, jiggle = settings.jiggle] {
            std::shared_ptr<Physics const> physics;
            try {
                auto read = ReadPhysics(file);
                AddJiggle(read, jiggle);
                physics = std::make_shared<Physics const>(std::move(read));
                logger.info("{} has {} rows of bones, {} of them added to jiggle, and {} colliders", file.filename().string(), physics->rows.size(), physics->rows.size() - physics->made, physics->colliders.size());
            } catch (std::exception const& error) { logger.warn("{} can't be read: {}", file.filename().string(), error.what()); }
            std::scoped_lock hold(into->lock);
            into->physics = std::move(physics); into->done = true;
        }).detach();
    }

    /// Down from the topmost object. Each has to have the name it has in the file.
    static UnityEngine::Transform* Down(UnityEngine::Transform* from, Path const& path) {
        for (auto const& [index, name] : path) {
            UnityEngine::Transform* next = nullptr;
            int const count = from->get_childCount();
            if (index >= 0 && index < count) if (auto child = from->GetChild(index); child && child->get_name() == name) next = child.ptr();
            // Another mod may have put something in between
            for (int i = 0; !next && i < count; i++) if (auto child = from->GetChild(i); child && child->get_name() == name) next = child.ptr();
            if (!next) return nullptr;
            from = next;
        }
        return from;
    }

    /// The way from the topmost object to one, by names, as Joint paths have it
    static std::string KeyOf(Path const& path) { std::string key; for (auto const& step : path) { key += step.name; key += '/'; } return key; }
    static std::optional<std::string> KeyOf(UnityEngine::Transform* bone, UnityEngine::Transform* root) {
        std::vector<std::string> names;
        for (int deep = 0; bone && bone != root; deep++) { if (deep > 200) return std::nullopt; names.push_back(bone->get_name()); bone = bone->get_parent().unsafePtr(); }
        if (!bone) return std::nullopt;
        std::string key;
        for (auto at = names.rbegin(); at != names.rend(); at++) { key += *at; key += '/'; }
        return key;
    }

    static std::optional<Body> MakeBody(Physics const& physics, UnityEngine::Transform* root, UnityEngine::Animator* animator) {
        if (!animator || !animator->get_isHuman()) return std::nullopt;
        std::unordered_map<std::string, int> joints;
        for (size_t i = 0; i < physics.joints.size(); i++) joints.emplace(KeyOf(physics.joints[i].path), int(i));
        auto const standing = Standing(physics.joints);
        auto bone = [&](int which) -> std::pair<UnityEngine::Transform*, int> {
            auto found = animator->GetBoneTransform(UnityEngine::HumanBodyBones(which));
            if (!found) return {nullptr, -1};
            auto const key = KeyOf(found.ptr(), root);
            auto const joint = key ? joints.find(*key) : joints.end();
            return {found.ptr(), joint == joints.end() ? -1 : joint->second};
        };
        Body body;
        if (auto [head, joint] = bone(10); head) { body.head = head; float const own = joint >= 0 ? physics.joints[joint].scale : 1; body.headScale = {own, own, own}; }
        // The height of the eyes, for how long the arms should be: as high as the head's bone, over the lowest foot
        float feet = 1e9f, eyes = 0;
        if (auto [head, joint] = bone(10); joint >= 0) eyes = standing[joint].position.y;
        for (int foot : {5, 6}) if (auto [t, joint] = bone(foot); joint >= 0) feet = std::min(feet, standing[joint].position.y);
        if (feet < 1e8f) eyes -= feet;
        for (int k = 0; k < 2; k++) {
            // Unity's numbers for the bones of a human, the left side first
            int const upper = 13 + k, lower = 15 + k, hand = 17 + k, firstFinger = k ? 39 : 24;
            auto& side = body.sides[k];
            auto [u, ui] = bone(upper); auto [l, li] = bone(lower); auto [h, hi] = bone(hand);
            if (!u || !l || !h || ui < 0 || li < 0 || hi < 0 || physics.joints[hi].parent != li || physics.joints[li].parent != ui) { logger.warn("The avatar's {} arm can't be moved", k ? "right" : "left"); continue; }
            Arm arm;
            arm.upper = ui; arm.lower = li; arm.hand = hi;
            for (int f = 0; f < 15; f++) arm.fingers[f] = bone(firstFinger + f).second;
            float const sign = k ? 1.f : -1.f;
            side.upper = u; side.lower = l; side.hand = h;
            side.grip = GripOf(standing, arm, sign);
            side.rest = {standing[ui].rotation, standing[li].rotation, standing[hi].rotation, standing[li].position - standing[ui].position, standing[hi].position - standing[li].position};
            side.lowerAt = physics.joints[li].position; side.handAt = physics.joints[hi].position;
            float const reach = Length(side.rest.upperWay) + Length(side.rest.lowerWay);
            // As in HighSaber's replay viewer: from the shoulder to the wrist is about a third of the eyes' height
            if (reach > 1e-5f && eyes > 0) side.longer = std::clamp(.345f * eyes / reach, 1.f, 1.4f);
            for (auto const& [joint, turn] : Fist(physics.joints, standing, arm, sign)) {
                Held found;
                for (int f = 0; f < 15; f++) if (arm.fingers[f] == joint) found = bone(firstFinger + f).first;
                if (found) side.fist.emplace_back(std::move(found), turn);
            }
            // Bones that turn the forearm's skin on the way to the wrist
            for (int i = 0, count = l->get_childCount(); i < count; i++) {
                auto child = l->GetChild(i);
                if (!child || child.ptr() == h) continue;
                std::string name = child->get_name();
                std::transform(name.begin(), name.end(), name.begin(), [](unsigned char c) { return std::tolower(c); });
                if (name.find("twist") == std::string::npos && name.find("roll") == std::string::npos) continue;
                auto const key = KeyOf(child.ptr(), root);
                auto const joint = key ? joints.find(*key) : joints.end();
                if (joint == joints.end()) continue;
                side.twists.emplace_back(child.ptr());
                side.twistRest.push_back(physics.joints[joint->second].rotation);
            }
            side.ready = true;
            logger.info("{} hand: {} finger bones close, {} twist bones, arm {:.2f} times as long", k ? "Right" : "Left", side.fist.size(), side.twists.size(), side.longer);
        }
        if (!body.sides[0].ready && !body.sides[1].ready && !body.head) return std::nullopt;
        return body;
    }

    static std::unique_ptr<Rig> Find(Physics const& physics) {
        auto found = UnityEngine::GameObject::Find(physics.root + "(Clone)");
        if (!found) found = UnityEngine::GameObject::Find(physics.root);
        if (!found) return nullptr;
        auto* root = found->get_transform().ptr();
        // The body's own bones are moved by the other mod, and by Pose here
        std::set<int> body;
        auto animator = found->GetComponentInChildren<UnityEngine::Animator*>(true);
        if (animator && animator->get_isHuman())
            for (int i = 0; i < int(UnityEngine::HumanBodyBones::LastBone); i++) if (auto bone = animator->GetBoneTransform(UnityEngine::HumanBodyBones(i)); bone) body.insert(bone->GetInstanceID());
        auto made = std::make_unique<Rig>();
        made->root = root;
        if (auto made_ = MakeBody(physics, root, animator)) made->body.emplace(std::move(*made_));
        made->kinds = physics.colliders;
        for (auto const& collider : physics.colliders) { auto* place = Down(root, collider.path); made->colliders.emplace_back(place ? place : root); }
        size_t bones = 0;
        for (auto const& row : physics.rows) {
            std::set<int> held;
            for (size_t i = 0; i < row.bones.size(); i++) if (auto* bone = Down(root, row.bones[i].path); bone && body.contains(bone->GetInstanceID())) held.insert(int(i));
            for (auto& part : Apart(row, held)) {
                // Without the place it is at, a collider would push at the wrong one
                std::erase_if(part.colliders, [&](int one) { return !Down(root, physics.colliders[one].path); });
                auto* holder = Down(root, part.holder);
                std::vector<Held> all;
                for (auto const& bone : part.bones) if (auto* there = holder ? Down(root, bone.path) : nullptr) all.emplace_back(there);
                if (all.size() != part.bones.size()) { logger.warn("Not on this avatar: {}", part.bones[0].path.empty() ? "?" : part.bones[0].path.back().name); continue; }
                bones += all.size();
                made->parts.push_back({Swing(std::move(part)), Held(holder), std::move(all)});
            }
        }
        logger.info("Avatar found: {} rows and {} bones swing, {} bones belong to the body", made->parts.size(), bones, body.size());
        return made;
    }

    static void PutBack();
    static void Forget() { PutBack(); rig.reset(); }

    /// Once or twice a second: which avatar is worn, and is it there?
    static bool Look() {
        auto const file = Worn();
        std::error_code error;
        auto const since = file.empty() ? fs::file_time_type{} : fs::last_write_time(file, error);
        if (file != worn || since != wornSince) {
            worn = file; wornSince = since;
            Forget();
            reading.reset();
            if (!file.empty() && !error) Read(file);
        }
        if (rig && !rig->root) Forget();
        if (rig || !reading) return false;
        std::shared_ptr<Physics const> physics;
        { std::scoped_lock hold(reading->lock); if (!reading->done) return false; physics = reading->physics; }
        if (!physics) return false;
        rig = Find(*physics);
        return rig != nullptr;
    }

    /// Puts back what Pose changed for one frame, before the other mod moves the avatar again
    static void PutBack() {
        if (undo.moved && undo.root) undo.root->SetLocalPositionAndRotation(undo.at, undo.turn);
        if (undo.shown && undo.head) undo.head->set_localScale(undo.scale);
        undo.root = static_cast<UnityEngine::Transform*>(nullptr); undo.head = static_cast<UnityEngine::Transform*>(nullptr);
        undo.moved = undo.shown = false;
    }

    static Pose PoseOf(UnityEngine::Transform* of) {
        auto const s = of->get_lossyScale();
        return {From(of->get_position()), From(of->get_rotation()), s.x};
    }

    /// The things of the game that say where the player is: found again twice a second while they are missing
    static void LookAround() {
        if (!player) player = UnityEngine::Object::FindObjectOfType<GlobalNamespace::PlayerTransforms*>();
        if (!sabers[0] || !sabers[1]) for (auto saber : UnityEngine::Object::FindObjectsOfType<GlobalNamespace::Saber*>()) {
            if (!saber) continue;
            sabers[saber->get_saberType() == GlobalNamespace::SaberType::SaberA ? 0 : 1] = saber;
        }
        if (!controllers[0] || !controllers[1] || !controllers[0]->get_isActiveAndEnabled() || !controllers[1]->get_isActiveAndEnabled())
            for (auto controller : UnityEngine::Object::FindObjectsOfType<GlobalNamespace::VRController*>()) {
                if (!controller || !controller->get_isActiveAndEnabled()) continue;
                auto const node = controller->get_node();
                if (node == UnityEngine::XR::XRNode::LeftHand) controllers[0] = controller;
                else if (node == UnityEngine::XR::XRNode::RightHand) controllers[1] = controller;
            }
        if (settings.replays && !replayFigure) replayFigure = UnityEngine::GameObject::Find("ReplayCustomAvatar").unsafePtr();
    }

    /// In replays the camera isn't where the player's head was: the replay mod keeps that head in PlayerTransforms.
    /// The other mod puts the avatar at the camera, so it is moved to where the head was, and its head turned as that one was.
    static void Replayed(Body& body) {
        if (!settings.replays || !player) return;
        auto head = player->_headTransform;
        auto camera = UnityEngine::Camera::get_main();
        if (!head || !camera) return;
        auto* seen = camera->get_transform().ptr();
        if (head.ptr() == seen) return;
        Pose const from = PoseOf(seen), to = PoseOf(head.ptr());
        if (Length(from.position - to.position) < .01f && std::abs(Dot({from.rotation.x, from.rotation.y, from.rotation.z}, {to.rotation.x, to.rotation.y, to.rotation.z}) + from.rotation.w * to.rotation.w) > .9999f) return;
        // Only when the avatar's head is at the camera: if the other mod already follows the player's head, it is left alone
        if (body.head) {
            Vec const at = From(body.head->get_position());
            if (Length(at - from.position) > Length(at - to.position)) return;
        }
        auto* root = rig->root.ptr();
        undo.root = root; undo.at = root->get_localPosition(); undo.turn = root->get_localRotation(); undo.moved = true;
        Quat const headWas = body.head ? From(body.head->get_rotation()) : Quat{};
        Pose const moved = Moved(PoseOf(root), from, to);
        root->SetPositionAndRotation(To(moved.position), To(moved.rotation));
        if (body.head) {
            body.head->set_rotation(To(to.rotation * Back(from.rotation) * headWas));
            // A head hidden for the view from the eyes is shown again when the camera is somewhere else
            auto const scale = body.head->get_localScale();
            if (Length(PoseOf(seen).position - to.position) > .35f && std::abs(scale.x) < 1e-3f * std::max(1e-6f, std::abs(body.headScale.x))) {
                undo.head = body.head.ptr(); undo.scale = scale; undo.shown = true;
                body.head->set_localScale(To(Vec{body.headScale.x, body.headScale.y, body.headScale.z}));
            }
        }
    }

    /// A hand on its saber's handle, the arm reaching for it, and the fingers around it
    static void Holding(Body::Side& side, UnityEngine::Transform* root, UnityEngine::Transform* held, float sign, Quat facing) {
        if (!side.ready || !side.upper || !side.lower || !side.hand) return;
        Quat const turn = From(root->get_rotation());
        float const scale = root->get_lossyScale().x;
        if (settings.longer && side.longer > 1.001f) { side.lower->set_localPosition(To(side.lowerAt * side.longer)); side.hand->set_localPosition(To(side.handAt * side.longer)); }
        for (auto& [finger, bent] : side.fist) if (finger) finger->set_localRotation(To(bent));
        Vec const shoulder = From(side.upper->get_position()), elbow = From(side.lower->get_position());
        float const a = Length(elbow - shoulder), b = Length(From(side.hand->get_position()) - elbow);
        if (a < 1e-5f || b < 1e-5f) return;
        auto const made = Hold(side.rest, side.grip, turn, scale, PoseOf(held), shoulder, a, b, facing, sign);
        side.upper->set_rotation(To(made.upper));
        side.lower->set_rotation(To(made.lower));
        for (size_t i = 0; i < side.twists.size(); i++) if (side.twists[i]) side.twists[i]->set_rotation(To(Around(made.axis, made.twist * .5f) * made.lower * side.twistRest[i]));
        side.hand->set_rotation(To(made.hand));
    }

    static void Posing() {
        if (!rig || !rig->body || !rig->root) return;
        auto& body = *rig->body;
        Replayed(body);
        if (settings.replays && replayFigure && replayFigure->get_activeSelf()) replayFigure->SetActive(false);
        if (!settings.hands) return;
        Quat facing{};
        if (player && player->_headTransform) facing = Upright(From(player->_headTransform->get_rotation()));
        else if (body.head) facing = Upright(From(body.head->get_rotation()));
        for (int k = 0; k < 2; k++) {
            // In a song or a replay the saber, which the replay moves; in the menus the controller with its pointer
            UnityEngine::Transform* held = nullptr;
            if (sabers[k] && sabers[k]->get_isActiveAndEnabled()) held = sabers[k]->get_transform().ptr();
            else if (controllers[k] && controllers[k]->get_isActiveAndEnabled()) held = controllers[k]->get_transform().ptr();
            if (held) Holding(body.sides[k], rig->root.ptr(), held, k ? 1.f : -1.f, facing);
            // What each hand holds, written down when it changes, so that the log tells what happened
            int const kind = !held ? 0 : sabers[k] && held == sabers[k]->get_transform().ptr() ? 1 : 2;
            static int said[2] = {-1, -1};
            if (kind != said[k]) { said[k] = kind; logger.info("{} hand holds {}{}", k ? "Right" : "Left", kind == 0 ? "nothing" : kind == 1 ? "the saber" : "the controller", body.sides[k].ready ? "" : ", but that arm can't be moved"); }
        }
    }

    static void Swinging(float seconds) {
        if (!rig || rig->parts.empty()) return;
        if (!rig->root) { Forget(); return; }
        std::vector<Pose> colliders;
        for (auto& one : rig->colliders) { if (!one) { Forget(); return; } colliders.push_back(PoseOf(one)); }
        for (auto& [swing, holder, bones] : rig->parts) {
            if (!holder) { Forget(); return; }
            swing.Move(PoseOf(holder), rig->kinds, colliders, seconds);
            auto const& turns = swing.Turns();
            for (size_t i = 0; i < bones.size(); i++) {
                if (!bones[i]) { Forget(); return; }
                bones[i]->set_localRotation({turns[i].x, turns[i].y, turns[i].z, turns[i].w});
            }
            for (auto const& [bone, at] : swing.Places()) bones[bone]->set_localPosition({at.x, at.y, at.z});
        }
    }

    /// Whatever goes wrong here, the game goes on without swinging hair
    template <typename F> static void Safely(F&& run) {
        if (failed) return;
        try { run(); }
        catch (std::exception const& error) { failed = true; Forget(); logger.error("Stopped: {}", error.what()); }
        catch (...) { failed = true; Forget(); logger.error("Stopped"); }
    }

    void Mover::Update() {
        Safely([this] {
            PutBack();
            wait -= UnityEngine::Time::get_unscaledDeltaTime();
            if (wait > 0) return;
            wait = .5f;
            if (rig && rig->body) LookAround();
            // Unity runs what was switched on last at the end: after the mod that moves the body
            if (Look()) { set_enabled(false); set_enabled(true); }
        });
    }
    /// Once a frame, after everything else has moved: the body first, and then what hangs on it
    static int lastFrame = -1, culled = -100;
    static bool beforeRender = false;
    static void Frame() {
        int const frame = UnityEngine::Time::get_frameCount();
        if (frame == lastFrame) return;
        lastFrame = frame;
        Posing();
        Swinging(UnityEngine::Time::get_unscaledDeltaTime());
    }

    // Just before the picture is made comes after every LateUpdate, the other mod's too, and after the headset has said where the controllers are at last.
    // If that can't be had, LateUpdate does it, after the other mod's as long as this one was switched on after it.
    void Mover::LateUpdate() { if (!beforeRender) Safely(Frame); }

    static void Hook() {
        // The last moment of all: when the first camera of a frame is about to see what is there. Other mods that pose the avatar just before the picture
        // too (onBeforeRender) can't come after this one then
        try {
            auto ours = custom_types::MakeDelegate<UnityEngine::Camera::CameraCallback*>(std::function<void(UnityEngine::Camera*)>([](UnityEngine::Camera*) {
                culled = UnityEngine::Time::get_frameCount();
                Safely(Frame);
            }));
            UnityEngine::Camera::setStaticF_onPreCull(reinterpret_cast<UnityEngine::Camera::CameraCallback*>(System::Delegate::Combine(UnityEngine::Camera::getStaticF_onPreCull(), ours)));
            logger.info("The avatar is posed when the camera is about to look");
        } catch (std::exception const& error) { logger.warn("No call before the camera looks: {}", error.what()); }
        try {
            // Where the camera doesn't call, just before the picture is made
            UnityEngine::Application::add_onBeforeRender(custom_types::MakeDelegate<UnityEngine::Events::UnityAction*>(std::function<void()>([] {
                if (UnityEngine::Time::get_frameCount() - culled > 2) Safely(Frame);
            })));
            beforeRender = true;
        } catch (std::exception const& error) { logger.warn("No call before each picture, so LateUpdate moves the avatar: {}", error.what()); }
    }
}

MAKE_HOOK_MATCH(MenuShown, &GlobalNamespace::MainMenuViewController::DidActivate, void, GlobalNamespace::MainMenuViewController* self, bool first, bool added, bool screens) {
    MenuShown(self, first, added, screens);
    static SafePtrUnity<UnityEngine::GameObject> own;
    if (own) return;
    // AvatarExtender was called DynamicBones before. Both at once would swing the same hair twice
    if (auto old = UnityEngine::GameObject::Find("DynamicBones")) { old->SetActive(false); logger.warn("DynamicBones is installed too: it is switched off. AvatarExtender does what it did."); }
    own = UnityEngine::GameObject::New_ctor("AvatarExtender");
    UnityEngine::Object::DontDestroyOnLoad(own.ptr());
    own->AddComponent<AvatarExtender::Mover*>();
    AvatarExtender::Hook();
}

extern "C" __attribute__((visibility("default"))) void setup(CModInfo* info) noexcept {
    *info = modInfo.to_c();
    Paper::Logger::RegisterFileContextId(MOD_ID);
}

extern "C" __attribute__((visibility("default"))) void late_load() noexcept {
    il2cpp_functions::Init();
    custom_types::Register::AutoRegister();
    INSTALL_HOOK(logger, MenuShown);
}
