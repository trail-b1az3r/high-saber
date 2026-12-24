#include "ui/modifiers.hpp"

#include <algorithm>
#include <array>
#include <sstream>
#include <vector>

#include "GlobalNamespace/GameplayModifiers.hpp"
#include "GlobalNamespace/GameplaySetupViewController.hpp"
#include "GlobalNamespace/PlayerData.hpp"
#include "GlobalNamespace/PlayerDataModel.hpp"
#include "UnityEngine/Object.hpp"
#include "bsml/shared/BSML/MainThreadScheduler.hpp"
#include "main.hpp"
#include "recorder.hpp"

namespace HighSaber::Modifiers {
    static std::vector<std::function<void()>> listeners;
    static int changes;

    std::string Chosen() {
        auto model = UnityEngine::Object::FindObjectOfType<GlobalNamespace::PlayerDataModel*>(true);
        auto data = model ? model->get_playerData() : nullptr;
        auto modifiers = data ? data->get_gameplayModifiers() : nullptr;
        if (!modifiers) return "";
        // One life, four lives and the like change nothing about the map. No Fail only counts once it was needed
        static constexpr std::array Without{"IF", "BE", "CS", "NF"};
        std::istringstream all(Recorder::Modifiers(modifiers, 1));
        std::string name, out;
        while (std::getline(all, name, ',')) if (std::find(Without.begin(), Without.end(), name) == Without.end()) out += (out.empty() ? "" : ",") + name;
        return out;
    }

    void OnChange(std::function<void()> callback) { listeners.push_back(std::move(callback)); }

    MAKE_HOOK_MATCH(ModifiersChanged, &GlobalNamespace::GameplaySetupViewController::HandleGameplayModifiersPanelControllerDidChangeGameplayModifiers, void, GlobalNamespace::GameplaySetupViewController* self) {
        ModifiersChanged(self);
        // Switching several in a row asks the server once
        BSML::MainThreadScheduler::ScheduleAfterTime(0.25f, [now = ++changes] {
            if (now == changes) for (auto& listener : listeners) listener();
        });
    }

    void Install() { INSTALL_HOOK(logger, ModifiersChanged); }
}
