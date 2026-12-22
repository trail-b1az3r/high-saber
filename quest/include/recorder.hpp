#pragma once
#include "custom-types/shared/macros.hpp"
#include <string>

#include "GlobalNamespace/GameplayModifiers.hpp"
#include "UnityEngine/MonoBehaviour.hpp"
#include "Zenject/ILateTickable.hpp"

namespace HighSaber::Recorder {
    void Install();
    /// "DA,FS", as BeatLeader writes them. NF only counts once the energy is gone.
    std::string Modifiers(GlobalNamespace::GameplayModifiers* modifiers, float energy);
}

DECLARE_CLASS_CODEGEN_INTERFACES(HighSaber, RecorderTicker, UnityEngine::MonoBehaviour, Zenject::ILateTickable*) {
    DECLARE_OVERRIDE_METHOD(void, LateTick, il2cpp_utils::il2cpp_type_check::MetadataGetter<&Zenject::ILateTickable::LateTick>::methodInfo());
    DECLARE_DEFAULT_CTOR();
};
