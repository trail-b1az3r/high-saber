#pragma once
#include "custom-types/shared/macros.hpp"
#include "UnityEngine/MonoBehaviour.hpp"
#include "Zenject/ILateTickable.hpp"

namespace HighSaber::Recorder {
    void Install();
}

DECLARE_CLASS_CODEGEN_INTERFACES(HighSaber, RecorderTicker, UnityEngine::MonoBehaviour, Zenject::ILateTickable*) {
    DECLARE_OVERRIDE_METHOD(void, LateTick, il2cpp_utils::il2cpp_type_check::MetadataGetter<&Zenject::ILateTickable::LateTick>::methodInfo());
    DECLARE_DEFAULT_CTOR();
};
