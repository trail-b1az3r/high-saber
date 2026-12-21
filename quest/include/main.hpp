#pragma once
#include "beatsaber-hook/shared/utils/logging.hpp"
#include "beatsaber-hook/shared/utils/hooking.hpp"
#include "scotland2/shared/modloader.h"

static constexpr auto logger = Paper::ConstLoggerContext(MOD_ID);
extern modloader::ModInfo modInfo;
