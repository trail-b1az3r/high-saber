#include "main.hpp"

#include "app.hpp"
#include "bsml/shared/BSML.hpp"
#include "config.hpp"
#include "custom-types/shared/register.hpp"
#include "eventmaps.hpp"
#include "livepp.hpp"
#include "recorder.hpp"
#include "restart.hpp"
#include "ui/modifiers.hpp"
#include "ui/leaderboard.hpp"
#include "ui/levelinfo.hpp"
#include "ui/linkmenu.hpp"
#include "ui/news.hpp"
#include "ui/reach.hpp"
#include "updates.hpp"

modloader::ModInfo modInfo = {MOD_ID, VERSION, 0};

extern "C" __attribute__((visibility("default"))) void setup(CModInfo* info) noexcept {
    *info = modInfo.to_c();
    Paper::Logger::RegisterFileContextId(MOD_ID);
    getConfig().Init(modInfo);
}

extern "C" __attribute__((visibility("default"))) void late_load() noexcept {
    HighSaber::Updates::Install();
    il2cpp_functions::Init();
    custom_types::Register::AutoRegister();
    BSML::Init();
    HighSaber::App::Init();
    HighSaber::Restart::Install();
    HighSaber::Recorder::Install();
    HighSaber::LivePp::Install();
    HighSaber::LinkMenu::Install();
    HighSaber::Leaderboard::Install();
    HighSaber::Modifiers::Install();
    HighSaber::LevelInfo::Install();
    HighSaber::NewsPanel::Install();
    HighSaber::EventMaps::Install();
    HighSaber::Reach::Install();
    HighSaber::Updates::Look();
}
