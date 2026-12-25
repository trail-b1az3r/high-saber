// Finds the avatar the CustomAvatars mod shows, and swings what its maker set up with Dynamic Bone.
#include <chrono>
#include <fstream>
#include <memory>
#include <mutex>
#include <thread>

#include "GlobalNamespace/MainMenuViewController.hpp"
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
#include "custom-types/shared/macros.hpp"
#include "custom-types/shared/register.hpp"
#include "physics.hpp"
#include "scotland2/shared/modloader.h"

namespace fs = std::filesystem;
static constexpr auto logger = Paper::ConstLoggerContext(MOD_ID);
static modloader::ModInfo modInfo = {MOD_ID, VERSION, 0};

DECLARE_CLASS_CODEGEN(DynamicBones, Mover, UnityEngine::MonoBehaviour) {
    DECLARE_INSTANCE_METHOD(void, Update);
    DECLARE_INSTANCE_METHOD(void, LateUpdate);
    DECLARE_DEFAULT_CTOR();
};
DEFINE_TYPE(DynamicBones, Mover);

namespace DynamicBones {
    using Held = SafePtrUnity<UnityEngine::Transform>;

    /// The avatar as it is in the game now
    struct Rig {
        struct Part { Swing swing; Held holder; std::vector<Held> bones; };
        Held root;
        std::vector<Part> parts;
        std::vector<Collider> kinds;
        std::vector<Held> colliders;
    };

    /// A file is read beside the game, which waits for nothing
    struct Reading { std::mutex lock; bool done = false; std::shared_ptr<Physics const> physics; };

    static std::unique_ptr<Rig> rig;
    static std::shared_ptr<Reading> reading;
    static fs::path worn;
    static fs::file_time_type wornSince;
    static bool failed = false;
    static float wait = 0;

    static Vec From(UnityEngine::Vector3 v) { return {v.x, v.y, v.z}; }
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

    static void Read(fs::path const& file) {
        reading = std::make_shared<Reading>();
        std::thread([file, into = reading] {
            std::shared_ptr<Physics const> physics;
            try {
                physics = std::make_shared<Physics const>(ReadPhysics(file));
                logger.info("{} has {} rows of bones and {} colliders", file.filename().string(), physics->rows.size(), physics->colliders.size());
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

    static std::unique_ptr<Rig> Find(Physics const& physics) {
        auto found = UnityEngine::GameObject::Find(physics.root + "(Clone)");
        if (!found) found = UnityEngine::GameObject::Find(physics.root);
        if (!found) return nullptr;
        auto* root = found->get_transform().ptr();
        // The body's own bones are moved by the other mod
        std::set<int> body;
        if (auto animator = found->GetComponentInChildren<UnityEngine::Animator*>(true); animator && animator->get_isHuman())
            for (int i = 0; i < int(UnityEngine::HumanBodyBones::LastBone); i++) if (auto bone = animator->GetBoneTransform(UnityEngine::HumanBodyBones(i)); bone) body.insert(bone->GetInstanceID());
        auto made = std::make_unique<Rig>();
        made->root = root;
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

    static void Forget() { rig.reset(); }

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
        if (!physics || physics->rows.empty()) return false;
        rig = Find(*physics);
        return rig != nullptr;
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
            wait -= UnityEngine::Time::get_unscaledDeltaTime();
            if (wait > 0) return;
            wait = .5f;
            // Unity runs what was switched on last at the end: after the mod that moves the body
            if (Look()) { set_enabled(false); set_enabled(true); }
        });
    }
    void Mover::LateUpdate() { Safely([] { Swinging(UnityEngine::Time::get_unscaledDeltaTime()); }); }
}

MAKE_HOOK_MATCH(MenuShown, &GlobalNamespace::MainMenuViewController::DidActivate, void, GlobalNamespace::MainMenuViewController* self, bool first, bool added, bool screens) {
    MenuShown(self, first, added, screens);
    static SafePtrUnity<UnityEngine::GameObject> own;
    if (own) return;
    own = UnityEngine::GameObject::New_ctor("DynamicBones");
    UnityEngine::Object::DontDestroyOnLoad(own.ptr());
    own->AddComponent<DynamicBones::Mover*>();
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
