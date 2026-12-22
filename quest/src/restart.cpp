#include "restart.hpp"

#include "main.hpp"

// MetaCore tells about restarts from 1.6 on, and the newest one for Beat Saber 1.40.6 is 1.3
#ifdef BEAT_SABER_1_40_6
#include <vector>

#include "GlobalNamespace/MenuTransitionsHelper.hpp"
#include "System/Action_1.hpp"
#include "Zenject/DiContainer.hpp"
#include "beatsaber-hook/shared/utils/hooking.hpp"

namespace HighSaber::Restart {
    static std::vector<std::function<void()>> callbacks;

    MAKE_HOOK_MATCH(RestartGame, &GlobalNamespace::MenuTransitionsHelper::RestartGame, void, GlobalNamespace::MenuTransitionsHelper* self, System::Action_1<Zenject::DiContainer*>* finished) {
        for (auto& callback : callbacks) callback();
        RestartGame(self, finished);
    }

    void OnRestart(std::function<void()> callback) { callbacks.push_back(std::move(callback)); }
    void Install() { INSTALL_HOOK(logger, RestartGame); }
}
#else
#include "metacore/shared/events.hpp"

namespace HighSaber::Restart {
    void OnRestart(std::function<void()> callback) { MetaCore::Events::AddCallback(MetaCore::Events::SoftRestart, std::move(callback)); }
    void Install() {}
}
#endif
