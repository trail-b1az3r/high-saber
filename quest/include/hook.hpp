#pragma once
// beatsaber-hook 9, which Beat Saber 1.45.3 needs, gave its things other names. The mod uses the names from before.
#ifdef BEAT_SABER_1_45_3
#include <optional>

#include "beatsaber-hook/shared/arrayw.hpp"
#include "beatsaber-hook/shared/byref.hpp"
#include "beatsaber-hook/shared/hooking.hpp"
#include "beatsaber-hook/shared/safeptr.hpp"
#include "beatsaber-hook/shared/stringw.hpp"
#include "beatsaber-hook/shared/types.hpp"
#include "beatsaber-hook/shared/utils.hpp"

namespace il2cpp_utils {
    template <typename T, typename From>
    std::optional<T*> try_cast(From* from) {
        if (!from) return std::nullopt;
        T* cast = i2c::try_cast<T*>(from);
        return cast ? std::optional<T*>(cast) : std::nullopt;
    }
}
namespace il2cpp_functions {
    inline void Init() { i2c::functions::initialize(); }
}
template <typename T>
using ByRef = by_ref<T>;
/// What the game only lets others read
template <typename T>
using InRef = by_ref<T const>;
template <typename T>
by_ref<T> byref(T& of) { return of; }
template <typename T>
using SafePtr = safe_ptr<T*>;
/// The method behind a pointer to it, for DECLARE_OVERRIDE_METHOD
#define MethodOf(...) ::i2c::metadata_getter<__VA_ARGS__>::method_info()
/// UnityW's way to its pointer
#define unsafePtr unsafe_ptr
#define csTypeOf(...) ::i2c::cs_type_of<__VA_ARGS__>()
inline std::string getDataDir(modloader::ModInfo const& info) { return get_data_dir(info); }
#else
#include "beatsaber-hook/shared/config/config-utils.hpp"
#include "beatsaber-hook/shared/utils/hooking.hpp"
#include "beatsaber-hook/shared/utils/il2cpp-functions.hpp"
#include "beatsaber-hook/shared/utils/logging.hpp"

template <typename T>
using InRef = ByRef<T>;
#define MethodOf(...) ::il2cpp_utils::il2cpp_type_check::MetadataGetter<__VA_ARGS__>::methodInfo()
#endif
